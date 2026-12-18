using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace MonkeyBench.Engine.Rendering;

[StructLayout(LayoutKind.Sequential)]
public struct PbrVertex
{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector4 Color;
    public Vector2 TexCoord;
}

[StructLayout(LayoutKind.Sequential)]
public struct InstanceData
{
    public Vector4 Row0;
    public Vector4 Row1;
    public Vector4 Row2;
    public Vector4 Row3;
    /// <summary>RGB = tint multiplier, A = wind sway amplitude (0 for rigid objects).</summary>
    public Vector4 TintAndWind;

    public static InstanceData FromMatrix(in Matrix4x4 m, Vector3 tint, float windSway = 0f) => new()
    {
        Row0 = new Vector4(m.M11, m.M12, m.M13, m.M14),
        Row1 = new Vector4(m.M21, m.M22, m.M23, m.M24),
        Row2 = new Vector4(m.M31, m.M32, m.M33, m.M34),
        Row3 = new Vector4(m.M41, m.M42, m.M43, m.M44),
        TintAndWind = new Vector4(tint, windSway)
    };
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct PbrFrameConstants
{
    public Matrix4x4 ViewProj;
    public Matrix4x4 World;
    public Matrix4x4 LightViewProj;
    public Vector4 CameraPosAndTime;
    public Vector4 SunDirAndFogDensity;
    public Vector4 SunColorAndSpec;
    public Vector4 FogColorAndAmbient;
    public Vector4 SkyZenithAndCount;
    public Vector4 ClipPlaneAndFlags;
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
public struct ShadowConstants
{
    public Matrix4x4 LightViewProj;
    public Matrix4x4 World;
    public Vector4 TimeParam;
}

[StructLayout(LayoutKind.Sequential)]
public struct PostConstants
{
    public Vector4 Params0; // x=threshold, y=bloomIntensity, z=exposure, w=vignette
    public Vector4 TexelDir;
}

public sealed class StaticPbrMesh : IDisposable
{
    public ID3D11Buffer VertexBuffer { get; }
    public ID3D11Buffer IndexBuffer { get; }
    public int IndexCount { get; }

    public StaticPbrMesh(ID3D11Buffer vb, ID3D11Buffer ib, int indexCount)
    {
        VertexBuffer = vb;
        IndexBuffer = ib;
        IndexCount = indexCount;
    }

    public void Dispose()
    {
        IndexBuffer.Dispose();
        VertexBuffer.Dispose();
    }
}

public sealed unsafe class PbrScenePipeline : IDisposable
{
    private ID3D11Device _device = null!;

    // PBR shaders & layouts
    private ID3D11VertexShader _pbrVs = null!;
    private ID3D11VertexShader _instancedVs = null!;
    private ID3D11PixelShader _pbrPs = null!;
    private ID3D11PixelShader _neonPbrPs = null!;
    private ID3D11InputLayout _pbrLayout = null!;
    private ID3D11InputLayout _instancedLayout = null!;
    private ID3D11Buffer _pbrCb = null!;

    // Shadow shaders & map
    private ID3D11VertexShader _shadowVs = null!;
    private ID3D11VertexShader _shadowInstancedVs = null!;
    private ID3D11Buffer _shadowCb = null!;
    private ID3D11Texture2D? _shadowTex;
    private ID3D11DepthStencilView? _shadowDsv;
    private ID3D11ShaderResourceView? _shadowSrv;
    public int ShadowMapSize { get; private set; }

    // Sky & Particle shaders
    private ID3D11VertexShader _skyVs = null!;
    private ID3D11PixelShader _skyPs = null!;
    private ID3D11PixelShader _neonSkyPs = null!;
    private ID3D11Buffer _skyCb = null!;
    private ID3D11VertexShader _particleVs = null!;
    private ID3D11PixelShader _particlePs = null!;
    private ID3D11InputLayout _particleLayout = null!;
    private ID3D11Buffer _particleCb = null!;
    private ID3D11Buffer? _particleVb;
    private int _particleVbCap;

    // HDR + Multi-pass Bloom + Planar Reflection targets
    private ID3D11PixelShader _bloomExtractPs = null!;
    private ID3D11PixelShader _bloomBlurPs = null!;
    private ID3D11PixelShader _toneMapPs = null!;
    private ID3D11PixelShader _fxaaToneMapPs = null!;
    private ID3D11Buffer _postCb = null!;

    private ID3D11Texture2D? _hdrColorTex;
    private ID3D11RenderTargetView? _hdrRtv;
    private ID3D11ShaderResourceView? _hdrSrv;
    private ID3D11Texture2D? _hdrDepthTex;
    private ID3D11DepthStencilView? _hdrDsv;
    private int _hdrWidth;
    private int _hdrHeight;

    private ID3D11Texture2D? _bloomATex;
    private ID3D11RenderTargetView? _bloomARtv;
    private ID3D11ShaderResourceView? _bloomASrv;
    private ID3D11Texture2D? _bloomBTex;
    private ID3D11RenderTargetView? _bloomBRtv;
    private ID3D11ShaderResourceView? _bloomBSrv;
    private int _bloomW;
    private int _bloomH;

    private ID3D11Texture2D? _reflColorTex;
    private ID3D11RenderTargetView? _reflRtv;
    private ID3D11ShaderResourceView? _reflSrv;
    private ID3D11Texture2D? _reflDepthTex;
    private ID3D11DepthStencilView? _reflDsv;
    private int _reflW;
    private int _reflH;

    // States & Samplers
    private ID3D11SamplerState _anisoSampler = null!;
    private ID3D11SamplerState _shadowSampler = null!;
    private ID3D11SamplerState _clampSampler = null!;
    private ID3D11RasterizerState _rasterDefault = null!;
    private ID3D11RasterizerState _rasterShadow = null!;
    private ID3D11DepthStencilState _depthDefault = null!;
    private ID3D11DepthStencilState _depthReadOnly = null!;
    private ID3D11DepthStencilState _depthDisabled = null!;
    private ID3D11BlendState _blendOpaque = null!;
    private ID3D11BlendState _blendAdditive = null!;

    private bool _disposed;

    public void Initialize(ID3D11Device device, int shadowMapSize = 2048, bool allocateShadow = true, bool allocateReflection = true)
    {
        _device = device;
        var asm = typeof(PbrScenePipeline).Assembly;

        byte[] pbrVs = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.ScenePbrVS.cso");
        byte[] instVs = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneInstancedVS.cso");
        byte[] pbrPs = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.ScenePbrPS.cso");
        byte[] neonPbrPs = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneNeonPbrPS.cso");
        _pbrVs = device.CreateVertexShader(pbrVs);
        _instancedVs = device.CreateVertexShader(instVs);
        _pbrPs = device.CreatePixelShader(pbrPs);
        _neonPbrPs = device.CreatePixelShader(neonPbrPs);

        _pbrLayout = device.CreateInputLayout(
        [
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
            new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 24, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 40, 0)
        ], pbrVs);

        _instancedLayout = device.CreateInputLayout(
        [
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
            new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 24, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 40, 0),
            new InputElementDescription("INSTANCE", 0, Format.R32G32B32A32_Float, 0, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INSTANCE", 1, Format.R32G32B32A32_Float, 16, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INSTANCE", 2, Format.R32G32B32A32_Float, 32, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INSTANCE", 3, Format.R32G32B32A32_Float, 48, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INSTANCE", 4, Format.R32G32B32A32_Float, 64, 1, InputClassification.PerInstanceData, 1)
        ], instVs);

        _pbrCb = device.CreateBuffer((uint)sizeof(PbrFrameConstants), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);

        byte[] shVs = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneShadowVS.cso");
        byte[] shInstVs = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneShadowInstancedVS.cso");
        _shadowVs = device.CreateVertexShader(shVs);
        _shadowInstancedVs = device.CreateVertexShader(shInstVs);
        _shadowCb = device.CreateBuffer((uint)sizeof(ShadowConstants), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);

        byte[] skyVs = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneSkyVS.cso");
        byte[] skyPs = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneSkyPS.cso");
        byte[] neonSkyPs = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneNeonSkyPS.cso");
        _skyVs = device.CreateVertexShader(skyVs);
        _skyPs = device.CreatePixelShader(skyPs);
        _neonSkyPs = device.CreatePixelShader(neonSkyPs);
        _skyCb = device.CreateBuffer((uint)sizeof(SkyConstants), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);

        byte[] partVs = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneParticleVS.cso");
        byte[] partPs = EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.SceneParticlePS.cso");
        _particleVs = device.CreateVertexShader(partVs);
        _particlePs = device.CreatePixelShader(partPs);
        _particleLayout = device.CreateInputLayout(
        [
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 12, 0),
            new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 20, 0)
        ], partVs);
        _particleCb = device.CreateBuffer((uint)sizeof(ParticleConstants), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);

        _bloomExtractPs = device.CreatePixelShader(EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.PostBloomExtractPS.cso"));
        _bloomBlurPs = device.CreatePixelShader(EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.PostBloomBlurPS.cso"));
        _toneMapPs = device.CreatePixelShader(EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.PostToneMapPS.cso"));
        _fxaaToneMapPs = device.CreatePixelShader(EmbeddedShaderLoader.LoadRequired(asm, "MonkeyBench.Engine.Shaders.PostFxaaToneMapPS.cso"));
        _postCb = device.CreateBuffer((uint)sizeof(PostConstants), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);

        _anisoSampler = device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.Anisotropic,
            MaxAnisotropy = 16,
            AddressU = TextureAddressMode.Wrap,
            AddressV = TextureAddressMode.Wrap,
            AddressW = TextureAddressMode.Wrap,
            ComparisonFunc = ComparisonFunction.Always,
            MinLOD = 0f,
            MaxLOD = float.MaxValue
        });

        _shadowSampler = device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.ComparisonMinMagLinearMipPoint,
            AddressU = TextureAddressMode.Border,
            AddressV = TextureAddressMode.Border,
            AddressW = TextureAddressMode.Border,
            BorderColor = new Color4(1f, 1f, 1f, 1f),
            ComparisonFunc = ComparisonFunction.LessEqual,
            MinLOD = 0f,
            MaxLOD = float.MaxValue
        });

        _clampSampler = device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            ComparisonFunc = ComparisonFunction.Always,
            MinLOD = 0f,
            MaxLOD = float.MaxValue
        });

        _rasterDefault = device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None,
            DepthClipEnable = true
        });

        _rasterShadow = device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None,
            DepthBias = 1200,
            SlopeScaledDepthBias = 1.6f,
            DepthBiasClamp = 0.01f,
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
        opaqueDesc.RenderTarget[0] = new RenderTargetBlendDescription { BlendEnable = false, RenderTargetWriteMask = ColorWriteEnable.All };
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

        if (allocateShadow && shadowMapSize > 0)
        {
            EnsureShadowMap(shadowMapSize);
        }

        if (allocateReflection)
        {
            EnsureReflectionTarget(960, 540);
        }
    }

    public void EnsureShadowMap(int size)
    {
        size = Math.Clamp(size, 1024, 4096);
        if (_shadowTex is not null && ShadowMapSize == size) return;

        _shadowSrv?.Dispose(); _shadowDsv?.Dispose(); _shadowTex?.Dispose();
        ShadowMapSize = size;

        _shadowTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)size,
            Height = (uint)size,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.R32_Typeless,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.DepthStencil | BindFlags.ShaderResource
        });

        _shadowDsv = _device.CreateDepthStencilView(_shadowTex, new DepthStencilViewDescription
        {
            Format = Format.D32_Float,
            ViewDimension = DepthStencilViewDimension.Texture2D
        });

        _shadowSrv = _device.CreateShaderResourceView(_shadowTex, new ShaderResourceViewDescription
        {
            Format = Format.R32_Float,
            ViewDimension = ShaderResourceViewDimension.Texture2D,
            Texture2D = new Texture2DShaderResourceView { MipLevels = 1, MostDetailedMip = 0 }
        });
    }

    public void EnsureHdrTargets(int width, int height)
    {
        width = Math.Clamp(width, 64, 4096);
        height = Math.Clamp(height, 64, 4096);
        if (_hdrColorTex is not null && _hdrWidth == width && _hdrHeight == height) return;

        ReleaseHdrTargets();
        _hdrWidth = width;
        _hdrHeight = height;

        (_hdrColorTex, _hdrRtv, _hdrSrv) = CreateColorTarget(width, height, Format.R16G16B16A16_Float);
        _hdrDepthTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.D24_UNorm_S8_UInt,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.DepthStencil
        });
        _hdrDsv = _device.CreateDepthStencilView(_hdrDepthTex);

        _bloomW = Math.Max(32, width / 2);
        _bloomH = Math.Max(32, height / 2);
        (_bloomATex, _bloomARtv, _bloomASrv) = CreateColorTarget(_bloomW, _bloomH, Format.R16G16B16A16_Float);
        (_bloomBTex, _bloomBRtv, _bloomBSrv) = CreateColorTarget(_bloomW, _bloomH, Format.R16G16B16A16_Float);
    }

    public void EnsureReflectionTarget(int width, int height)
    {
        if (_reflColorTex is not null && _reflW == width && _reflH == height) return;
        _reflDsv?.Dispose(); _reflDepthTex?.Dispose();
        _reflSrv?.Dispose(); _reflRtv?.Dispose(); _reflColorTex?.Dispose();

        _reflW = width;
        _reflH = height;
        (_reflColorTex, _reflRtv, _reflSrv) = CreateColorTarget(width, height, Format.R16G16B16A16_Float);
        _reflDepthTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.D24_UNorm_S8_UInt,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.DepthStencil
        });
        _reflDsv = _device.CreateDepthStencilView(_reflDepthTex);
    }

    public void BeginShadowPass(ID3D11DeviceContext ctx)
    {
        // Unbind SRVs so shadow map DSV is not simultaneously bound as SRV
        UnbindAllPsSrvs(ctx);
        ctx.OMSetRenderTargets((ID3D11RenderTargetView)null!, _shadowDsv);
        ctx.RSSetViewport(new Viewport(0, 0, ShadowMapSize, ShadowMapSize, 0f, 1f));
        ctx.ClearDepthStencilView(_shadowDsv!, DepthStencilClearFlags.Depth, 1.0f, 0);
        ctx.RSSetState(_rasterShadow);
        ctx.OMSetDepthStencilState(_depthDefault);
        ctx.PSSetShader(null!);
        ctx.VSSetConstantBuffer(0, _shadowCb);
    }

    public void DrawShadowStatic(ID3D11DeviceContext ctx, StaticPbrMesh mesh, in Matrix4x4 lightViewProj, in Matrix4x4 world, float time)
    {
        UpdateShadowCb(ctx, lightViewProj, world, time);
        ctx.IASetInputLayout(_pbrLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.IASetVertexBuffer(0, mesh.VertexBuffer, (uint)sizeof(PbrVertex), 0);
        ctx.IASetIndexBuffer(mesh.IndexBuffer, Format.R32_UInt, 0);
        ctx.VSSetShader(_shadowVs);
        ctx.DrawIndexed((uint)mesh.IndexCount, 0, 0);
    }

    public void DrawShadowInstanced(ID3D11DeviceContext ctx, StaticPbrMesh mesh, ID3D11Buffer instanceVb, int instanceCount, in Matrix4x4 lightViewProj, float time)
    {
        if (instanceCount <= 0) return;
        UpdateShadowCb(ctx, lightViewProj, Matrix4x4.Identity, time);
        ctx.IASetInputLayout(_instancedLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.IASetVertexBuffer(0, mesh.VertexBuffer, (uint)sizeof(PbrVertex), 0);
        ctx.IASetVertexBuffer(1, instanceVb, (uint)sizeof(InstanceData), 0);
        ctx.IASetIndexBuffer(mesh.IndexBuffer, Format.R32_UInt, 0);
        ctx.VSSetShader(_shadowInstancedVs);
        ctx.DrawIndexedInstanced((uint)mesh.IndexCount, (uint)instanceCount, 0, 0, 0);
    }

    public void BeginReflectionPass(ID3D11DeviceContext ctx)
        => BeginReflectionPass(ctx, new Color4(0.15f, 0.25f, 0.38f, 1f));

    public void BeginReflectionPass(ID3D11DeviceContext ctx, Color4 clearColor)
    {
        UnbindAllPsSrvs(ctx);
        ctx.OMSetRenderTargets(_reflRtv!, _reflDsv);
        ctx.RSSetViewport(new Viewport(0, 0, _reflW, _reflH, 0f, 1f));
        ctx.ClearRenderTargetView(_reflRtv!, clearColor);
        ctx.ClearDepthStencilView(_reflDsv!, DepthStencilClearFlags.Depth | DepthStencilClearFlags.Stencil, 1f, 0);
    }

    public void BeginDirectPass(ID3D11DeviceContext ctx, OffscreenViewportTarget outputTarget, Color4 clearColor)
    {
        UnbindAllPsSrvs(ctx);
        outputTarget.BindAndClear(ctx, clearColor);
    }

    public void ReleaseOptionalPostTargets()
    {
        ReleaseHdrTargets();
        _reflDsv?.Dispose(); _reflDepthTex?.Dispose();
        _reflSrv?.Dispose(); _reflRtv?.Dispose(); _reflColorTex?.Dispose();
        _reflDsv = null; _reflDepthTex = null;
        _reflSrv = null; _reflRtv = null; _reflColorTex = null;
        _reflW = 0; _reflH = 0;

        _shadowSrv?.Dispose(); _shadowDsv?.Dispose(); _shadowTex?.Dispose();
        _shadowSrv = null; _shadowDsv = null; _shadowTex = null;
        ShadowMapSize = 0;
    }

    public void BeginHdrPass(ID3D11DeviceContext ctx, int width, int height)
    {
        EnsureHdrTargets(width, height);
        UnbindAllPsSrvs(ctx);
        ctx.OMSetRenderTargets(_hdrRtv!, _hdrDsv);
        ctx.RSSetViewport(new Viewport(0, 0, _hdrWidth, _hdrHeight, 0f, 1f));
        ctx.ClearRenderTargetView(_hdrRtv!, new Color4(0.02f, 0.03f, 0.05f, 1f));
        ctx.ClearDepthStencilView(_hdrDsv!, DepthStencilClearFlags.Depth | DepthStencilClearFlags.Stencil, 1f, 0);
    }

    public void DrawSky(ID3D11DeviceContext ctx, in SkyConstants sky)
        => DrawSkyInternal(ctx, sky, _skyPs);

    public void DrawNeonSky(ID3D11DeviceContext ctx, in SkyConstants sky)
        => DrawSkyInternal(ctx, sky, _neonSkyPs);

    private void DrawSkyInternal(ID3D11DeviceContext ctx, in SkyConstants sky, ID3D11PixelShader pixelShader)
    {
        MappedSubresource map = ctx.Map(_skyCb, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try { *(SkyConstants*)map.DataPointer = sky; }
        finally { ctx.Unmap(_skyCb, 0); }

        ctx.OMSetBlendState(_blendOpaque, new Color4(0, 0, 0, 0), uint.MaxValue);
        ctx.OMSetDepthStencilState(_depthDisabled);
        ctx.RSSetState(_rasterDefault);
        ctx.IASetInputLayout(null!);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_skyVs);
        ctx.PSSetShader(pixelShader);
        ctx.PSSetConstantBuffer(0, _skyCb);
        ctx.Draw(3, 0);
    }

    public void BeginNeonPbrPass(ID3D11DeviceContext ctx, bool bindReflection = true)
    {
        ctx.OMSetBlendState(_blendOpaque, new Color4(0, 0, 0, 0), uint.MaxValue);
        ctx.OMSetDepthStencilState(_depthDefault);
        ctx.RSSetState(_rasterDefault);
        ctx.PSSetShader(_neonPbrPs);
        ctx.VSSetConstantBuffer(0, _pbrCb);
        ctx.PSSetConstantBuffer(0, _pbrCb);
        ctx.PSSetSampler(0, _anisoSampler);
        ctx.PSSetSampler(1, _shadowSampler);
        ctx.PSSetSampler(2, _clampSampler);
        ctx.PSSetShaderResource(3, _shadowSrv!);
        if (bindReflection && _reflSrv is not null)
        {
            ctx.PSSetShaderResource(4, _reflSrv);
        }
        else
        {
            ctx.PSSetShaderResource(4, null!);
        }
    }

    public void BeginPbrPass(ID3D11DeviceContext ctx, bool bindReflection = true)
    {
        ctx.OMSetBlendState(_blendOpaque, new Color4(0, 0, 0, 0), uint.MaxValue);
        ctx.OMSetDepthStencilState(_depthDefault);
        ctx.RSSetState(_rasterDefault);
        ctx.PSSetShader(_pbrPs);
        ctx.VSSetConstantBuffer(0, _pbrCb);
        ctx.PSSetConstantBuffer(0, _pbrCb);
        ctx.PSSetSampler(0, _anisoSampler);
        ctx.PSSetSampler(1, _shadowSampler);
        ctx.PSSetSampler(2, _clampSampler);
        ctx.PSSetShaderResource(3, _shadowSrv!);
        if (bindReflection && _reflSrv is not null)
        {
            ctx.PSSetShaderResource(4, _reflSrv);
        }
        else
        {
            ctx.PSSetShaderResource(4, null!);
        }
    }

    public void BindMaterial(ID3D11DeviceContext ctx, PbrMaterialTextures mat)
    {
        ctx.PSSetShaderResource(0, mat.AlbedoSrv);
        ctx.PSSetShaderResource(1, mat.NormalSrv);
        ctx.PSSetShaderResource(2, mat.RoughnessSrv);
    }

    public void UpdatePbrConstants(ID3D11DeviceContext ctx, in PbrFrameConstants cb)
    {
        MappedSubresource map = ctx.Map(_pbrCb, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try { *(PbrFrameConstants*)map.DataPointer = cb; }
        finally { ctx.Unmap(_pbrCb, 0); }
    }

    public void DrawPbrStatic(ID3D11DeviceContext ctx, StaticPbrMesh mesh)
    {
        ctx.IASetInputLayout(_pbrLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.IASetVertexBuffer(0, mesh.VertexBuffer, (uint)sizeof(PbrVertex), 0);
        ctx.IASetIndexBuffer(mesh.IndexBuffer, Format.R32_UInt, 0);
        ctx.VSSetShader(_pbrVs);
        ctx.DrawIndexed((uint)mesh.IndexCount, 0, 0);
    }

    public void DrawPbrInstanced(ID3D11DeviceContext ctx, StaticPbrMesh mesh, ID3D11Buffer instanceVb, int instanceCount)
    {
        if (instanceCount <= 0) return;
        ctx.IASetInputLayout(_instancedLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.IASetVertexBuffer(0, mesh.VertexBuffer, (uint)sizeof(PbrVertex), 0);
        ctx.IASetVertexBuffer(1, instanceVb, (uint)sizeof(InstanceData), 0);
        ctx.IASetIndexBuffer(mesh.IndexBuffer, Format.R32_UInt, 0);
        ctx.VSSetShader(_instancedVs);
        ctx.DrawIndexedInstanced((uint)mesh.IndexCount, (uint)instanceCount, 0, 0, 0);
    }

    public void DrawAdditiveParticles(ID3D11DeviceContext ctx, in Matrix4x4 viewProj, ReadOnlySpan<ParticleVertex> vertices)
    {
        if (vertices.IsEmpty) return;

        if (_particleVb is null || _particleVbCap < vertices.Length)
        {
            _particleVb?.Dispose();
            _particleVbCap = Math.Max(vertices.Length + 1024, 4096);
            _particleVb = _device.CreateBuffer(
                (uint)(_particleVbCap * sizeof(ParticleVertex)),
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
        finally { ctx.Unmap(_particleVb, 0); }

        MappedSubresource cbMap = ctx.Map(_particleCb, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try { *(ParticleConstants*)cbMap.DataPointer = new ParticleConstants { ViewProj = viewProj }; }
        finally { ctx.Unmap(_particleCb, 0); }

        ctx.OMSetBlendState(_blendAdditive, new Color4(0, 0, 0, 0), uint.MaxValue);
        ctx.OMSetDepthStencilState(_depthReadOnly);
        ctx.RSSetState(_rasterDefault);
        ctx.IASetInputLayout(_particleLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.IASetVertexBuffer(0, _particleVb, (uint)sizeof(ParticleVertex), 0);
        ctx.VSSetShader(_particleVs);
        ctx.PSSetShader(_particlePs);
        ctx.VSSetConstantBuffer(0, _particleCb);
        ctx.Draw((uint)vertices.Length, 0);

        ctx.OMSetBlendState(_blendOpaque, new Color4(0, 0, 0, 0), uint.MaxValue);
        ctx.OMSetDepthStencilState(_depthDefault);
    }

    public void ExecuteHdrBloomAndToneMap(
        ID3D11DeviceContext ctx,
        OffscreenViewportTarget outputTarget,
        float bloomThreshold,
        float bloomIntensity,
        float exposure,
        float vignette,
        int blurIterations = 2)
    {
        if (outputTarget.RenderTargetView is null) return;

        ctx.OMSetBlendState(_blendOpaque, new Color4(0, 0, 0, 0), uint.MaxValue);
        ctx.OMSetDepthStencilState(_depthDisabled);
        ctx.RSSetState(_rasterDefault);
        ctx.IASetInputLayout(null!);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_skyVs);
        ctx.PSSetSampler(0, _clampSampler);
        ctx.PSSetConstantBuffer(0, _postCb);

        // 1. Bright-pass extract -> BloomA
        UnbindAllPsSrvs(ctx);
        ctx.OMSetRenderTargets(_bloomARtv!, null);
        ctx.RSSetViewport(new Viewport(0, 0, _bloomW, _bloomH, 0f, 1f));
        UpdatePostCb(ctx, new Vector4(bloomThreshold, bloomIntensity, exposure, vignette), Vector4.Zero);
        ctx.PSSetShader(_bloomExtractPs);
        ctx.PSSetShaderResource(0, _hdrSrv!);
        ctx.Draw(3, 0);

        // 2. Multi-pass separable Gaussian blur (H + V ping-pong)
        float tx = 1.0f / _bloomW;
        float ty = 1.0f / _bloomH;
        ctx.PSSetShader(_bloomBlurPs);

        for (int i = 0; i < Math.Clamp(blurIterations, 1, 5); i++)
        {
            float spread = 1.0f + i * 0.65f;

            // Horizontal: BloomA -> BloomB
            UnbindAllPsSrvs(ctx);
            ctx.OMSetRenderTargets(_bloomBRtv!, null);
            UpdatePostCb(ctx, new Vector4(bloomThreshold, bloomIntensity, exposure, vignette), new Vector4(tx * spread, 0f, 0f, 0f));
            ctx.PSSetShaderResource(0, _bloomASrv!);
            ctx.Draw(3, 0);

            // Vertical: BloomB -> BloomA
            UnbindAllPsSrvs(ctx);
            ctx.OMSetRenderTargets(_bloomARtv!, null);
            UpdatePostCb(ctx, new Vector4(bloomThreshold, bloomIntensity, exposure, vignette), new Vector4(0f, ty * spread, 0f, 0f));
            ctx.PSSetShaderResource(0, _bloomBSrv!);
            ctx.Draw(3, 0);
        }

        // 3. ACES Filmic Tone Mapping + Bloom composite -> final viewport target
        UnbindAllPsSrvs(ctx);
        ctx.OMSetRenderTargets(outputTarget.RenderTargetView, null);
        ctx.RSSetViewport(new Viewport(0, 0, outputTarget.Width, outputTarget.Height, 0f, 1f));
        UpdatePostCb(ctx, new Vector4(bloomThreshold, bloomIntensity, exposure, vignette), Vector4.Zero);
        ctx.PSSetShader(_toneMapPs);
        ctx.PSSetShaderResource(0, _hdrSrv!);
        ctx.PSSetShaderResource(1, _bloomASrv!);
        ctx.Draw(3, 0);

        UnbindAllPsSrvs(ctx);
    }

    public void ExecuteHdrBloomAndFxaaToneMap(
        ID3D11DeviceContext ctx,
        OffscreenViewportTarget outputTarget,
        float bloomThreshold,
        float bloomIntensity,
        float exposure,
        float vignette,
        int blurIterations,
        float fxaaStrength)
    {
        if (outputTarget.RenderTargetView is null) return;

        ctx.OMSetBlendState(_blendOpaque, new Color4(0, 0, 0, 0), uint.MaxValue);
        ctx.OMSetDepthStencilState(_depthDisabled);
        ctx.RSSetState(_rasterDefault);
        ctx.IASetInputLayout(null!);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_skyVs);
        ctx.PSSetSampler(0, _clampSampler);
        ctx.PSSetConstantBuffer(0, _postCb);

        // 1. Bright-pass extract -> BloomA
        UnbindAllPsSrvs(ctx);
        ctx.OMSetRenderTargets(_bloomARtv!, null);
        ctx.RSSetViewport(new Viewport(0, 0, _bloomW, _bloomH, 0f, 1f));
        UpdatePostCb(ctx, new Vector4(bloomThreshold, bloomIntensity, exposure, vignette), Vector4.Zero);
        ctx.PSSetShader(_bloomExtractPs);
        ctx.PSSetShaderResource(0, _hdrSrv!);
        ctx.Draw(3, 0);

        // 2. Multi-pass separable Gaussian blur (H + V ping-pong)
        float tx = 1.0f / _bloomW;
        float ty = 1.0f / _bloomH;
        ctx.PSSetShader(_bloomBlurPs);

        for (int i = 0; i < Math.Clamp(blurIterations, 1, 5); i++)
        {
            float spread = 1.0f + i * 0.65f;

            UnbindAllPsSrvs(ctx);
            ctx.OMSetRenderTargets(_bloomBRtv!, null);
            UpdatePostCb(ctx, new Vector4(bloomThreshold, bloomIntensity, exposure, vignette), new Vector4(tx * spread, 0f, 0f, 0f));
            ctx.PSSetShaderResource(0, _bloomASrv!);
            ctx.Draw(3, 0);

            UnbindAllPsSrvs(ctx);
            ctx.OMSetRenderTargets(_bloomARtv!, null);
            UpdatePostCb(ctx, new Vector4(bloomThreshold, bloomIntensity, exposure, vignette), new Vector4(0f, ty * spread, 0f, 0f));
            ctx.PSSetShaderResource(0, _bloomBSrv!);
            ctx.Draw(3, 0);
        }

        // 3. ACES Filmic Tone Mapping + Bloom + FXAA -> final viewport target
        UnbindAllPsSrvs(ctx);
        ctx.OMSetRenderTargets(outputTarget.RenderTargetView, null);
        ctx.RSSetViewport(new Viewport(0, 0, outputTarget.Width, outputTarget.Height, 0f, 1f));
        UpdatePostCb(
            ctx,
            new Vector4(bloomThreshold, bloomIntensity, exposure, vignette),
            new Vector4(1.0f / Math.Max(1, outputTarget.Width), 1.0f / Math.Max(1, outputTarget.Height), fxaaStrength, 0f));
        ctx.PSSetShader(_fxaaToneMapPs);
        ctx.PSSetShaderResource(0, _hdrSrv!);
        ctx.PSSetShaderResource(1, _bloomASrv!);
        ctx.Draw(3, 0);

        UnbindAllPsSrvs(ctx);
    }

    private void UpdateShadowCb(ID3D11DeviceContext ctx, in Matrix4x4 lightViewProj, in Matrix4x4 world, float time)
    {
        MappedSubresource map = ctx.Map(_shadowCb, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            *(ShadowConstants*)map.DataPointer = new ShadowConstants
            {
                LightViewProj = lightViewProj,
                World = world,
                TimeParam = new Vector4(time, 0f, 0f, 0f)
            };
        }
        finally { ctx.Unmap(_shadowCb, 0); }
    }

    private void UpdatePostCb(ID3D11DeviceContext ctx, Vector4 params0, Vector4 texelDir)
    {
        MappedSubresource map = ctx.Map(_postCb, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            *(PostConstants*)map.DataPointer = new PostConstants
            {
                Params0 = params0,
                TexelDir = texelDir
            };
        }
        finally { ctx.Unmap(_postCb, 0); }
    }

    private (ID3D11Texture2D, ID3D11RenderTargetView, ID3D11ShaderResourceView) CreateColorTarget(int w, int h, Format fmt)
    {
        ID3D11Texture2D tex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)w,
            Height = (uint)h,
            MipLevels = 1,
            ArraySize = 1,
            Format = fmt,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource
        });
        ID3D11RenderTargetView rtv = _device.CreateRenderTargetView(tex);
        ID3D11ShaderResourceView srv = _device.CreateShaderResourceView(tex);
        return (tex, rtv, srv);
    }

    private static void UnbindAllPsSrvs(ID3D11DeviceContext ctx)
    {
        for (uint slot = 0; slot < 5; slot++)
        {
            ctx.PSSetShaderResource(slot, null!);
        }
    }

    private void ReleaseHdrTargets()
    {
        _bloomBSrv?.Dispose(); _bloomBRtv?.Dispose(); _bloomBTex?.Dispose();
        _bloomASrv?.Dispose(); _bloomARtv?.Dispose(); _bloomATex?.Dispose();
        _hdrDsv?.Dispose(); _hdrDepthTex?.Dispose();
        _hdrSrv?.Dispose(); _hdrRtv?.Dispose(); _hdrColorTex?.Dispose();
        _bloomBSrv = null; _bloomBRtv = null; _bloomBTex = null;
        _bloomASrv = null; _bloomARtv = null; _bloomATex = null;
        _hdrDsv = null; _hdrDepthTex = null;
        _hdrSrv = null; _hdrRtv = null; _hdrColorTex = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        ReleaseHdrTargets();
        _reflDsv?.Dispose(); _reflDepthTex?.Dispose();
        _reflSrv?.Dispose(); _reflRtv?.Dispose(); _reflColorTex?.Dispose();
        _shadowSrv?.Dispose(); _shadowDsv?.Dispose(); _shadowTex?.Dispose();

        _blendAdditive?.Dispose(); _blendOpaque?.Dispose();
        _depthDisabled?.Dispose(); _depthReadOnly?.Dispose(); _depthDefault?.Dispose();
        _rasterShadow?.Dispose(); _rasterDefault?.Dispose();
        _clampSampler?.Dispose(); _shadowSampler?.Dispose(); _anisoSampler?.Dispose();

        _postCb?.Dispose(); _fxaaToneMapPs?.Dispose(); _toneMapPs?.Dispose(); _bloomBlurPs?.Dispose(); _bloomExtractPs?.Dispose();
        _particleVb?.Dispose(); _particleCb?.Dispose(); _particleLayout?.Dispose(); _particlePs?.Dispose(); _particleVs?.Dispose();
        _skyCb?.Dispose(); _neonSkyPs?.Dispose(); _skyPs?.Dispose(); _skyVs?.Dispose();
        _shadowCb?.Dispose(); _shadowInstancedVs?.Dispose(); _shadowVs?.Dispose();
        _pbrCb?.Dispose(); _instancedLayout?.Dispose(); _pbrLayout?.Dispose(); _neonPbrPs?.Dispose(); _pbrPs?.Dispose(); _instancedVs?.Dispose(); _pbrVs?.Dispose();
    }
}
