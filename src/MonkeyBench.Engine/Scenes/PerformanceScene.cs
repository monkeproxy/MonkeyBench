using System.Numerics;
using System.Runtime.InteropServices;
using MonkeyBench.Core.Models;
using MonkeyBench.Engine.Rendering;
using Vortice.Direct3D11;

namespace MonkeyBench.Engine.Scenes;

/// <summary>
/// Mode 2 — Performance (Mid-range, Corporate, CAD &amp; Graphics workstations).
/// Unigine Valley-inspired 100% procedural open-world alpine valley featuring:
/// - High-resolution normal-mapped PBR terrain (mipmapped 16x anisotropic textures)
/// - 2048/4096 Dynamic Directional Shadow Mapping (PCF 3x3 soft shadows)
/// - Real Planar Lake Reflections with dual-scrolling animated water normal maps
/// - Thousands of DX11 hardware-instanced 5-tier pine trees, boulders, and tens of thousands of wind-swaying 3D grass tufts
/// - Multi-pass HDR Gaussian Bloom + ACES Filmic Tone Mapping
/// - Organic dual-phase camera choreography (High Panoramic Flight &lt;-&gt; Low Forest Trail Glide)
/// </summary>
public sealed class PerformanceScene : ISceneMode
{
    private const float WorldSize = 200f;
    private const float WaterLevel = 0.0f;

    private ID3D11Device _device = null!;
    private ID3D11DeviceContext _context = null!;
    private ulong _adapterVram;

    private PbrScenePipeline? _pipeline;
    private PbrMaterialTextures? _terrainMat;
    private PbrMaterialTextures? _foliageMat;
    private PbrMaterialTextures? _waterMat;

    private StaticPbrMesh? _terrainMesh;
    private StaticPbrMesh? _waterMesh;
    private StaticPbrMesh? _pineProto;
    private StaticPbrMesh? _boulderProto;
    private StaticPbrMesh? _grassProto;

    private ID3D11Buffer? _pineInstancesVb;
    private int _pineCount;
    private ID3D11Buffer? _boulderInstancesVb;
    private int _boulderCount;
    private ID3D11Buffer? _grassInstancesVb;
    private int _grassCount;

    private readonly List<ParticleVertex> _moteVertices = new(1024);
    private readonly Vector3[] _moteSeeds = new Vector3[140];

    private RenderDensity _builtDensity = RenderDensity.Standard;
    private double _elapsed;
    private bool _isPanoramicPhase = true;
    private bool _disposed;

    public TestMode Mode => TestMode.Performance;

    public string? SubtleCornerTag => _isPanoramicPhase
        ? "Mundo Aberto • Câmera Panorâmica"
        : "Mundo Aberto • Baixa Altitude";

    public void Initialize(ID3D11Device device, ID3D11DeviceContext context, ulong adapterDedicatedVramBytes)
    {
        _device = device;
        _context = context;
        _adapterVram = adapterDedicatedVramBytes;

        _pipeline = new PbrScenePipeline();
        _pipeline.Initialize(device, shadowMapSize: 2048);

        // Allocate procedural mipmapped PBR texture packs on demand (disposed immediately on mode exit)
        int texSize = adapterDedicatedVramBytes >= 1536UL * 1024 * 1024 ? 2048 : 1024;
        _terrainMat = ProceduralTextureGenerator.CreateMaterial(device, context, texSize, ProceduralMaterialStyle.AlpineNature, 101);
        _foliageMat = ProceduralTextureGenerator.CreateMaterial(device, context, texSize, ProceduralMaterialStyle.FoliageBark, 202);
        _waterMat = ProceduralTextureGenerator.CreateMaterial(device, context, Math.Min(texSize, 1024), ProceduralMaterialStyle.WaterRipples, 303);

        _pineProto = PbrMeshBuilder.BuildDetailedPinePrototype(device);
        _boulderProto = PbrMeshBuilder.BuildBoulderPrototype(device);
        _grassProto = PbrMeshBuilder.BuildGrassTuftPrototype(device);

        var rng = new Random(2026);
        for (int i = 0; i < _moteSeeds.Length; i++)
        {
            _moteSeeds[i] = new Vector3(
                (float)(rng.NextDouble() * 110.0 - 55.0),
                (float)(1.8 + rng.NextDouble() * 16.0),
                (float)(rng.NextDouble() * 110.0 - 55.0));
        }

        BuildWorldGeometry(RenderDensity.Standard);
    }

