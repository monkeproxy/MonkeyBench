using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace MonkeyBench.Engine;

public sealed class OffscreenViewportTarget : IDisposable
{
    private ID3D11Texture2D? _colorTexture;
    private ID3D11RenderTargetView? _rtv;
    private ID3D11ShaderResourceView? _srv;
    private ID3D11Texture2D? _depthTexture;
    private ID3D11DepthStencilView? _dsv;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public ID3D11RenderTargetView? RenderTargetView => _rtv;
    public ID3D11DepthStencilView? DepthStencilView => _dsv;
    public ID3D11ShaderResourceView? ShaderResourceView => _srv;
    public nint ShaderResourceNativePointer => _srv?.NativePointer ?? nint.Zero;

    public bool EnsureSize(ID3D11Device device, int width, int height)
    {
        width = Math.Clamp(width, 64, 4096);
        height = Math.Clamp(height, 64, 4096);

        if (_colorTexture is not null && Width == width && Height == height)
        {
            return false;
        }

        ReleaseResources();

        var colorDesc = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.R8G8B8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None
        };

        _colorTexture = device.CreateTexture2D(colorDesc);
        _rtv = device.CreateRenderTargetView(_colorTexture);
        _srv = device.CreateShaderResourceView(_colorTexture, new ShaderResourceViewDescription
        {
            Format = Format.R8G8B8A8_UNorm,
            ViewDimension = ShaderResourceViewDimension.Texture2D,
            Texture2D = new Texture2DShaderResourceView { MipLevels = 1, MostDetailedMip = 0 }
        });

        var depthDesc = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.D24_UNorm_S8_UInt,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.DepthStencil,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None
        };

        _depthTexture = device.CreateTexture2D(depthDesc);
        _dsv = device.CreateDepthStencilView(_depthTexture);

        Width = width;
        Height = height;
        return true;
    }

    public void BindAndClear(ID3D11DeviceContext context, Color4 clearColor)
    {
        if (_rtv is null || _dsv is null)
        {
            return;
        }

        context.OMSetRenderTargets(_rtv, _dsv);
        context.RSSetViewport(new Viewport(0, 0, Width, Height, 0.0f, 1.0f));
        context.ClearRenderTargetView(_rtv, clearColor);
        context.ClearDepthStencilView(_dsv, DepthStencilClearFlags.Depth | DepthStencilClearFlags.Stencil, 1.0f, 0);
    }

    private void ReleaseResources()
    {
        _dsv?.Dispose();
        _dsv = null;
        _depthTexture?.Dispose();
        _depthTexture = null;
        _srv?.Dispose();
        _srv = null;
        _rtv?.Dispose();
        _rtv = null;
        _colorTexture?.Dispose();
        _colorTexture = null;
        Width = 0;
        Height = 0;
    }

    public void Dispose()
    {
        ReleaseResources();
    }
}
