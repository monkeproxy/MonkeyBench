using MonkeyBench.Core.Models;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace MonkeyBench.Engine;

public sealed class Dx11GraphicsContext : IDisposable
{
    private const uint MicrosoftVendorId = 0x1414;
    private const uint BasicRenderDriverDeviceId = 0x008C;

    private static readonly FeatureLevel[] SupportedFeatureLevels =
    [
        FeatureLevel.Level_11_1,
        FeatureLevel.Level_11_0,
        FeatureLevel.Level_10_1,
        FeatureLevel.Level_10_0
    ];

    private IDXGIFactory1? _factory;
    private IDXGIAdapter1? _activeAdapter;
    private IDXGISwapChain? _swapChain;
    private ID3D11RenderTargetView? _backBufferRtv;
    private bool _disposed;

    public ID3D11Device Device { get; private set; } = null!;
    public ID3D11DeviceContext Context { get; private set; } = null!;
    public FeatureLevel FeatureLevel { get; private set; }
    public bool IsWarpFallback { get; private set; }
    public GpuAdapterInfo ActiveAdapterInfo { get; private set; } = null!;
    public IReadOnlyList<GpuAdapterInfo> AvailableAdapters { get; private set; } = Array.Empty<GpuAdapterInfo>();
    public int BackBufferWidth { get; private set; }
    public int BackBufferHeight { get; private set; }

    public static List<GpuAdapterInfo> EnumerateAdapters()
    {
        var result = new List<GpuAdapterInfo>();
        using IDXGIFactory1 factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();

        uint idx = 0;
        while (factory.EnumAdapters1(idx, out IDXGIAdapter1? adapter).Success && adapter is not null)
        {
            using (adapter)
            {
                AdapterDescription1 desc = adapter.Description1;
                bool isSoftware = (desc.Flags & AdapterFlags.Software) != 0
                    || (desc.VendorId == MicrosoftVendorId && desc.DeviceId == BasicRenderDriverDeviceId)
                    || desc.Description.Contains("Basic Render", StringComparison.OrdinalIgnoreCase);

                if (!isSoftware)
                {
                    result.Add(new GpuAdapterInfo(
                        Index: result.Count,
                        Name: desc.Description.Trim(),
                        VendorId: desc.VendorId,
                        DeviceId: desc.DeviceId,
                        DedicatedVideoMemoryBytes: desc.DedicatedVideoMemory,
                        SharedSystemMemoryBytes: desc.SharedSystemMemory,
                        IsSoftwareWarp: false));
                }
            }

            idx++;
        }

        // Always append explicit DX11 WARP option (critical for WinPE / headless / fallback testing).
        result.Add(new GpuAdapterInfo(
            Index: result.Count,
            Name: "Microsoft Basic Display / DX11 WARP",
            VendorId: MicrosoftVendorId,
            DeviceId: BasicRenderDriverDeviceId,
            DedicatedVideoMemoryBytes: 0,
            SharedSystemMemoryBytes: 0,
            IsSoftwareWarp: true));

        return result;
    }

    public void Initialize(nint hwnd, int width, int height, int preferredAdapterIndex = 0)
    {
        DisposeInternal();

        _factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        List<GpuAdapterInfo> adapters = EnumerateAdapters();
        AvailableAdapters = adapters;

        int clampedIndex = Math.Clamp(preferredAdapterIndex, 0, adapters.Count - 1);
        GpuAdapterInfo requested = adapters[clampedIndex];

        bool createdHardware = false;
        if (!requested.IsSoftwareWarp)
        {
            IDXGIAdapter1? dxgiAdapter = FindHardwareAdapter(requested);
            if (dxgiAdapter is not null)
            {
                createdHardware = TryCreateDevice(dxgiAdapter, DriverType.Unknown);
                if (createdHardware)
                {
                    _activeAdapter = dxgiAdapter;
                    ActiveAdapterInfo = requested;
                    IsWarpFallback = false;
                }
                else
                {
                    dxgiAdapter.Dispose();
                }
            }
        }

        if (!createdHardware)
        {
            if (!TryCreateDevice(null, DriverType.Warp))
            {
                throw new InvalidOperationException(
                    "Unable to initialize DirectX 11 hardware or WARP software device.");
            }

            IsWarpFallback = true;
            ActiveAdapterInfo = adapters[^1];
        }

        width = Math.Max(width, 320);
        height = Math.Max(height, 240);

        var swapDesc = new SwapChainDescription
        {
            BufferCount = 2,
            BufferDescription = new ModeDescription(
                (uint)width,
                (uint)height,
                new Rational(0, 1),
                Format.R8G8B8A8_UNorm),
            BufferUsage = Usage.RenderTargetOutput,
            OutputWindow = hwnd,
            SampleDescription = new SampleDescription(1, 0),
            Windowed = true,
            SwapEffect = SwapEffect.Discard,
            Flags = SwapChainFlags.None
        };

        // Always stay windowed: block DXGI Alt+Enter automatic fullscreen transitions.
        _swapChain = _factory.CreateSwapChain(Device, swapDesc);
        _factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAltEnter | WindowAssociationFlags.IgnoreAll);

