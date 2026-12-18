using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace MonkeyBench.Engine.Rendering;

[StructLayout(LayoutKind.Sequential)]
public struct WorldVertex
{
    public Vector3 Position;
    public Vector3 Normal;
    /// <summary>
    /// RGB = base color; A = material tag: 0 = matte lit, (0..1] = emissive glow, &lt; -0.25 = reflective animated water.
    /// </summary>
    public Vector4 Color;
}

[StructLayout(LayoutKind.Sequential)]
public struct ParticleVertex
{
    public Vector3 Position;
    public Vector2 Uv;
    public Vector4 Color;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WorldConstants
{
    public Matrix4x4 WorldViewProj;
    public Matrix4x4 World;
    public Vector4 CameraPosAndTime;
    public Vector4 SunDirAndFogDensity;
    public Vector4 SunColorAndSpec;
    public Vector4 FogColorAndAmbient;
    public Vector4 SkyZenithAndCount;
    public fixed float PointLightPos[8 * 4];
    public fixed float PointLightColor[8 * 4];

    public void SetPointLight(int index, Vector3 position, float range, Vector3 color, float intensity)
    {
        if (index < 0 || index >= 8) return;
        int o = index * 4;
        PointLightPos[o + 0] = position.X;
        PointLightPos[o + 1] = position.Y;
        PointLightPos[o + 2] = position.Z;
        PointLightPos[o + 3] = range;

        PointLightColor[o + 0] = color.X;
        PointLightColor[o + 1] = color.Y;
        PointLightColor[o + 2] = color.Z;
        PointLightColor[o + 3] = intensity;
    }
}

[StructLayout(LayoutKind.Sequential)]
public struct SkyConstants
{
    public Vector4 CameraForwardAndFov;
    public Vector4 CameraRightAndAspect;
    public Vector4 CameraUpAndTime;
    public Vector4 SunDirAndShowSun;
    public Vector4 ZenithColor;
    public Vector4 HorizonColor;
    public Vector4 GroundColor;
    public Vector4 SunColor;
}

[StructLayout(LayoutKind.Sequential)]
public struct ParticleConstants
{
    public Matrix4x4 ViewProj;
}

public sealed class StaticGpuMesh : IDisposable
{
    public ID3D11Buffer VertexBuffer { get; }
    public ID3D11Buffer? IndexBuffer { get; }
    public int VertexCount { get; }
    public int IndexCount { get; }
    public PrimitiveTopology Topology { get; }

    public StaticGpuMesh(ID3D11Buffer vb, ID3D11Buffer? ib, int vertexCount, int indexCount, PrimitiveTopology topology)
    {
        VertexBuffer = vb;
        IndexBuffer = ib;
        VertexCount = vertexCount;
        IndexCount = indexCount;
        Topology = topology;
    }

    public void Dispose()
    {
        IndexBuffer?.Dispose();
        VertexBuffer.Dispose();
    }
}

public sealed unsafe class ScenePipeline : IDisposable
{
    private ID3D11VertexShader _worldVs = null!;
    private ID3D11PixelShader _worldPs = null!;
    private ID3D11InputLayout _worldLayout = null!;
    private ID3D11Buffer _worldCb = null!;

    private ID3D11VertexShader _skyVs = null!;
    private ID3D11PixelShader _skyPs = null!;
    private ID3D11Buffer _skyCb = null!;

    private ID3D11VertexShader _particleVs = null!;
    private ID3D11PixelShader _particlePs = null!;
    private ID3D11InputLayout _particleLayout = null!;
    private ID3D11Buffer _particleCb = null!;
    private ID3D11Buffer? _particleVb;
    private int _particleVbCapacity;

    private ID3D11RasterizerState _rasterSolid = null!;
    private ID3D11DepthStencilState _depthDefault = null!;
    private ID3D11DepthStencilState _depthReadOnly = null!;
    private ID3D11DepthStencilState _depthDisabled = null!;
    private ID3D11BlendState _blendOpaque = null!;
    private ID3D11BlendState _blendAdditive = null!;

    private bool _disposed;

