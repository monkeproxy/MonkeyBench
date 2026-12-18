using System.Numerics;
using System.Runtime.InteropServices;
using MonkeyBench.Core.Models;
using MonkeyBench.Engine.Rendering;
using Vortice.Direct3D11;

namespace MonkeyBench.Engine.Scenes;

/// <summary>
/// Mode 2 — Performance (Mid-range, Corporate, CAD &amp; Graphics workstations).
/// 100% procedural open-world alpine valley with mountain ridges, reflective animated lake,
/// pine forests, boulders, sunlight cycle, atmospheric fog, and alternating high/low camera choreography.
/// </summary>
public sealed class PerformanceScene : ISceneMode
{
    private const float WorldSize = 180f;
    private const float WaterLevel = 0.0f;

    private ID3D11Device _device = null!;
    private ScenePipeline? _pipeline;
    private StaticGpuMesh? _terrainMesh;
    private StaticGpuMesh? _waterMesh;
    private StaticGpuMesh? _propsMesh;
    private readonly List<ParticleVertex> _moteVertices = new(600);
    private readonly Vector3[] _moteSeeds = new Vector3[72];

    private RenderDensity _builtDensity = RenderDensity.Standard;
    private double _elapsed;
    private bool _isPanoramicPhase = true;
    private bool _disposed;

    public TestMode Mode => TestMode.Performance;

    public string? SubtleCornerTag => _isPanoramicPhase
        ? "Mundo Aberto • Câmera Panorâmica"
        : "Mundo Aberto • Baixa Altitude";