    public void Update(double deltaSeconds, AppSettings settings, bool isRunning)
    {
        if (settings.Density != _builtDensity)
        {
            BuildWorldGeometry(settings.Density);
        }

        if (!isRunning) return;
        _elapsed += deltaSeconds;
    }

    public void Render(ID3D11DeviceContext context, OffscreenViewportTarget outputTarget)
    {
        if (_pipeline is null || _terrainMesh is null || _waterMesh is null || _pineProto is null || _boulderProto is null || _grassProto is null)
        {
            return;
        }

        float t = (float)_elapsed;
        float aspect = Math.Max(0.25f, outputTarget.Width / (float)Math.Max(1, outputTarget.Height));
        const float fov = 1.02f;

        // Organic dual-camera choreography cycling smoothly every 28s
        const float cycleLen = 28f;
        float phase = (t % cycleLen) / cycleLen;
        float lowBlend = SmoothStep(0.38f, 0.52f, phase) * (1f - SmoothStep(0.86f, 0.98f, phase));
        _isPanoramicPhase = lowBlend < 0.5f;

        float panAngle = t * 0.13f;
        Vector3 panPos = new(MathF.Cos(panAngle) * 64f, 27f + MathF.Sin(t * 0.22f) * 4.5f, MathF.Sin(panAngle) * 64f);
        Vector3 panTarget = new(MathF.Sin(panAngle * 0.6f) * 10f, 3.2f, MathF.Cos(panAngle * 0.6f) * 10f);

        float trailAngle = t * 0.18f + 1.1f;
        float trailR = 35f + MathF.Sin(trailAngle * 2.0f) * 6.5f;
        float lx = MathF.Cos(trailAngle) * trailR;
        float lz = MathF.Sin(trailAngle) * trailR;
        float ly = MathF.Max(WaterLevel + 2.4f, SampleTerrainHeight(lx, lz) + 2.8f);
        Vector3 lowPos = new(lx, ly, lz);

        float lookA = trailAngle + 0.28f;
        float lookR = 34f + MathF.Sin(lookA * 2.0f) * 6.0f;
        float tx = MathF.Cos(lookA) * lookR;
        float tz = MathF.Sin(lookA) * lookR;
        float ty = MathF.Max(WaterLevel + 1.4f, SampleTerrainHeight(tx, tz) + 2.1f);
        Vector3 lowTarget = new(tx, ty, tz);

        Vector3 camPos = Vector3.Lerp(panPos, lowPos, lowBlend);
        Vector3 camTarget = Vector3.Lerp(panTarget, lowTarget, lowBlend);

        Matrix4x4 view = Matrix4x4.CreateLookAt(camPos, camTarget, Vector3.UnitY);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.3f, 340f);
        Matrix4x4 viewProj = view * proj;

        Vector3 forward = Vector3.Normalize(camTarget - camPos);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        Vector3 up = Vector3.Cross(right, forward);

        // Smooth golden-hour <-> crisp alpine daylight sun cycle
        float sunCycle = MathF.Sin(t * 0.055f) * 0.5f + 0.5f;
        Vector3 sunDir = Vector3.Normalize(new Vector3(0.64f, 0.25f + sunCycle * 0.40f, 0.52f));
        Vector3 skyZenith = Vector3.Lerp(new Vector3(0.08f, 0.14f, 0.30f), new Vector3(0.09f, 0.28f, 0.58f), sunCycle);
        Vector3 skyHorizon = Vector3.Lerp(new Vector3(0.82f, 0.52f, 0.34f), new Vector3(0.54f, 0.72f, 0.88f), sunCycle);
        Vector3 sunColor = Vector3.Lerp(new Vector3(1.15f, 0.78f, 0.45f), new Vector3(1.10f, 1.04f, 0.94f), sunCycle);

