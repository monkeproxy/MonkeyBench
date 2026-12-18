using System.Numerics;
using MonkeyBench.Core.Models;
using MonkeyBench.Engine.Rendering;
using Vortice.Direct3D11;

namespace MonkeyBench.Engine.Scenes;

/// <summary>
/// Mode 1 — Stability (Entry-level laptops, Celeron, 2 GB RAM, Office &amp; WinPE WARP).
/// Ultra-lightweight retro low-poly geometric corridor with minimal VRAM/RAM allocation.
/// </summary>
public sealed class StabilityScene : ISceneMode
{
    private const float SegmentLength = 80f;

    private ScenePipeline? _pipeline;
    private StaticGpuMesh? _canyonMesh;
    private StaticGpuMesh? _gridMesh;
    private StaticGpuMesh? _beaconMesh;

    private double _elapsed;
    private bool _disposed;

    public TestMode Mode => TestMode.Stability;
    public string? SubtleCornerTag => null;

    public void Initialize(ID3D11Device device, ID3D11DeviceContext context, ulong adapterDedicatedVramBytes)
    {
        _pipeline = new ScenePipeline();
        _pipeline.Initialize(device);

        BuildCanyonAndArches(device);
        BuildPerspectiveGrid(device);
        BuildBeacon(device);
    }

    public void Update(double deltaSeconds, AppSettings settings, bool isRunning)
    {
        if (!isRunning) return;
        _elapsed += deltaSeconds;
    }

    public void Render(ID3D11DeviceContext context, OffscreenViewportTarget outputTarget)
    {
        if (_pipeline is null || _canyonMesh is null || _gridMesh is null || _beaconMesh is null)
        {
            return;
        }

        outputTarget.BindAndClear(context, new Vortice.Mathematics.Color4(0.03f, 0.045f, 0.075f, 1.0f));
        int viewportWidth = outputTarget.Width;
        int viewportHeight = outputTarget.Height;

        float t = (float)_elapsed;
        float aspect = Math.Max(0.25f, viewportWidth / (float)Math.Max(1, viewportHeight));
        float fov = 1.05f; // ~60 deg

        // Seamless forward glide along Z, wrapping every SegmentLength
        float zOffset = (t * 7.5f) % SegmentLength;
        Vector3 camPos = new(MathF.Sin(t * 0.42f) * 1.1f, 3.1f + MathF.Sin(t * 0.7f) * 0.18f, zOffset);
        Vector3 camTarget = new(MathF.Sin(t * 0.42f + 0.5f) * 0.7f, 2.3f, zOffset + 18f);

        Matrix4x4 view = Matrix4x4.CreateLookAt(camPos, camTarget, Vector3.UnitY);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.2f, 150f);
        Matrix4x4 viewProj = view * proj;

        Vector3 forward = Vector3.Normalize(camTarget - camPos);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        Vector3 up = Vector3.Cross(right, forward);

        Vector3 zenith = new(0.03f, 0.05f, 0.11f);
        Vector3 horizon = new(0.07f, 0.14f, 0.25f);

        _pipeline.DrawSky(context, new SkyConstants
        {
            CameraForwardAndFov = new Vector4(forward, MathF.Tan(fov * 0.5f)),
            CameraRightAndAspect = new Vector4(right, aspect),
            CameraUpAndTime = new Vector4(up, t),
            SunDirAndShowSun = new Vector4(0f, 0.16f, 1f, 0f),
            ZenithColor = new Vector4(zenith, 1f),
            HorizonColor = new Vector4(horizon, 1f),
            GroundColor = new Vector4(0.03f, 0.05f, 0.09f, 1f),
            SunColor = new Vector4(0.25f, 0.78f, 1f, 1f)
        });

        _pipeline.BeginWorldPass(context);

        var cb = new WorldConstants
        {
            CameraPosAndTime = new Vector4(camPos, t),
            SunDirAndFogDensity = new Vector4(Vector3.Normalize(new Vector3(0.35f, 0.75f, 0.4f)), 0.013f),
            SunColorAndSpec = new Vector4(0.55f, 0.80f, 1.0f, 0.18f),
            FogColorAndAmbient = new Vector4(horizon, 0.95f),
            SkyZenithAndCount = new Vector4(zenith, 0f)
        };

        // Draw 2 seamless corridor tiles ahead of the camera
        for (int tile = 0; tile < 2; tile++)
        {
            Matrix4x4 tileWorld = Matrix4x4.CreateTranslation(0f, 0f, tile * SegmentLength);
            cb.World = tileWorld;
            cb.WorldViewProj = tileWorld * viewProj;
            _pipeline.UpdateWorldConstants(context, cb);
            _pipeline.DrawStaticMesh(context, _canyonMesh);
            _pipeline.DrawStaticMesh(context, _gridMesh);
        }