        CreateBackBufferRtv(width, height);
    }

    public void Resize(int width, int height)
    {
        if (_swapChain is null || width <= 0 || height <= 0)
        {
            return;
        }

        if (width == BackBufferWidth && height == BackBufferHeight)
        {
            return;
        }

        Context.UnsetRenderTargets();
        _backBufferRtv?.Dispose();
        _backBufferRtv = null;

        _swapChain.ResizeBuffers(0, (uint)width, (uint)height, Format.Unknown, SwapChainFlags.None);
        CreateBackBufferRtv(width, height);
    }

    public void BindAndClearBackBuffer(Color4 clearColor)
    {
        if (_backBufferRtv is null)
        {
            return;
        }

        Context.OMSetRenderTargets(_backBufferRtv, null);
        Context.RSSetViewport(new Viewport(0, 0, BackBufferWidth, BackBufferHeight, 0.0f, 1.0f));
        Context.ClearRenderTargetView(_backBufferRtv, clearColor);
    }

    public void Present(bool vsync)
    {
        _swapChain?.Present(vsync ? 1u : 0u, PresentFlags.None);
    }

    public (ulong UsedBytes, ulong TotalBytes)? QueryVramUsage()
    {
        if (IsWarpFallback || _activeAdapter is null)
        {
            return null;
        }

        try
        {
            using IDXGIAdapter3? adapter3 = _activeAdapter.QueryInterfaceOrNull<IDXGIAdapter3>();
            if (adapter3 is not null)
            {
                QueryVideoMemoryInfo local = adapter3.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local);
                if (ActiveAdapterInfo.DedicatedVideoMemoryBytes >= 256UL * 1024 * 1024)
                {
                    return (local.CurrentUsage, ActiveAdapterInfo.DedicatedVideoMemoryBytes);
                }

                // Integrated GPU: combine Local + NonLocal usage against DXGI budget
                QueryVideoMemoryInfo nonLocal = adapter3.QueryVideoMemoryInfo(0, MemorySegmentGroup.NonLocal);
                ulong used = local.CurrentUsage + nonLocal.CurrentUsage;
                ulong total = Math.Max(local.Budget + nonLocal.Budget, ActiveAdapterInfo.SharedSystemMemoryBytes);
                if (total == 0) total = ActiveAdapterInfo.DedicatedVideoMemoryBytes;
                return (used, total);
            }
        }
        catch
        {
            // Older DXGI runtime (e.g. WinPE without modern WDDM driver).
        }

        return null;
    }

    private IDXGIAdapter1? FindHardwareAdapter(GpuAdapterInfo target)
    {
        if (_factory is null) return null;

        uint idx = 0;
        int hwIdx = 0;
        while (_factory.EnumAdapters1(idx, out IDXGIAdapter1? adapter).Success && adapter is not null)
        {
            AdapterDescription1 desc = adapter.Description1;
            bool isSoftware = (desc.Flags & AdapterFlags.Software) != 0
                || (desc.VendorId == MicrosoftVendorId && desc.DeviceId == BasicRenderDriverDeviceId)
                || desc.Description.Contains("Basic Render", StringComparison.OrdinalIgnoreCase);

            if (!isSoftware)
            {
                if (hwIdx == target.Index)
                {
                    return adapter;
                }

                hwIdx++;
            }

            adapter.Dispose();
            idx++;
        }

        return null;
    }

    private bool TryCreateDevice(IDXGIAdapter1? adapter, DriverType driverType)
    {
        try
        {
            var result = D3D11.D3D11CreateDevice(
                adapter,
                driverType,
                DeviceCreationFlags.BgraSupport,
                SupportedFeatureLevels,
                out ID3D11Device? device,
                out FeatureLevel featureLevel,
                out ID3D11DeviceContext? context);

            if (result.Failure || device is null || context is null)
            {
                device?.Dispose();
                context?.Dispose();
                return false;
            }

            Device = device;
            Context = context;
            FeatureLevel = featureLevel;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void CreateBackBufferRtv(int width, int height)
    {
        if (_swapChain is null) return;

        using ID3D11Texture2D backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
        _backBufferRtv = Device.CreateRenderTargetView(backBuffer);
        BackBufferWidth = width;
        BackBufferHeight = height;
    }

    private void DisposeInternal()
    {
        _backBufferRtv?.Dispose();
        _backBufferRtv = null;

        _swapChain?.Dispose();
        _swapChain = null;

        Context?.Dispose();
        Context = null!;

        Device?.Dispose();
        Device = null!;

        _activeAdapter?.Dispose();
        _activeAdapter = null;

        _factory?.Dispose();
        _factory = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisposeInternal();
    }
}