        // Directional Sun Orthographic Shadow Matrix covering the valley
        Vector3 sunEye = sunDir * 115f;
        Matrix4x4 lightView = Matrix4x4.CreateLookAt(sunEye, Vector3.Zero, Vector3.UnitY);
        Matrix4x4 lightProj = Matrix4x4.CreateOrthographic(175f, 175f, 10f, 260f);
        Matrix4x4 lightViewProj = lightView * lightProj;

        // ===== PASS 1: Dynamic Directional Shadow Map (2048x2048 / 4096x4096) =====
        _pipeline.BeginShadowPass(context);
        _pipeline.DrawShadowStatic(context, _terrainMesh, lightViewProj, Matrix4x4.Identity, t);
        if (_pineInstancesVb is not null)
            _pipeline.DrawShadowInstanced(context, _pineProto, _pineInstancesVb, _pineCount, lightViewProj, t);
        if (_boulderInstancesVb is not null)
            _pipeline.DrawShadowInstanced(context, _boulderProto, _boulderInstancesVb, _boulderCount, lightViewProj, t);

        // ===== PASS 2: Planar Lake Reflection Pass (mirrored camera across WaterLevel) =====
        Vector3 reflPos = new(camPos.X, WaterLevel * 2f - camPos.Y, camPos.Z);
        Vector3 reflTarget = new(camTarget.X, WaterLevel * 2f - camTarget.Y, camTarget.Z);
        Matrix4x4 reflView = Matrix4x4.CreateLookAt(reflPos, reflTarget, Vector3.UnitY);
        Matrix4x4 reflViewProj = reflView * proj;
        Vector3 reflFwd = Vector3.Normalize(reflTarget - reflPos);
        Vector3 reflRight = Vector3.Normalize(Vector3.Cross(reflFwd, Vector3.UnitY));
        Vector3 reflUp = Vector3.Cross(reflRight, reflFwd);

        _pipeline.BeginReflectionPass(context);
        _pipeline.DrawSky(context, new SkyConstants
        {
            CameraForwardAndFov = new Vector4(reflFwd, MathF.Tan(fov * 0.5f)),
            CameraRightAndAspect = new Vector4(reflRight, aspect),
            CameraUpAndTime = new Vector4(reflUp, t),
            SunDirAndShowSun = new Vector4(sunDir, 1f),
            ZenithColor = new Vector4(skyZenith, 1f),
            HorizonColor = new Vector4(skyHorizon, 1f),
            GroundColor = new Vector4(0.14f, 0.20f, 0.26f, 1f),
            SunColor = new Vector4(sunColor, 1f)
        });

        _pipeline.BeginPbrPass(context, bindReflection: false);
        var reflCb = new PbrFrameConstants
        {
            ViewProj = reflViewProj,
            World = Matrix4x4.Identity,
            LightViewProj = lightViewProj,
            CameraPosAndTime = new Vector4(reflPos, t),
            SunDirAndFogDensity = new Vector4(sunDir, 0.0062f),
            SunColorAndSpec = new Vector4(sunColor, 0.06f),
            FogColorAndAmbient = new Vector4(skyHorizon, 0.85f),
            SkyZenithAndCount = new Vector4(skyZenith, 0f),
            ClipPlaneAndFlags = new Vector4(0f, 1f, 0f, WaterLevel - 0.15f) // clip underwater geometry
        };
        _pipeline.UpdatePbrConstants(context, reflCb);
        _pipeline.BindMaterial(context, _terrainMat!);
        _pipeline.DrawPbrStatic(context, _terrainMesh);
        _pipeline.BindMaterial(context, _foliageMat!);
        if (_pineInstancesVb is not null)
            _pipeline.DrawPbrInstanced(context, _pineProto, _pineInstancesVb, _pineCount);