        // Gently floating rotating geometric crystal ahead in the corridor
        Matrix4x4 beaconWorld =
            Matrix4x4.CreateScale(1.1f) *
            Matrix4x4.CreateRotationY(t * 0.9f) *
            Matrix4x4.CreateRotationZ(MathF.Sin(t * 0.6f) * 0.2f) *
            Matrix4x4.CreateTranslation(MathF.Sin(t * 0.5f) * 1.4f, 4.2f + MathF.Sin(t * 1.3f) * 0.35f, zOffset + 22f);
        cb.World = beaconWorld;
        cb.WorldViewProj = beaconWorld * viewProj;
        _pipeline.UpdateWorldConstants(context, cb);
        _pipeline.DrawStaticMesh(context, _beaconMesh);
    }

    private void BuildCanyonAndArches(ID3D11Device device)
    {
        var b = new ProceduralMeshBuilder();
        Vector4 floorCol = new(0.05f, 0.08f, 0.14f, 0f);
        Vector4 ridgeDark = new(0.09f, 0.15f, 0.26f, 0f);
        Vector4 ridgeMid = new(0.13f, 0.22f, 0.36f, 0f);
        Vector4 archCol = new(0.14f, 0.24f, 0.38f, 0f);
        Vector4 neonCyan = new(0.20f, 0.78f, 0.98f, 0.92f);

        // Flat dark corridor floor
        b.AddQuad(
            new Vector3(-14f, 0f, 0f),
            new Vector3(14f, 0f, 0f),
            new Vector3(14f, 0f, SegmentLength),
            new Vector3(-14f, 0f, SegmentLength),
            floorCol,
            Vector3.UnitY);

        // Low-poly flanking mountains (tileable along Z)
        const int steps = 16;
        float dz = SegmentLength / steps;
        for (int s = 0; s < steps; s++)
        {
            float z0 = s * dz;
            float z1 = (s + 1) * dz;
            float h0L = RidgeHeight(s, 0);
            float h1L = RidgeHeight((s + 1) % steps, 0);
            float h0R = RidgeHeight(s, 1);
            float h1R = RidgeHeight((s + 1) % steps, 1);

            // Left flank
            b.AddQuad(
                new Vector3(-10f, 0f, z0),
                new Vector3(-10f, 0f, z1),
                new Vector3(-22f, h1L, z1),
                new Vector3(-22f, h0L, z0),
                s % 2 == 0 ? ridgeDark : ridgeMid);

            // Right flank
            b.AddQuad(
                new Vector3(10f, 0f, z1),
                new Vector3(10f, 0f, z0),
                new Vector3(22f, h0R, z0),
                new Vector3(22f, h1R, z1),
                s % 2 == 0 ? ridgeMid : ridgeDark);
        }

        // Minimalist geometric corridor gates every 20 units
        for (int g = 0; g < 4; g++)
        {
            float gz = g * 20f + 10f;
            b.AddBox(new Vector3(-7.5f, 4.0f, gz), new Vector3(0.75f, 8.0f, 0.75f), archCol);
            b.AddBox(new Vector3(7.5f, 4.0f, gz), new Vector3(0.75f, 8.0f, 0.75f), archCol);
            b.AddBox(new Vector3(0f, 8.1f, gz), new Vector3(15.8f, 0.55f, 0.65f), archCol);

            // Subtle emissive cyan accent strip on gate underside
            b.AddBox(new Vector3(0f, 7.75f, gz), new Vector3(14.0f, 0.14f, 0.18f), neonCyan);
        }

        _canyonMesh = b.BuildTriangleMesh(device);
    }

    private void BuildPerspectiveGrid(ID3D11Device device)
    {
        var b = new ProceduralMeshBuilder();
        Vector4 lineCol = new(0.16f, 0.58f, 0.85f, 0.78f);
        Vector4 edgeCol = new(0.28f, 0.82f, 1.0f, 0.95f);

        for (int x = -10; x <= 10; x += 2)
        {
            Vector4 c = Math.Abs(x) == 10 ? edgeCol : lineCol;
            b.AddLine(new Vector3(x, 0.04f, 0f), new Vector3(x, 0.04f, SegmentLength), c);
        }

        for (int z = 0; z < (int)SegmentLength; z += 4)
        {
            b.AddLine(new Vector3(-10f, 0.04f, z), new Vector3(10f, 0.04f, z), lineCol);
        }

        _gridMesh = b.BuildLineMesh(device);
    }

    private void BuildBeacon(ID3D11Device device)
    {
        var b = new ProceduralMeshBuilder();
        Vector4 c1 = new(0.22f, 0.76f, 0.98f, 0.45f);
        Vector4 c2 = new(0.14f, 0.50f, 0.88f, 0.25f);
        Vector3 top = new(0, 1.25f, 0);
        Vector3 bot = new(0, -1.25f, 0);
        Vector3[] r = [new(1, 0, 0), new(0, 0, 1), new(-1, 0, 0), new(0, 0, -1)];
        for (int i = 0; i < 4; i++)
        {
            Vector3 a = r[i], c = r[(i + 1) % 4];
            Vector4 col = i % 2 == 0 ? c1 : c2;
            b.AddTriangle(top, a, c, col);
            b.AddTriangle(bot, c, a, col);
        }
        _beaconMesh = b.BuildTriangleMesh(device);
    }

    private static float RidgeHeight(int step, int side)
    {
        float a = step * 0.785f + side * 2.1f;
        return 6.5f + MathF.Sin(a) * 3.8f + MathF.Cos(a * 2.0f) * 2.1f;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _beaconMesh?.Dispose();
        _gridMesh?.Dispose();
        _canyonMesh?.Dispose();
        _pipeline?.Dispose();
    }
}