    public void Initialize(ID3D11Device device)
    {
        _device = device;
        _pipeline = new ScenePipeline();
        _pipeline.Initialize(device);

        var rng = new Random(2026);
        for (int i = 0; i < _moteSeeds.Length; i++)
        {
            _moteSeeds[i] = new Vector3(
                (float)(rng.NextDouble() * 90.0 - 45.0),
                (float)(1.8 + rng.NextDouble() * 14.0),
                (float)(rng.NextDouble() * 90.0 - 45.0));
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

    public void Render(ID3D11DeviceContext context, int viewportWidth, int viewportHeight)
    {
        if (_pipeline is null || _terrainMesh is null || _waterMesh is null || _propsMesh is null)
        {
            return;
        }

        float t = (float)_elapsed;
        float aspect = Math.Max(0.25f, viewportWidth / (float)Math.Max(1, viewportHeight));
        const float fov = 1.02f; // ~58.5 deg

        // Organic dual-camera choreography: smoothly cycles every 28s between panoramic high flight & low trail glide
        const float cycleLen = 28f;
        float phase = (t % cycleLen) / cycleLen; // 0..1
        // Smooth blend weight: 0 = Panoramic altitude, 1 = Low-altitude scenic glide
        float lowBlend = SmoothStep(0.38f, 0.52f, phase) * (1f - SmoothStep(0.86f, 0.98f, phase));
        _isPanoramicPhase = lowBlend < 0.5f;

        // Panoramic aerial orbit overlooking full valley & lake
        float panAngle = t * 0.14f;
        Vector3 panPos = new(MathF.Cos(panAngle) * 58f, 26f + MathF.Sin(t * 0.22f) * 4.5f, MathF.Sin(panAngle) * 58f);
        Vector3 panTarget = new(MathF.Sin(panAngle * 0.6f) * 10f, 3.2f, MathF.Cos(panAngle * 0.6f) * 10f);

        // Low-altitude scenic path weaving between shoreline, boulders, and pine trees
        float trailAngle = t * 0.19f + 1.1f;
        float trailR = 32f + MathF.Sin(trailAngle * 2.0f) * 6.5f;
        float lx = MathF.Cos(trailAngle) * trailR;
        float lz = MathF.Sin(trailAngle) * trailR;
        float ly = MathF.Max(WaterLevel + 2.4f, SampleTerrainHeight(lx, lz) + 2.7f);
        Vector3 lowPos = new(lx, ly, lz);

        float lookA = trailAngle + 0.28f;
        float lookR = 31f + MathF.Sin(lookA * 2.0f) * 6.0f;
        float tx = MathF.Cos(lookA) * lookR;
        float tz = MathF.Sin(lookA) * lookR;
        float ty = MathF.Max(WaterLevel + 1.4f, SampleTerrainHeight(tx, tz) + 2.1f);
        Vector3 lowTarget = new(tx, ty, tz);

        Vector3 camPos = Vector3.Lerp(panPos, lowPos, lowBlend);
        Vector3 camTarget = Vector3.Lerp(panTarget, lowTarget, lowBlend);

        Matrix4x4 view = Matrix4x4.CreateLookAt(camPos, camTarget, Vector3.UnitY);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.3f, 320f);
        Matrix4x4 viewProj = view * proj;

        Vector3 forward = Vector3.Normalize(camTarget - camPos);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        Vector3 up = Vector3.Cross(right, forward);

        // Gentle daylight / golden-hour cycle
        float sunCycle = MathF.Sin(t * 0.06f) * 0.5f + 0.5f; // 0 = golden hour, 1 = crisp alpine day
        Vector3 sunDir = Vector3.Normalize(new Vector3(0.62f, 0.24f + sunCycle * 0.42f, 0.55f));
        Vector3 skyZenith = Vector3.Lerp(new Vector3(0.11f, 0.18f, 0.35f), new Vector3(0.12f, 0.33f, 0.62f), sunCycle);
        Vector3 skyHorizon = Vector3.Lerp(new Vector3(0.76f, 0.54f, 0.40f), new Vector3(0.56f, 0.72f, 0.86f), sunCycle);
        Vector3 sunColor = Vector3.Lerp(new Vector3(1.0f, 0.78f, 0.52f), new Vector3(1.0f, 0.96f, 0.88f), sunCycle);

        _pipeline.DrawSky(context, new SkyConstants
        {
            CameraForwardAndFov = new Vector4(forward, MathF.Tan(fov * 0.5f)),
            CameraRightAndAspect = new Vector4(right, aspect),
            CameraUpAndTime = new Vector4(up, t),
            SunDirAndShowSun = new Vector4(sunDir, 1f),
            ZenithColor = new Vector4(skyZenith, 1f),
            HorizonColor = new Vector4(skyHorizon, 1f),
            GroundColor = new Vector4(0.16f, 0.22f, 0.28f, 1f),
            SunColor = new Vector4(sunColor, 1f)
        });

        _pipeline.BeginWorldPass(context);

        var cb = new WorldConstants
        {
            World = Matrix4x4.Identity,
            WorldViewProj = viewProj,
            CameraPosAndTime = new Vector4(camPos, t),
            SunDirAndFogDensity = new Vector4(sunDir, 0.0068f),
            SunColorAndSpec = new Vector4(sunColor, 0.16f),
            FogColorAndAmbient = new Vector4(skyHorizon, 0.86f),
            SkyZenithAndCount = new Vector4(skyZenith, 0f)
        };

        _pipeline.UpdateWorldConstants(context, cb);
        _pipeline.DrawStaticMesh(context, _terrainMesh);
        _pipeline.DrawStaticMesh(context, _waterMesh);
        _pipeline.DrawStaticMesh(context, _propsMesh);

        // Ambient drifting sunlit pollen / dust particles
        _moteVertices.Clear();
        Vector4 moteColor = new(sunColor.X, sunColor.Y, sunColor.Z, 0.55f);
        for (int i = 0; i < _moteSeeds.Length; i++)
        {
            Vector3 s = _moteSeeds[i];
            Vector3 pos = new(
                s.X + MathF.Sin(t * 0.5f + i) * 2.5f,
                s.Y + MathF.Cos(t * 0.7f + i * 0.6f) * 1.1f,
                s.Z + MathF.Cos(t * 0.45f + i * 1.3f) * 2.5f);
            ProceduralMeshBuilder.AppendBillboard(_moteVertices, pos, right, up, 0.22f, moteColor);
        }
        _pipeline.DrawAdditiveParticles(_device, context, viewProj, CollectionsMarshal.AsSpan(_moteVertices));
    }

    private void BuildWorldGeometry(RenderDensity density)
    {
        _builtDensity = density;
        _terrainMesh?.Dispose();
        _waterMesh?.Dispose();
        _propsMesh?.Dispose();

        int gridN = density switch
        {
            RenderDensity.Low => 72,
            RenderDensity.High => 128,
            _ => 96
        };

        int treeTarget = density switch
        {
            RenderDensity.Low => 180,
            RenderDensity.High => 460,
            _ => 300
        };

        int rockTarget = density switch
        {
            RenderDensity.Low => 55,
            RenderDensity.High => 140,
            _ => 90
        };

        BuildTerrain(gridN);
        BuildWaterPlane();
        BuildForestAndRocks(treeTarget, rockTarget);
    }

    private void BuildTerrain(int gridN)
    {
        float half = WorldSize * 0.5f;
        float step = WorldSize / gridN;
        int stride = gridN + 1;
        var heights = new float[stride * stride];

        for (int z = 0; z <= gridN; z++)
        {
            float wz = -half + z * step;
            for (int x = 0; x <= gridN; x++)
            {
                float wx = -half + x * step;
                heights[z * stride + x] = SampleTerrainHeight(wx, wz);
            }
        }

        var verts = new WorldVertex[stride * stride];
        for (int z = 0; z <= gridN; z++)
        {
            float wz = -half + z * step;
            for (int x = 0; x <= gridN; x++)
            {
                float wx = -half + x * step;
                float h = heights[z * stride + x];

                float hL = heights[z * stride + Math.Max(0, x - 1)];
                float hR = heights[z * stride + Math.Min(gridN, x + 1)];
                float hD = heights[Math.Max(0, z - 1) * stride + x];
                float hU = heights[Math.Min(gridN, z + 1) * stride + x];
                Vector3 normal = Vector3.Normalize(new Vector3(hL - hR, 2f * step, hD - hU));

                Vector4 col = ColorTerrainVertex(wx, wz, h, normal.Y);
                verts[z * stride + x] = new WorldVertex
                {
                    Position = new Vector3(wx, h, wz),
                    Normal = normal,
                    Color = col
                };
            }
        }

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
        _terrainMesh = new StaticGpuMesh(vb, ib, verts.Length, indices.Length, Vortice.Direct3D.PrimitiveTopology.TriangleList);
    }

    private void BuildWaterPlane()
    {
        var b = new ProceduralMeshBuilder();
        const int n = 28;
        const float size = 96f;
        float half = size * 0.5f;
        float step = size / n;
        // A = -1.0f tags reflective animated water in SceneWorldPS.hlsl
        Vector4 waterCol = new(0.11f, 0.29f, 0.42f, -1.0f);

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
                    waterCol,
                    Vector3.UnitY);
            }
        }

        _waterMesh = b.BuildTriangleMesh(_device);
    }

    private void BuildForestAndRocks(int treeTarget, int rockTarget)
    {
        var b = new ProceduralMeshBuilder();
        var rng = new Random(1337);

        int placedTrees = 0;
        for (int attempt = 0; attempt < treeTarget * 4 && placedTrees < treeTarget; attempt++)
        {
            float x = (float)(rng.NextDouble() * (WorldSize - 26f) - (WorldSize * 0.5f - 13f));
            float z = (float)(rng.NextDouble() * (WorldSize - 26f) - (WorldSize * 0.5f - 13f));
            float h = SampleTerrainHeight(x, z);

            // Keep trees above lake shore, below snowline, and off the winding scenic trail
            if (h < WaterLevel + 1.0f || h > 16.5f) continue;
            if (IsOnScenicTrail(x, z)) continue;

            float scale = 0.85f + (float)rng.NextDouble() * 0.85f;
            float colorVar = (float)(rng.NextDouble() * 2.0 - 1.0);
            b.AddPineTree(new Vector3(x, h - 0.15f, z), scale, colorVar);
            placedTrees++;
        }

        int placedRocks = 0;
        for (int attempt = 0; attempt < rockTarget * 4 && placedRocks < rockTarget; attempt++)
        {
            float x = (float)(rng.NextDouble() * (WorldSize - 30f) - (WorldSize * 0.5f - 15f));
            float z = (float)(rng.NextDouble() * (WorldSize - 30f) - (WorldSize * 0.5f - 15f));
            float h = SampleTerrainHeight(x, z);
            if (h < WaterLevel + 0.1f || h > 22f) continue;
            if (IsOnScenicTrail(x, z)) continue;

            float rad = 0.65f + (float)rng.NextDouble() * 1.45f;
            b.AddRock(new Vector3(x, h + rad * 0.12f, z), rad, (float)rng.NextDouble() * 10f);
            placedRocks++;
        }

        _propsMesh = b.BuildTriangleMesh(_device);
    }

    private static float SampleTerrainHeight(float x, float z)
    {
        float dist = MathF.Sqrt(x * x + z * z);

        // Central lake basin transitioning into surrounding mountain ring
        float basin = -4.2f * MathF.Exp(-(dist * dist) / (26f * 26f));
        float ring = MathF.Pow(Math.Max(0f, (dist - 22f) / 68f), 1.85f) * 32f;

        float n1 = MathF.Sin(x * 0.055f) * MathF.Cos(z * 0.055f) * 5.8f;
        float n2 = MathF.Sin(x * 0.115f + 1.4f) * MathF.Sin(z * 0.105f - 0.8f) * 2.7f;
        float n3 = MathF.Cos((x + z) * 0.19f) * 1.15f;
        float ridge = MathF.Abs(MathF.Sin(x * 0.042f - z * 0.036f)) * Math.Max(0f, (dist - 30f) * 0.16f);

        return basin + ring + n1 + n2 + n3 + ridge + 1.4f;
    }

    private static bool IsOnScenicTrail(float x, float z)
    {
        float angle = MathF.Atan2(z, x);
        float trailR = 32f + MathF.Sin(angle * 2.0f) * 6.5f;
        float dist = MathF.Sqrt(x * x + z * z);
        return MathF.Abs(dist - trailR) < 3.6f;
    }

    private static Vector4 ColorTerrainVertex(float x, float z, float h, float normalY)
    {
        if (h < WaterLevel + 0.55f)
        {
            return new Vector4(0.58f, 0.52f, 0.38f, 0f); // shoreline sand/pebbles
        }

        if (IsOnScenicTrail(x, z) && h < 12f)
        {
            return new Vector4(0.42f, 0.34f, 0.24f, 0f); // winding valley path
        }

        if (h > 19.5f && normalY > 0.62f)
        {
            return new Vector4(0.88f, 0.91f, 0.96f, 0f); // alpine snow caps
        }

        if (normalY < 0.72f || h > 16f)
        {
            return new Vector4(0.38f, 0.40f, 0.45f, 0f); // granite mountain rock
        }

        // Lush alpine grass with subtle elevation tint
        float t = Math.Clamp((h - 0.5f) / 14f, 0f, 1f);
        return Vector4.Lerp(
            new Vector4(0.18f, 0.42f, 0.20f, 0f),
            new Vector4(0.28f, 0.44f, 0.22f, 0f),
            t);
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _propsMesh?.Dispose();
        _waterMesh?.Dispose();
        _terrainMesh?.Dispose();
        _pipeline?.Dispose();
    }
}