        // ===== PASS 3: Main HDR 3D World Pass (R16G16B16A16_Float) =====
        _pipeline.BeginHdrPass(context, outputTarget.Width, outputTarget.Height);
        _pipeline.DrawSky(context, new SkyConstants
        {
            CameraForwardAndFov = new Vector4(forward, MathF.Tan(fov * 0.5f)),
            CameraRightAndAspect = new Vector4(right, aspect),
            CameraUpAndTime = new Vector4(up, t),
            SunDirAndShowSun = new Vector4(sunDir, 1f),
            ZenithColor = new Vector4(skyZenith, 1f),
            HorizonColor = new Vector4(skyHorizon, 1f),
            GroundColor = new Vector4(0.14f, 0.20f, 0.26f, 1f),
            SunColor = new Vector4(sunColor, 1f)
        });

        _pipeline.BeginPbrPass(context, bindReflection: true);
        var mainCb = new PbrFrameConstants
        {
            ViewProj = viewProj,
            World = Matrix4x4.Identity,
            LightViewProj = lightViewProj,
            CameraPosAndTime = new Vector4(camPos, t),
            SunDirAndFogDensity = new Vector4(sunDir, 0.0056f),
            SunColorAndSpec = new Vector4(sunColor, 0.05f),
            FogColorAndAmbient = new Vector4(skyHorizon, 0.84f),
            SkyZenithAndCount = new Vector4(skyZenith, 0f),
            ClipPlaneAndFlags = new Vector4(0f, 0f, 0f, -1000f)
        };
        _pipeline.UpdatePbrConstants(context, mainCb);

        // Terrain
        _pipeline.BindMaterial(context, _terrainMat!);
        _pipeline.DrawPbrStatic(context, _terrainMesh);

        // Instanced Pine Forest, Boulders & Wind-Swaying Grass Fields
        _pipeline.BindMaterial(context, _foliageMat!);
        if (_pineInstancesVb is not null)
            _pipeline.DrawPbrInstanced(context, _pineProto, _pineInstancesVb, _pineCount);
        if (_boulderInstancesVb is not null)
            _pipeline.DrawPbrInstanced(context, _boulderProto, _boulderInstancesVb, _boulderCount);
        if (_grassInstancesVb is not null)
            _pipeline.DrawPbrInstanced(context, _grassProto, _grassInstancesVb, _grassCount);

        // Reflective Animated Lake
        _pipeline.BindMaterial(context, _waterMat!);
        _pipeline.DrawPbrStatic(context, _waterMesh);

        // Drifting sunlit pollen / atmosphere particles
        _moteVertices.Clear();
        Vector4 moteColor = new(sunColor.X, sunColor.Y, sunColor.Z, 0.45f);
        for (int i = 0; i < _moteSeeds.Length; i++)
        {
            Vector3 s = _moteSeeds[i];
            Vector3 pos = new(
                s.X + MathF.Sin(t * 0.45f + i) * 3.0f,
                s.Y + MathF.Cos(t * 0.65f + i * 0.6f) * 1.2f,
                s.Z + MathF.Cos(t * 0.40f + i * 1.3f) * 3.0f);
            ProceduralMeshBuilder.AppendBillboard(_moteVertices, pos, right, up, 0.24f, moteColor);
        }
        _pipeline.DrawAdditiveParticles(context, viewProj, CollectionsMarshal.AsSpan(_moteVertices));