    public void Initialize(ID3D11Device device)
    {
        var asm = typeof(ScenePipeline).Assembly;

        byte[] worldVsBytes = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneWorldVS.cso");
        byte[] worldPsBytes = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneWorldPS.cso");
        _worldVs = device.CreateVertexShader(worldVsBytes);
        _worldPs = device.CreatePixelShader(worldPsBytes);
        _worldLayout = device.CreateInputLayout(
        [
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
            new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 24, 0)
        ], worldVsBytes);
        _worldCb = device.CreateBuffer((uint)sizeof(WorldConstants), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);

        byte[] skyVsBytes = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneSkyVS.cso");
        byte[] skyPsBytes = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneSkyPS.cso");
        _skyVs = device.CreateVertexShader(skyVsBytes);
        _skyPs = device.CreatePixelShader(skyPsBytes);
        _skyCb = device.CreateBuffer((uint)sizeof(SkyConstants), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);

        byte[] partVsBytes = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneParticleVS.cso");
        byte[] partPsBytes = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneParticlePS.cso");
        _particleVs = device.CreateVertexShader(partVsBytes);
        _particlePs = device.CreatePixelShader(partPsBytes);
        _particleLayout = device.CreateInputLayout(
        [
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 12, 0),
            new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 20, 0)
        ], partVsBytes);
        _particleCb = device.CreateBuffer((uint)sizeof(ParticleConstants), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);

        _rasterSolid = device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None,
            DepthClipEnable = true
        });

        _depthDefault = device.CreateDepthStencilState(new DepthStencilDescription
        {
            DepthEnable = true,
            DepthWriteMask = DepthWriteMask.All,
            DepthFunc = ComparisonFunction.LessEqual
        });

        _depthReadOnly = device.CreateDepthStencilState(new DepthStencilDescription
        {
            DepthEnable = true,
            DepthWriteMask = DepthWriteMask.Zero,
            DepthFunc = ComparisonFunction.LessEqual
        });

        _depthDisabled = device.CreateDepthStencilState(new DepthStencilDescription
        {
            DepthEnable = false,
            DepthWriteMask = DepthWriteMask.Zero,
            DepthFunc = ComparisonFunction.Always
        });

        var opaqueDesc = new BlendDescription { AlphaToCoverageEnable = false, IndependentBlendEnable = false };
        opaqueDesc.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = false,
            RenderTargetWriteMask = ColorWriteEnable.All
        };
        _blendOpaque = device.CreateBlendState(opaqueDesc);

        var addDesc = new BlendDescription { AlphaToCoverageEnable = false, IndependentBlendEnable = false };
        addDesc.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = true,
            SourceBlend = Blend.One,
            DestinationBlend = Blend.One,
            BlendOperation = BlendOperation.Add,
            SourceBlendAlpha = Blend.One,
            DestinationBlendAlpha = Blend.One,
            BlendOperationAlpha = BlendOperation.Add,
            RenderTargetWriteMask = ColorWriteEnable.All
        };
        _blendAdditive = device.CreateBlendState(addDesc);
    }

    public void DrawSky(ID3D11DeviceContext ctx, in SkyConstants sky)
    {
        MappedSubresource map = ctx.Map(_skyCb, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try { *(SkyConstants*)map.DataPointer = sky; }
        finally { ctx.Unmap(_skyCb, 0); }

        ctx.OMSetBlendState(_blendOpaque, new Color4(0, 0, 0, 0), uint.MaxValue);
        ctx.OMSetDepthStencilState(_depthDisabled);
        ctx.RSSetState(_rasterSolid);
        ctx.IASetInputLayout(null);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_skyVs);
        ctx.PSSetShader(_skyPs);
        ctx.PSSetConstantBuffer(0, _skyCb);
        ctx.Draw(3, 0);
    }

    public void BeginWorldPass(ID3D11DeviceContext ctx)
    {
        ctx.OMSetBlendState(_blendOpaque, new Color4(0, 0, 0, 0), uint.MaxValue);
        ctx.OMSetDepthStencilState(_depthDefault);
        ctx.RSSetState(_rasterSolid);
        ctx.IASetInputLayout(_worldLayout);
        ctx.VSSetShader(_worldVs);
        ctx.PSSetShader(_worldPs);
        ctx.VSSetConstantBuffer(0, _worldCb);
        ctx.PSSetConstantBuffer(0, _worldCb);
    }

    public void UpdateWorldConstants(ID3D11DeviceContext ctx, in WorldConstants cb)
    {
        MappedSubresource map = ctx.Map(_worldCb, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try { *(WorldConstants*)map.DataPointer = cb; }
        finally { ctx.Unmap(_worldCb, 0); }
    }

    public void DrawStaticMesh(ID3D11DeviceContext ctx, StaticGpuMesh mesh)
    {
        ctx.IASetPrimitiveTopology(mesh.Topology);
        ctx.IASetVertexBuffer(0, mesh.VertexBuffer, (uint)sizeof(WorldVertex), 0);
        if (mesh.IndexBuffer is not null && mesh.IndexCount > 0)
        {
            ctx.IASetIndexBuffer(mesh.IndexBuffer, Format.R32_UInt, 0);
            ctx.DrawIndexed((uint)mesh.IndexCount, 0, 0);
        }
        else if (mesh.VertexCount > 0)
        {
            ctx.Draw((uint)mesh.VertexCount, 0);
        }
    }

    public void DrawDynamicWorldBuffer(ID3D11DeviceContext ctx, ID3D11Buffer vb, int vertexCount, PrimitiveTopology topology = PrimitiveTopology.TriangleList)
    {
        if (vertexCount <= 0) return;
        ctx.IASetPrimitiveTopology(topology);
        ctx.IASetVertexBuffer(0, vb, (uint)sizeof(WorldVertex), 0);
        ctx.Draw((uint)vertexCount, 0);
    }

    public void DrawAdditiveParticles(ID3D11Device device, ID3D11DeviceContext ctx, in Matrix4x4 viewProj, ReadOnlySpan<ParticleVertex> vertices)
    {
        if (vertices.IsEmpty) return;

        if (_particleVb is null || _particleVbCapacity < vertices.Length)
        {
            _particleVb?.Dispose();
            _particleVbCapacity = Math.Max(vertices.Length + 256, 2048);
            _particleVb = device.CreateBuffer(
                (uint)(_particleVbCapacity * sizeof(ParticleVertex)),
                BindFlags.VertexBuffer,
                ResourceUsage.Dynamic,
                CpuAccessFlags.Write);
        }

        MappedSubresource map = ctx.Map(_particleVb, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            fixed (ParticleVertex* src = vertices)
            {
                long bytes = (long)vertices.Length * sizeof(ParticleVertex);
                Buffer.MemoryCopy(src, (void*)map.DataPointer, bytes, bytes);
            }
        }
        finally
        {
            ctx.Unmap(_particleVb, 0);
        }

        MappedSubresource cbMap = ctx.Map(_particleCb, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try { *(ParticleConstants*)cbMap.DataPointer = new ParticleConstants { ViewProj = viewProj }; }
        finally { ctx.Unmap(_particleCb, 0); }

        ctx.OMSetBlendState(_blendAdditive, new Color4(0, 0, 0, 0), uint.MaxValue);
        ctx.OMSetDepthStencilState(_depthReadOnly);
        ctx.RSSetState(_rasterSolid);
        ctx.IASetInputLayout(_particleLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.IASetVertexBuffer(0, _particleVb, (uint)sizeof(ParticleVertex), 0);
        ctx.VSSetShader(_particleVs);
        ctx.PSSetShader(_particlePs);
        ctx.VSSetConstantBuffer(0, _particleCb);
        ctx.Draw((uint)vertices.Length, 0);

        // Restore opaque state
        ctx.OMSetBlendState(_blendOpaque, new Color4(0, 0, 0, 0), uint.MaxValue);
        ctx.OMSetDepthStencilState(_depthDefault);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _blendAdditive?.Dispose();
        _blendOpaque?.Dispose();
        _depthDisabled?.Dispose();
        _depthReadOnly?.Dispose();
        _depthDefault?.Dispose();
        _rasterSolid?.Dispose();

        _particleVb?.Dispose();
        _particleCb?.Dispose();
        _particleLayout?.Dispose();
        _particlePs?.Dispose();
        _particleVs?.Dispose();

        _skyCb?.Dispose();
        _skyPs?.Dispose();
        _skyVs?.Dispose();

        _worldCb?.Dispose();
        _worldLayout?.Dispose();
        _worldPs?.Dispose();
        _worldVs?.Dispose();
    }
}
