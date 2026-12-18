using System.Numerics;
using System.Runtime.InteropServices;
using Hexa.NET.ImGui;
using MonkeyBench.Engine;
using Vortice;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace MonkeyBench.App.Rendering;

/// <summary>
/// Custom DirectX 11 renderer for Dear ImGui 1.92+ using precompiled .cso shaders.
/// Eliminates runtime dependency on d3dcompiler_47.dll for WinPE compatibility.
/// </summary>
public sealed unsafe class ImGuiDx11Renderer : IDisposable
{
    private sealed class ManagedImGuiTexture : IDisposable
    {
        public ID3D11Texture2D Texture { get; }
        public ID3D11ShaderResourceView Srv { get; }

        public ManagedImGuiTexture(ID3D11Texture2D texture, ID3D11ShaderResourceView srv)
        {
            Texture = texture;
            Srv = srv;
        }

        public void Dispose()
        {
            Srv.Dispose();
            Texture.Dispose();
        }
    }

    private ID3D11Device _device = null!;
    private ID3D11DeviceContext _context = null!;

    private ID3D11VertexShader? _vertexShader;
    private ID3D11PixelShader? _pixelShader;
    private ID3D11InputLayout? _inputLayout;
    private ID3D11Buffer? _constantBuffer;
    private ID3D11Buffer? _vertexBuffer;
    private ID3D11Buffer? _indexBuffer;
    private int _vertexBufferSize = 5000;
    private int _indexBufferSize = 10000;

    private ID3D11BlendState? _blendState;
    private ID3D11RasterizerState? _rasterizerState;
    private ID3D11DepthStencilState? _depthStencilState;
    private ID3D11SamplerState? _samplerState;

    private readonly Dictionary<ulong, ManagedImGuiTexture> _managedTextures = new();
    private readonly Dictionary<ulong, ID3D11ShaderResourceView> _externalSrvs = new();
    private bool _disposed;