        // ===== PASS 4: HDR Multi-Pass Bloom + ACES Filmic Tone Mapping =====
        int blurIters = _builtDensity == RenderDensity.High ? 3 : 2;
        _pipeline.ExecuteHdrBloomAndToneMap(
            context,
            outputTarget,
            bloomThreshold: 0.92f,
            bloomIntensity: 0.42f,
            exposure: 1.06f,
            vignette: 0.14f,
            blurIterations: blurIters);
    }

    private void BuildWorldGeometry(RenderDensity density)
    {
        _builtDensity = density;
        _terrainMesh?.Dispose();
        _waterMesh?.Dispose();
        _pineInstancesVb?.Dispose();
        _boulderInstancesVb?.Dispose();
        _grassInstancesVb?.Dispose();

        int shadowRes = (density == RenderDensity.High && _adapterVram >= 1536UL * 1024 * 1024) ? 4096 : 2048;
        _pipeline?.EnsureShadowMap(shadowRes);
        _pipeline?.EnsureReflectionTarget(density == RenderDensity.High ? 1280 : 960, density == RenderDensity.High ? 720 : 540);

        int gridN = density switch
        {
            RenderDensity.Low => 144,
            RenderDensity.High => 256,
            _ => 200
        };
        int pineTarget = density switch
        {
            RenderDensity.Low => 1100,
            RenderDensity.High => 3600,
            _ => 2200
        };
        int boulderTarget = density switch
        {
            RenderDensity.Low => 500,
            RenderDensity.High => 1600,
            _ => 1000
        };
        int grassTarget = density switch
        {
            RenderDensity.Low => 16000,
            RenderDensity.High => 55000,
            _ => 32000
        };

        BuildTerrain(gridN);
        BuildWaterPlane();
        BuildInstancedFoliage(pineTarget, boulderTarget, grassTarget);
    }

    private void BuildTerrain(int gridN)
    {
        float half = WorldSize * 0.5f;
        float step = WorldSize / gridN;
        int stride = gridN + 1;
        var heights = new float[stride * stride];

        Parallel.For(0, stride, z =>
        {
            float wz = -half + z * step;
            int row = z * stride;
            for (int x = 0; x <= gridN; x++)
            {
                float wx = -half + x * step;
                heights[row + x] = SampleTerrainHeight(wx, wz);
            }
        });

        var verts = new PbrVertex[stride * stride];
        Parallel.For(0, stride, z =>
        {
            float wz = -half + z * step;
            int row = z * stride;
            for (int x = 0; x <= gridN; x++)
            {
                float wx = -half + x * step;
                float h = heights[row + x];

                float hL = heights[row + Math.Max(0, x - 1)];
                float hR = heights[row + Math.Min(gridN, x + 1)];
                float hD = heights[Math.Max(0, z - 1) * stride + x];
                float hU = heights[Math.Min(gridN, z + 1) * stride + x];
                Vector3 normal = Vector3.Normalize(new Vector3(hL - hR, 2f * step, hD - hU));

                verts[row + x] = new PbrVertex
                {
                    Position = new Vector3(wx, h, wz),
                    Normal = normal,
                    Color = ColorTerrainVertex(wx, wz, h, normal.Y),
                    TexCoord = new Vector2(wx * 0.085f, wz * 0.085f)
                };
            }
        });

        var indices = new uint[gridN * gridN * 6];
        int p = 0;
        for (int z = 0; z < gridN; z++)
        {
            for (int x = 0; x < gridN; x++)
            {
                uint i0 = (uint)(z * stride + x);
                uint i1 = i0 + 1;
                uint i2 = (uint)((z + 1) * stride + x);
                uint i3 = i2 + 1;

                indices[p++] = i0; indices[p++] = i2; indices[p++] = i1;
                indices[p++] = i1; indices[p++] = i2; indices[p++] = i3;
            }
        }

        ID3D11Buffer vb = _device.CreateBuffer(verts, BindFlags.VertexBuffer);
        ID3D11Buffer ib = _device.CreateBuffer(indices, BindFlags.IndexBuffer);
        _terrainMesh = new StaticPbrMesh(vb, ib, indices.Length);
    }

    private void BuildWaterPlane()
    {
        var b = new PbrMeshBuilder();
        const int n = 48;
        const float size = 104f;
        float half = size * 0.5f;
        float step = size / n;
        Vector4 waterCol = new(0.08f, 0.24f, 0.36f, -1.0f);

        for (int z = 0; z < n; z++)
        {
            for (int x = 0; x < n; x++)
            {
                float x0 = -half + x * step;
                float z0 = -half + z * step;
                float x1 = x0 + step;
                float z1 = z0 + step;
                b.AddQuad(
                    new Vector3(x0, WaterLevel, z0),
                    new Vector3(x1, WaterLevel, z0),
                    new Vector3(x1, WaterLevel, z1),
                    new Vector3(x0, WaterLevel, z1),
                    new(x0 * 0.06f, z0 * 0.06f),
                    new(x1 * 0.06f, z0 * 0.06f),
                    new(x1 * 0.06f, z1 * 0.06f),
                    new(x0 * 0.06f, z1 * 0.06f),
                    waterCol,
                    Vector3.UnitY);
            }
        }

        _waterMesh = b.Build(_device);
    }

    private void BuildInstancedFoliage(int pineTarget, int boulderTarget, int grassTarget)
    {
        var rng = new Random(1337);

        var pines = new List<InstanceData>(pineTarget);
        for (int attempt = 0; attempt < pineTarget * 4 && pines.Count < pineTarget; attempt++)
        {
            float x = (float)(rng.NextDouble() * (WorldSize - 24f) - (WorldSize * 0.5f - 12f));
            float z = (float)(rng.NextDouble() * (WorldSize - 24f) - (WorldSize * 0.5f - 12f));
            float h = SampleTerrainHeight(x, z);
            if (h < WaterLevel + 0.9f || h > 18.5f || IsOnScenicTrail(x, z)) continue;

            float scale = 0.72f + (float)rng.NextDouble() * 0.95f;
            float rotY = (float)(rng.NextDouble() * Math.PI * 2.0);
            Matrix4x4 m = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(rotY) * Matrix4x4.CreateTranslation(x, h - 0.18f, z);
            float tintVar = 0.78f + (float)rng.NextDouble() * 0.42f;
            pines.Add(InstanceData.FromMatrix(m, new Vector3(tintVar * 0.95f, tintVar, tintVar * 0.92f), windSway: 0.18f));
        }
        _pineCount = pines.Count;
        _pineInstancesVb = _device.CreateBuffer(pines.ToArray(), BindFlags.VertexBuffer);

        var boulders = new List<InstanceData>(boulderTarget);
        for (int attempt = 0; attempt < boulderTarget * 4 && boulders.Count < boulderTarget; attempt++)
        {
            float x = (float)(rng.NextDouble() * (WorldSize - 28f) - (WorldSize * 0.5f - 14f));
            float z = (float)(rng.NextDouble() * (WorldSize - 28f) - (WorldSize * 0.5f - 14f));
            float h = SampleTerrainHeight(x, z);
            if (h < WaterLevel + 0.15f || h > 24f || IsOnScenicTrail(x, z)) continue;

            float sx = 0.55f + (float)rng.NextDouble() * 1.55f;
            float sy = sx * (0.55f + (float)rng.NextDouble() * 0.45f);
            float sz = sx * (0.75f + (float)rng.NextDouble() * 0.5f);
            float rotY = (float)(rng.NextDouble() * Math.PI * 2.0);
            Matrix4x4 m = Matrix4x4.CreateScale(sx, sy, sz) * Matrix4x4.CreateRotationY(rotY) * Matrix4x4.CreateTranslation(x, h + sy * 0.1f, z);
            float g = 0.72f + (float)rng.NextDouble() * 0.36f;
            boulders.Add(InstanceData.FromMatrix(m, new Vector3(g, g * 1.02f, g * 1.05f), windSway: 0f));
        }
        _boulderCount = boulders.Count;
        _boulderInstancesVb = _device.CreateBuffer(boulders.ToArray(), BindFlags.VertexBuffer);

        var grass = new List<InstanceData>(grassTarget);
        for (int attempt = 0; attempt < grassTarget * 3 && grass.Count < grassTarget; attempt++)
        {
            float x = (float)(rng.NextDouble() * 145.0 - 72.5);
            float z = (float)(rng.NextDouble() * 145.0 - 72.5);
            float h = SampleTerrainHeight(x, z);
            if (h < WaterLevel + 0.65f || h > 13.5f || IsOnScenicTrail(x, z)) continue;

            float scale = 0.70f + (float)rng.NextDouble() * 0.90f;
            float rotY = (float)(rng.NextDouble() * Math.PI * 2.0);
            Matrix4x4 m = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(rotY) * Matrix4x4.CreateTranslation(x, h - 0.04f, z);
            float tv = 0.75f + (float)rng.NextDouble() * 0.45f;
            grass.Add(InstanceData.FromMatrix(m, new Vector3(tv * 0.92f, tv * 1.08f, tv * 0.80f), windSway: 1.0f));
        }
        _grassCount = grass.Count;
        _grassInstancesVb = _device.CreateBuffer(grass.ToArray(), BindFlags.VertexBuffer);
    }

    private static float SampleTerrainHeight(float x, float z)
    {
        float dist = MathF.Sqrt(x * x + z * z);
        float basin = -4.6f * MathF.Exp(-(dist * dist) / (28f * 28f));
        float ring = MathF.Pow(Math.Max(0f, (dist - 24f) / 72f), 1.85f) * 35f;

        float n1 = MathF.Sin(x * 0.052f) * MathF.Cos(z * 0.052f) * 6.0f;
        float n2 = MathF.Sin(x * 0.115f + 1.4f) * MathF.Sin(z * 0.105f - 0.8f) * 2.8f;
        float n3 = MathF.Cos((x + z) * 0.19f) * 1.2f;
        float ridge = MathF.Abs(MathF.Sin(x * 0.040f - z * 0.036f)) * Math.Max(0f, (dist - 30f) * 0.18f);
        return basin + ring + n1 + n2 + n3 + ridge + 1.5f;
    }

    private static bool IsOnScenicTrail(float x, float z)
    {
        float angle = MathF.Atan2(z, x);
        float trailR = 35f + MathF.Sin(angle * 2.0f) * 6.5f;
        float dist = MathF.Sqrt(x * x + z * z);
        return MathF.Abs(dist - trailR) < 3.6f;
    }

    private static Vector4 ColorTerrainVertex(float x, float z, float h, float normalY)
    {
        if (h < WaterLevel + 0.60f) return new Vector4(0.56f, 0.50f, 0.36f, 0f);
        if (IsOnScenicTrail(x, z) && h < 12.5f) return new Vector4(0.42f, 0.34f, 0.24f, 0f);
        if (h > 20.0f && normalY > 0.62f) return new Vector4(0.92f, 0.94f, 0.98f, 0f);
        if (normalY < 0.72f || h > 16.5f) return new Vector4(0.38f, 0.40f, 0.45f, 0f);

        float t = Math.Clamp((h - 0.5f) / 14f, 0f, 1f);
        return Vector4.Lerp(new Vector4(0.18f, 0.42f, 0.18f, 0f), new Vector4(0.28f, 0.44f, 0.21f, 0f), t);
    }

    private static float SmoothStep(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _grassInstancesVb?.Dispose();
        _boulderInstancesVb?.Dispose();
        _pineInstancesVb?.Dispose();
        _grassProto?.Dispose();
        _boulderProto?.Dispose();
        _pineProto?.Dispose();
        _waterMesh?.Dispose();
        _terrainMesh?.Dispose();
        _waterMat?.Dispose();
        _foliageMat?.Dispose();
        _terrainMat?.Dispose();
        _pipeline?.Dispose();
    }
}