    public void Initialize(ID3D11Device device, ID3D11DeviceContext context)
    {
        DisposeResources();

        _device = device;
        _context = context;

        ImGuiIOPtr io = ImGui.GetIO();
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset | ImGuiBackendFlags.RendererHasTextures;

        byte[] vsBytes = EmbeddedShaderLoader.LoadRequired(
            typeof(ImGuiDx11Renderer).Assembly,
            "MonkeyBench.App.Shaders.ImGuiVS.cso");
        byte[] psBytes = EmbeddedShaderLoader.LoadRequired(
            typeof(ImGuiDx11Renderer).Assembly,
            "MonkeyBench.App.Shaders.ImGuiPS.cso");

        _vertexShader = _device.CreateVertexShader(vsBytes);
        _pixelShader = _device.CreatePixelShader(psBytes);

        var elements = new[]
        {
            new InputElementDescription("POSITION", 0, Format.R32G32_Float, 0, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 8, 0),
            new InputElementDescription("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0)
        };
        _inputLayout = _device.CreateInputLayout(elements, vsBytes);

        _constantBuffer = _device.CreateBuffer(
            (uint)sizeof(Matrix4x4),
            BindFlags.ConstantBuffer,
            ResourceUsage.Dynamic,
            CpuAccessFlags.Write);

        var blendDesc = new BlendDescription
        {
            AlphaToCoverageEnable = false,
            IndependentBlendEnable = false
        };
        blendDesc.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = true,
            SourceBlend = Blend.SourceAlpha,
            DestinationBlend = Blend.InverseSourceAlpha,
            BlendOperation = BlendOperation.Add,
            SourceBlendAlpha = Blend.One,
            DestinationBlendAlpha = Blend.InverseSourceAlpha,
            BlendOperationAlpha = BlendOperation.Add,
            RenderTargetWriteMask = ColorWriteEnable.All
        };
        _blendState = _device.CreateBlendState(blendDesc);

        _rasterizerState = _device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None,
            ScissorEnable = true,
            DepthClipEnable = true
        });

        _depthStencilState = _device.CreateDepthStencilState(new DepthStencilDescription
        {
            DepthEnable = false,
            DepthWriteMask = DepthWriteMask.All,
            DepthFunc = ComparisonFunction.Always,
            StencilEnable = false
        });

        _samplerState = _device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            ComparisonFunc = ComparisonFunction.Always,
            MinLOD = 0f,
            MaxLOD = float.MaxValue
        });

        EnsureGeometryBuffers(_vertexBufferSize, _indexBufferSize);
    }

    public void RegisterExternalSrv(nint srvPointer, ID3D11ShaderResourceView? srv)
    {
        _externalSrvs.Clear();
        if (srvPointer != nint.Zero && srv is not null)
        {
            _externalSrvs[(ulong)srvPointer] = srv;
        }
    }

    public void RenderDrawData(ImDrawDataPtr drawData)
    {
        if (drawData.Handle == null || drawData.DisplaySize.X <= 0.0f || drawData.DisplaySize.Y <= 0.0f)
        {
            return;
        }

        // Handle Dear ImGui 1.92 dynamic texture updates (font atlases, etc.)
        if (drawData.Textures.Data != null)
        {
            int texCount = drawData.Textures.Size;
            for (int i = 0; i < texCount; i++)
            {
                ImTextureDataPtr tex = drawData.Textures[i];
                if (tex.Status != ImTextureStatus.Ok)
                {
                    UpdateTexture(tex);
                }
            }
        }

        if (drawData.TotalVtxCount == 0 || drawData.TotalIdxCount == 0)
        {
            return;
        }

        EnsureGeometryBuffers(drawData.TotalVtxCount + 5000, drawData.TotalIdxCount + 10000);

        if (_vertexBuffer is null || _indexBuffer is null || _constantBuffer is null)
        {
            return;
        }

        // Upload vertex and index buffers
        MappedSubresource vtxMap = _context.Map(_vertexBuffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        MappedSubresource idxMap = _context.Map(_indexBuffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            var vtxDst = (ImDrawVert*)vtxMap.DataPointer;
            var idxDst = (ushort*)idxMap.DataPointer;

            for (int n = 0; n < drawData.CmdListsCount; n++)
            {
                ImDrawListPtr cmdList = drawData.CmdLists[n];
                long vtxBytes = (long)cmdList.VtxBuffer.Size * sizeof(ImDrawVert);
                long idxBytes = (long)cmdList.IdxBuffer.Size * sizeof(ushort);
                Buffer.MemoryCopy(cmdList.VtxBuffer.Data, vtxDst, vtxBytes, vtxBytes);
                Buffer.MemoryCopy(cmdList.IdxBuffer.Data, idxDst, idxBytes, idxBytes);
                vtxDst += cmdList.VtxBuffer.Size;
                idxDst += cmdList.IdxBuffer.Size;
            }
        }
        finally
        {
            _context.Unmap(_vertexBuffer, 0);
            _context.Unmap(_indexBuffer, 0);
        }

        // Setup orthographic projection matrix
        float l = drawData.DisplayPos.X;
        float r = drawData.DisplayPos.X + drawData.DisplaySize.X;
        float t = drawData.DisplayPos.Y;
        float b = drawData.DisplayPos.Y + drawData.DisplaySize.Y;

        // Column-major layout matching mul(ProjectionMatrix, pos) in ImGuiVS.hlsl
        var mvp = new Matrix4x4(
            2.0f / (r - l), 0.0f, 0.0f, (r + l) / (l - r),
            0.0f, 2.0f / (t - b), 0.0f, (t + b) / (b - t),
            0.0f, 0.0f, 0.5f, 0.5f,
            0.0f, 0.0f, 0.0f, 1.0f);

        MappedSubresource cbMap = _context.Map(_constantBuffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            *(Matrix4x4*)cbMap.DataPointer = mvp;
        }
        finally
        {
            _context.Unmap(_constantBuffer, 0);
        }

        // Bind pipeline state
        _context.RSSetViewport(new Viewport(0, 0, drawData.DisplaySize.X, drawData.DisplaySize.Y, 0.0f, 1.0f));
        _context.IASetInputLayout(_inputLayout);
        _context.IASetVertexBuffer(0, _vertexBuffer, (uint)sizeof(ImDrawVert), 0);
        _context.IASetIndexBuffer(_indexBuffer, Format.R16_UInt, 0);
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.VSSetShader(_vertexShader);
        _context.VSSetConstantBuffer(0, _constantBuffer);
        _context.PSSetShader(_pixelShader);
        _context.PSSetSampler(0, _samplerState);
        _context.OMSetBlendState(_blendState, new Color4(0, 0, 0, 0), uint.MaxValue);
        _context.OMSetDepthStencilState(_depthStencilState, 0);
        _context.RSSetState(_rasterizerState);

        int globalVtxOffset = 0;
        int globalIdxOffset = 0;
        Vector2 clipOff = drawData.DisplayPos;

        for (int n = 0; n < drawData.CmdListsCount; n++)
        {
            ImDrawListPtr cmdList = drawData.CmdLists[n];
            for (int cmdI = 0; cmdI < cmdList.CmdBuffer.Size; cmdI++)
            {
                ImDrawCmd pcmd = cmdList.CmdBuffer[cmdI];
                if (pcmd.UserCallback != null)
                {
                    continue;
                }

                Vector2 clipMin = new(pcmd.ClipRect.X - clipOff.X, pcmd.ClipRect.Y - clipOff.Y);
                Vector2 clipMax = new(pcmd.ClipRect.Z - clipOff.X, pcmd.ClipRect.W - clipOff.Y);
                if (clipMax.X <= clipMin.X || clipMax.Y <= clipMin.Y)
                {
                    continue;
                }

                _context.RSSetScissorRect(new RawRect(
                    (int)clipMin.X,
                    (int)clipMin.Y,
                    (int)clipMax.X,
                    (int)clipMax.Y));

                ulong texKey = pcmd.GetTexID().Handle;
                if (_managedTextures.TryGetValue(texKey, out ManagedImGuiTexture? managed))
                {
                    _context.PSSetShaderResource(0, managed.Srv);
                }
                else if (_externalSrvs.TryGetValue(texKey, out ID3D11ShaderResourceView? extSrv))
                {
                    _context.PSSetShaderResource(0, extSrv);
                }
                else
                {
                    _context.PSSetShaderResource(0, null!);
                }

                _context.DrawIndexed(
                    pcmd.ElemCount,
                    (uint)(pcmd.IdxOffset + globalIdxOffset),
                    (int)(pcmd.VtxOffset + globalVtxOffset));
            }

            globalIdxOffset += cmdList.IdxBuffer.Size;
            globalVtxOffset += cmdList.VtxBuffer.Size;
        }

        // Unbind SRV so offscreen viewport RTV can be bound cleanly next frame without DX11 warning
        _context.PSSetShaderResource(0, null!);
    }

    private void UpdateTexture(ImTextureDataPtr tex)
    {
        if (tex.Status == ImTextureStatus.WantCreate)
        {
            var desc = new Texture2DDescription
            {
                Width = (uint)tex.Width,
                Height = (uint)tex.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.R8G8B8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Default,
                BindFlags = BindFlags.ShaderResource,
                CPUAccessFlags = CpuAccessFlags.None
            };

            var initData = new SubresourceData((nint)tex.GetPixels(), (uint)tex.GetPitch());
            ID3D11Texture2D d3dTex = _device.CreateTexture2D(desc, initData);
            ID3D11ShaderResourceView srv = _device.CreateShaderResourceView(d3dTex, new ShaderResourceViewDescription
            {
                Format = Format.R8G8B8A8_UNorm,
                ViewDimension = ShaderResourceViewDimension.Texture2D,
                Texture2D = new Texture2DShaderResourceView { MipLevels = 1, MostDetailedMip = 0 }
            });

            ulong key = (ulong)srv.NativePointer;
            _managedTextures[key] = new ManagedImGuiTexture(d3dTex, srv);
            tex.SetTexID(new ImTextureID(key));
            tex.SetStatus(ImTextureStatus.Ok);
        }
        else if (tex.Status == ImTextureStatus.WantUpdates)
        {
            ulong key = tex.GetTexID().Handle;
            if (_managedTextures.TryGetValue(key, out ManagedImGuiTexture? managed))
            {
                _context.UpdateSubresource(
                    managed.Texture,
                    0,
                    null,
                    (nint)tex.GetPixels(),
                    (uint)tex.GetPitch(),
                    0);
            }

            tex.SetStatus(ImTextureStatus.Ok);
        }
        else if (tex.Status == ImTextureStatus.WantDestroy)
        {
            ulong key = tex.GetTexID().Handle;
            if (_managedTextures.Remove(key, out ManagedImGuiTexture? managed))
            {
                managed.Dispose();
            }

            tex.SetTexID(ImTextureID.Null);
            tex.SetStatus(ImTextureStatus.Destroyed);
        }
    }

    private void EnsureGeometryBuffers(int requiredVtx, int requiredIdx)
    {
        if (_vertexBuffer is null || _vertexBufferSize < requiredVtx)
        {
            _vertexBuffer?.Dispose();
            _vertexBufferSize = Math.Max(_vertexBufferSize, requiredVtx);
            _vertexBuffer = _device.CreateBuffer(
                (uint)(_vertexBufferSize * sizeof(ImDrawVert)),
                BindFlags.VertexBuffer,
                ResourceUsage.Dynamic,
                CpuAccessFlags.Write);
        }

        if (_indexBuffer is null || _indexBufferSize < requiredIdx)
        {
            _indexBuffer?.Dispose();
            _indexBufferSize = Math.Max(_indexBufferSize, requiredIdx);
            _indexBuffer = _device.CreateBuffer(
                (uint)(_indexBufferSize * sizeof(ushort)),
                BindFlags.IndexBuffer,
                ResourceUsage.Dynamic,
                CpuAccessFlags.Write);
        }
    }

    private void DisposeResources()
    {
        foreach (ManagedImGuiTexture tex in _managedTextures.Values)
        {
            tex.Dispose();
        }
        _managedTextures.Clear();
        _externalSrvs.Clear();

        _samplerState?.Dispose(); _samplerState = null;
        _depthStencilState?.Dispose(); _depthStencilState = null;
        _rasterizerState?.Dispose(); _rasterizerState = null;
        _blendState?.Dispose(); _blendState = null;
        _indexBuffer?.Dispose(); _indexBuffer = null;
        _vertexBuffer?.Dispose(); _vertexBuffer = null;
        _constantBuffer?.Dispose(); _constantBuffer = null;
        _inputLayout?.Dispose(); _inputLayout = null;
        _pixelShader?.Dispose(); _pixelShader = null;
        _vertexShader?.Dispose(); _vertexShader = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisposeResources();
    }
}
