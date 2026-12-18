using System.Numerics;
using MonkeyBench.Core.Models;
using MonkeyBench.Engine.Assets;
using MonkeyBench.Engine.Rendering;
using Vortice.Direct3D11;
using Vortice.Mathematics;

namespace MonkeyBench.Engine.Scenes;

/// <summary>
/// Mode 1 — Stability (Entry-level laptops, Celeron 1 GHz / 2 GB RAM, Office &amp; WinPE WARP).
/// Art-directed stylized Midnight Neon Expressway scene featuring:
/// - 3-tier LOD black compact electric hatchback (BYD Dolphin Mini-inspired) with contact shadow &amp; clearcoat scaling
/// - Unobstructed Full Moon with translucent drifting midnight clouds and starry black sky
/// - Realistic dark charcoal concrete barriers with thin embedded neon rails and dark midnight-teal signage
/// - Cohesive cinema-grade metropolitan skyline, oncoming distant left-lane traffic, and subtle nocturnal air particles
/// - Color-consistent 3-tier road wetness: concise asphalt (Low) -> damp partial wet (Standard) -> wet tarmac + rain puddles (High)
/// </summary>
public sealed class StabilityScene : ISceneMode
{
    private const float SegmentLength = 80f;
    private const float DriveSpeed = 24f;
    private const float OncomingSpeed = 26f;
    private const float WheelRadius = 0.31f;
    private const float Exposure = 1.15f;
    private const float Vignette = 0.10f;

    // Bitmask flags passed in ClipPlaneAndFlags.x to SceneNeonPbrPS
    private const int FlagRoadPartialWet = 1;
    private const int FlagRoadPuddlesWet = 2;
    private const int FlagDirectSrgb = 4;
    private const int FlagShadowMap = 8;
    private const int FlagCarHighClearcoat = 16;
    private const int FlagCarMidGloss = 32;

    private ID3D11Device _device = null!;
    private ID3D11DeviceContext _context = null!;

    private PbrScenePipeline? _pipeline;

    // Pre-modeled GLB assets loaded once from Assets/Scenes/Stability/
    private LoadedGltfModel? _carLowModel;
    private LoadedGltfModel? _carMidModel;
    private LoadedGltfModel? _carHighModel;
    private LoadedGltfModel? _highwayModel;
    private LoadedGltfModel? _skylineLeftModel;
    private LoadedGltfModel? _skylineRightModel;

    // Pre-baked PBR PNG textures (scaled cleanly per quality tier)
    private PbrMaterialTextures? _roadMat;
    private PbrMaterialTextures? _buildingMat;
    private PbrMaterialTextures? _barrierMat;
    private PbrMaterialTextures? _carPaintMat;
    private PbrMaterialTextures? _neutralMat;

    // Subtle atmospheric nocturnal mist/drizzle particles
    private readonly Vector3[] _drizzleSeeds = new Vector3[120];
    private readonly List<ParticleVertex> _particleScratch = new(120 * 6);

    // Distant oncoming traffic lanes on the opposite left carriageway (+X = screen-left)
    private readonly (float laneX, float phaseOffset, float speedMult)[] _oncomingCars =
    [
        (+4.25f, 0.18f, 1.00f),
        (+7.25f, 0.54f, 0.88f),
        (+10.15f, 0.82f, 1.12f)
    ];

    private RenderDensity _activeDensity = RenderDensity.Standard;
    private bool _assetsLoaded;
    private double _elapsed;
    private bool _disposed;

    public TestMode Mode => TestMode.Stability;
    public string? SubtleCornerTag => null;

    public void Initialize(ID3D11Device device, ID3D11DeviceContext context, ulong adapterDedicatedVramBytes)
    {
        _device = device;
        _context = context;

        _pipeline = new PbrScenePipeline();
        _pipeline.Initialize(device, shadowMapSize: 0, allocateShadow: false, allocateReflection: false);

        var rng = new Random(2026);
        for (int i = 0; i < _drizzleSeeds.Length; i++)
        {
            _drizzleSeeds[i] = new Vector3(
                (float)(rng.NextDouble() * 24.0 - 10.0), // across road corridor
                (float)(0.8 + rng.NextDouble() * 8.5),   // height
                (float)(rng.NextDouble() * 90.0));       // depth offset
        }

        LoadModelsOnce();
        ApplyQualityTier(RenderDensity.Standard);
    }

    public void Update(double deltaSeconds, AppSettings settings, bool isRunning)
    {
        if (settings.Density != _activeDensity)
        {
            ApplyQualityTier(settings.Density);
        }

        if (!isRunning) return;
        _elapsed += deltaSeconds;
    }

    public void Render(ID3D11DeviceContext context, OffscreenViewportTarget outputTarget)
    {
        LoadedGltfModel? activeCar = GetActiveCarModel();
        if (_pipeline is null || !_assetsLoaded || activeCar is null || _highwayModel is null)
        {
            outputTarget.BindAndClear(context, new Color4(0.01f, 0.012f, 0.022f, 1.0f));
            return;
        }

        float t = (float)_elapsed;
        int viewportW = Math.Max(64, outputTarget.Width);
        int viewportH = Math.Max(64, outputTarget.Height);
        float aspect = Math.Max(0.25f, viewportW / (float)viewportH);
        const float fov = 0.98f;

        bool usePlanarReflection = _activeDensity != RenderDensity.Low;
        bool useHdrBloomFxaa = _activeDensity != RenderDensity.Low;
        bool useShadows = _activeDensity == RenderDensity.High;

        int segmentCount = _activeDensity switch
        {
            RenderDensity.Low => 3,
            RenderDensity.High => 5,
            _ => 4
        };

        float zOffset = (t * DriveSpeed) % SegmentLength;

        float carX = -3.05f + MathF.Sin(t * 0.42f) * 0.12f;
        float carY = 0.010f * MathF.Sin(t * 3.8f) + 0.004f * MathF.Cos(t * 7.4f);
        float carZ = zOffset + 9.5f;
        float carRoll = MathF.Cos(t * 0.42f) * 0.012f;
        float carPitch = MathF.Sin(t * 1.9f) * 0.004f;
        float wheelSpinRad = (t * DriveSpeed) / WheelRadius;

        Matrix4x4 carBaseWorld =
            Matrix4x4.CreateRotationZ(carRoll) *
            Matrix4x4.CreateRotationX(carPitch) *
            Matrix4x4.CreateTranslation(carX, carY, carZ);

        // Centered scenic chase camera
        Vector3 camPos = new(carX - 0.15f, 2.35f + MathF.Sin(t * 0.65f) * 0.020f, carZ - 7.65f);
        Vector3 camTarget = new(carX + 1.00f, 2.02f, carZ + 52.0f);

        Matrix4x4 view = Matrix4x4.CreateLookAt(camPos, camTarget, Vector3.UnitY);
        float farClip = segmentCount * SegmentLength + 45f;
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.25f, farClip);
        Matrix4x4 viewProj = view * proj;

        Vector3 forward = Vector3.Normalize(camTarget - camPos);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        Vector3 up = Vector3.Cross(right, forward);

        // IDENTICAL color palette across all 3 quality tiers; Full Moon raised unobstructed above gantries!
        Vector3 skyZenith = new(0.0005f, 0.0008f, 0.0022f);
        Vector3 skyHorizon = new(0.0052f, 0.0102f, 0.0245f);
        Vector3 skyGround = new(0.0010f, 0.0015f, 0.0032f);
        Vector3 moonColor = new(0.86f, 0.92f, 1.00f);
        Vector3 moonDir = Vector3.Normalize(new Vector3(0.020f, 0.226f, 1.0f));
        Vector3 keyLightColor = new(0.20f, 0.29f, 0.48f);
        const float fogDensity = 0.0062f;
        const float emissiveGain = 1.72f;

        // Compute oncoming distant traffic positions on the left carriageway
        float trafficSpan = segmentCount * SegmentLength;
        Span<Vector3> oncomingPos = stackalloc Vector3[_oncomingCars.Length];
        for (int i = 0; i < _oncomingCars.Length; i++)
        {
            var oc = _oncomingCars[i];
            float relZ = trafficSpan - (((t * (DriveSpeed + OncomingSpeed * oc.speedMult)) + oc.phaseOffset * trafficSpan) % trafficSpan);
            oncomingPos[i] = new Vector3(oc.laneX, 0f, camPos.Z + relZ - 12f);
        }

        // Lightweight 1024x1024 soft shadow map (High quality only)
        Matrix4x4 lightViewProj = Matrix4x4.Identity;
        if (useShadows)
        {
            _pipeline.EnsureShadowMap(1024);
            Vector3 shadowLightDir = Vector3.Normalize(new Vector3(0.24f, 0.80f, -0.42f));
            Vector3 shadowFocus = new(carX + 1.5f, 0f, carZ + 18f);
            Vector3 lightPos = shadowFocus + shadowLightDir * 46f;
            Matrix4x4 lightView = Matrix4x4.CreateLookAt(lightPos, shadowFocus, Vector3.UnitY);
            Matrix4x4 lightProj = Matrix4x4.CreateOrthographic(48f, 48f, 2f, 105f);
            lightViewProj = lightView * lightProj;

            _pipeline.BeginShadowPass(context);
            DrawCarShadow(context, activeCar, lightViewProj, carBaseWorld, wheelSpinRad, t);
            DrawHighwayShadow(context, lightViewProj, segmentCount, t);
        }

        // ===== PASS 1: Lightweight Planar Wet-Road Reflection (Standard & High) =====
        if (usePlanarReflection)
        {
            int reflW = _activeDensity == RenderDensity.High
                ? Math.Min(800, Math.Max(384, (viewportW * 2) / 3))
                : Math.Min(512, Math.Max(256, viewportW / 2));
            int reflH = _activeDensity == RenderDensity.High
                ? Math.Min(450, Math.Max(216, (viewportH * 2) / 3))
                : Math.Min(288, Math.Max(144, viewportH / 2));
            _pipeline.EnsureReflectionTarget(reflW, reflH);

            Vector3 reflPos = new(camPos.X, -camPos.Y, camPos.Z);
            Vector3 reflTarget = new(camTarget.X, -camTarget.Y, camTarget.Z);
            Matrix4x4 reflView = Matrix4x4.CreateLookAt(reflPos, reflTarget, Vector3.UnitY);
            Matrix4x4 reflViewProj = reflView * proj;
            Vector3 reflFwd = Vector3.Normalize(reflTarget - reflPos);
            Vector3 reflRight = Vector3.Normalize(Vector3.Cross(reflFwd, Vector3.UnitY));
            Vector3 reflUp = Vector3.Cross(reflRight, reflFwd);

            _pipeline.BeginReflectionPass(context, new Color4(0.004f, 0.008f, 0.020f, 1f));
            _pipeline.DrawNeonSky(context, new SkyConstants
            {
                CameraForwardAndFov = new Vector4(reflFwd, MathF.Tan(fov * 0.5f)),
                CameraRightAndAspect = new Vector4(reflRight, aspect),
                CameraUpAndTime = new Vector4(reflUp, t),
                SunDirAndShowSun = new Vector4(moonDir, 1f),
                ZenithColor = new Vector4(skyZenith, 1f),
                HorizonColor = new Vector4(skyHorizon, 1f),
                GroundColor = new Vector4(skyGround, 1f),
                SunColor = new Vector4(moonColor, Exposure)
            });

            _pipeline.BeginNeonPbrPass(context, bindReflection: false);
            PbrFrameConstants reflCb = BuildBaseConstants(
                reflViewProj, lightViewProj, reflPos, t, moonDir, fogDensity,
                keyLightColor, skyHorizon, skyZenith,
                shaderFlags: 0, emissiveGain: emissiveGain, clipHeight: -0.02f,
                carX, carZ, zOffset, oncomingPos);

            DrawCorridor(context, ref reflCb, segmentCount, includeRoadDeck: false);
            DrawCar(context, activeCar, ref reflCb, carBaseWorld, wheelSpinRad, isHeroCar: true);
            DrawOncomingTraffic(context, ref reflCb, oncomingPos, -wheelSpinRad);
        }

        // ===== PASS 2: Main 3D Scene Pass =====
        if (useHdrBloomFxaa)
        {
            _pipeline.BeginHdrPass(context, viewportW, viewportH);
        }
        else
        {
            _pipeline.BeginDirectPass(context, outputTarget, new Color4(0.008f, 0.010f, 0.020f, 1f));
        }

        _pipeline.DrawNeonSky(context, new SkyConstants
        {
            CameraForwardAndFov = new Vector4(forward, MathF.Tan(fov * 0.5f)),
            CameraRightAndAspect = new Vector4(right, aspect),
            CameraUpAndTime = new Vector4(up, t),
            SunDirAndShowSun = new Vector4(moonDir, useHdrBloomFxaa ? 1f : 0f),
            ZenithColor = new Vector4(skyZenith, 1f),
            HorizonColor = new Vector4(skyHorizon, 1f),
            GroundColor = new Vector4(skyGround, 1f),
            SunColor = new Vector4(moonColor, Exposure)
        });

        int mainFlags = _activeDensity switch
        {
            RenderDensity.Low => FlagDirectSrgb,
            RenderDensity.High => FlagRoadPuddlesWet | FlagShadowMap | FlagCarHighClearcoat | FlagCarMidGloss,
            _ => FlagRoadPartialWet | FlagCarMidGloss
        };

        _pipeline.BeginNeonPbrPass(context, bindReflection: usePlanarReflection);
        PbrFrameConstants mainCb = BuildBaseConstants(
            viewProj, lightViewProj, camPos, t, moonDir, fogDensity,
            keyLightColor, skyHorizon, skyZenith,
            shaderFlags: mainFlags, emissiveGain: emissiveGain, clipHeight: -1000f,
            carX, carZ, zOffset, oncomingPos);

        DrawCorridor(context, ref mainCb, segmentCount, includeRoadDeck: true);
        DrawOncomingTraffic(context, ref mainCb, oncomingPos, -wheelSpinRad);
        DrawCar(context, activeCar, ref mainCb, carBaseWorld, wheelSpinRad, isHeroCar: true);

        // Subtle nocturnal drizzle / mist particles catching moonlight & streetlamps (Standard & High)
        if (_activeDensity != RenderDensity.Low)
        {
            DrawNocturnalAirParticles(context, viewProj, camPos, right, up, t);
        }

        // ===== PASS 3: Selective HDR Bloom + ACES Tone Map + FXAA (Standard & High) =====
        if (useHdrBloomFxaa)
        {
            int blurPasses = _activeDensity == RenderDensity.High ? 2 : 1;
            float bloomIntensity = _activeDensity == RenderDensity.High ? 0.30f : 0.24f;
            float fxaaStrength = _activeDensity == RenderDensity.High ? 1.0f : 0.78f;

            _pipeline.ExecuteHdrBloomAndFxaaToneMap(
                context,
                outputTarget,
                bloomThreshold: 1.55f,
                bloomIntensity: bloomIntensity,
                exposure: Exposure,
                vignette: Vignette,
                blurIterations: blurPasses,
                fxaaStrength: fxaaStrength);
        }
    }

    private PbrFrameConstants BuildBaseConstants(
        in Matrix4x4 viewProj,
        in Matrix4x4 lightViewProj,
        Vector3 camPos,
        float time,
        Vector3 moonDir,
        float fogDensity,
        Vector3 keyLightColor,
        Vector3 fogColor,
        Vector3 skyZenith,
        int shaderFlags,
        float emissiveGain,
        float clipHeight,
        float carX,
        float carZ,
        float zOffset,
        ReadOnlySpan<Vector3> oncomingPos)
    {
        int lightCount = _activeDensity switch
        {
            RenderDensity.Low => 2,
            RenderDensity.High => 6,
            _ => 4
        };

        var cb = new PbrFrameConstants
        {
            ViewProj = viewProj,
            World = Matrix4x4.Identity,
            LightViewProj = lightViewProj,
            CameraPosAndTime = new Vector4(camPos, time),
            SunDirAndFogDensity = new Vector4(moonDir, fogDensity),
            SunColorAndSpec = new Vector4(keyLightColor, 0.25f),
            FogColorAndAmbient = new Vector4(fogColor, 0.90f),
            SkyZenithAndCount = new Vector4(skyZenith, lightCount),
            ClipPlaneAndFlags = new Vector4(shaderFlags, emissiveGain, 0f, clipHeight)
        };

        // Light 0: Soft crimson taillight pool onto wet tarmac behind car (also passes carCenter.xz to road contact shadow!)
        cb.SetPointLight(0, new Vector3(carX, 0.34f, carZ - 2.75f), 7.8f, new Vector3(1.0f, 0.055f, 0.075f), 1.35f);
        // Light 1: Clean white-cyan headlight beam illuminating the expressway ahead of our car
        cb.SetPointLight(1, new Vector3(carX, 0.72f, carZ + 8.5f), 22.0f, new Vector3(0.72f, 0.88f, 1.0f), 1.45f);

        if (lightCount >= 4)
        {
            float firstLampZ = MathF.Ceiling((carZ - 6f) / 20f) * 20f - 10f;
            if (firstLampZ < zOffset) firstLampZ += 20f;
            cb.SetPointLight(2, new Vector3(-1.15f, 8.6f, firstLampZ), 24f, new Vector3(0.76f, 0.88f, 1.0f), 1.15f);
            cb.SetPointLight(3, new Vector3(-1.15f, 8.6f, firstLampZ + 20f), 24f, new Vector3(0.76f, 0.88f, 1.0f), 1.15f);
        }

        if (lightCount >= 6 && oncomingPos.Length >= 2)
        {
            // Nearest oncoming traffic cars casting soft white/amber headlight pools onto the wet left carriageway!
            cb.SetPointLight(4, new Vector3(oncomingPos[0].X, 0.75f, oncomingPos[0].Z - 5.5f), 18f, new Vector3(0.86f, 0.92f, 1.0f), 1.20f);
            cb.SetPointLight(5, new Vector3(oncomingPos[1].X, 0.75f, oncomingPos[1].Z - 5.5f), 18f, new Vector3(1.00f, 0.86f, 0.68f), 1.10f);
        }

        return cb;
    }

    private void DrawCorridor(ID3D11DeviceContext context, ref PbrFrameConstants cb, int segmentCount, bool includeRoadDeck)
    {
        if (_pipeline is null || _highwayModel is null) return;

        for (int tile = 0; tile < segmentCount; tile++)
        {
            Matrix4x4 tileWorld = Matrix4x4.CreateTranslation(0f, 0f, tile * SegmentLength);

            for (int n = 0; n < _highwayModel.Nodes.Count; n++)
            {
                LoadedModelNode node = _highwayModel.Nodes[n];
                bool isRoadNode = string.Equals(node.Name, "RoadDeck", StringComparison.OrdinalIgnoreCase);
                if (isRoadNode && !includeRoadDeck)
                {
                    continue;
                }

                cb.World = node.LocalTransform * tileWorld;
                for (int p = 0; p < node.Parts.Count; p++)
                {
                    LoadedMeshPart part = node.Parts[p];
                    cb.SunColorAndSpec = new Vector4(cb.SunColorAndSpec.X, cb.SunColorAndSpec.Y, cb.SunColorAndSpec.Z, part.Metallic);
                    cb.ClipPlaneAndFlags = new Vector4(cb.ClipPlaneAndFlags.X, cb.ClipPlaneAndFlags.Y, 0f, cb.ClipPlaneAndFlags.W);
                    _pipeline.UpdatePbrConstants(context, cb);

                    PbrMaterialTextures mat = part.IsReflectiveRoad
                        ? _roadMat!
                        : (part.MaterialName.Contains("BarrierConcrete", StringComparison.OrdinalIgnoreCase) ? _barrierMat! : _neutralMat!);
                    _pipeline.BindMaterial(context, mat);
                    _pipeline.DrawPbrStatic(context, part.Mesh);
                }
            }

            DrawSkylineModel(context, ref cb, _skylineLeftModel, tileWorld);
            DrawSkylineModel(context, ref cb, _skylineRightModel, tileWorld);
        }
    }

    private void DrawSkylineModel(ID3D11DeviceContext context, ref PbrFrameConstants cb, LoadedGltfModel? model, in Matrix4x4 tileWorld)
    {
        if (_pipeline is null || model is null) return;

        const float winGlow = 0.78f;

        for (int n = 0; n < model.Nodes.Count; n++)
        {
            LoadedModelNode node = model.Nodes[n];
            cb.World = node.LocalTransform * tileWorld;

            for (int p = 0; p < node.Parts.Count; p++)
            {
                LoadedMeshPart part = node.Parts[p];
                bool isFacade = part.MaterialName.Contains("Facade", StringComparison.OrdinalIgnoreCase);
                cb.SunColorAndSpec = new Vector4(cb.SunColorAndSpec.X, cb.SunColorAndSpec.Y, cb.SunColorAndSpec.Z, part.Metallic);
                cb.ClipPlaneAndFlags = new Vector4(cb.ClipPlaneAndFlags.X, cb.ClipPlaneAndFlags.Y, isFacade ? winGlow : 0f, cb.ClipPlaneAndFlags.W);
                _pipeline.UpdatePbrConstants(context, cb);
                _pipeline.BindMaterial(context, isFacade ? _buildingMat! : _neutralMat!);
                _pipeline.DrawPbrStatic(context, part.Mesh);
            }
        }
    }

    private void DrawOncomingTraffic(ID3D11DeviceContext context, ref PbrFrameConstants cb, ReadOnlySpan<Vector3> oncomingPos, float wheelSpinRad)
    {
        if (_pipeline is null || _carLowModel is null) return;

        Matrix4x4 flipY = Matrix4x4.CreateRotationY(MathF.PI);
        for (int i = 0; i < oncomingPos.Length; i++)
        {
            Matrix4x4 world = flipY * Matrix4x4.CreateTranslation(oncomingPos[i]);
            DrawCar(context, _carLowModel, ref cb, world, wheelSpinRad, isHeroCar: false);
        }
    }

    private void DrawCar(
        ID3D11DeviceContext context,
        LoadedGltfModel model,
        ref PbrFrameConstants cb,
        in Matrix4x4 carBaseWorld,
        float wheelSpinRad,
        bool isHeroCar)
    {
        if (_pipeline is null) return;

        bool usePaintDetailTex = isHeroCar && _activeDensity == RenderDensity.High && _carPaintMat is not null;

        for (int n = 0; n < model.Nodes.Count; n++)
        {
            LoadedModelNode node = model.Nodes[n];
            Matrix4x4 nodeWorld = node.Name.StartsWith("Wheel_", StringComparison.OrdinalIgnoreCase)
                ? Matrix4x4.CreateRotationX(wheelSpinRad) * node.LocalTransform * carBaseWorld
                : node.LocalTransform * carBaseWorld;

            cb.World = nodeWorld;

            for (int p = 0; p < node.Parts.Count; p++)
            {
                LoadedMeshPart part = node.Parts[p];
                cb.SunColorAndSpec = new Vector4(cb.SunColorAndSpec.X, cb.SunColorAndSpec.Y, cb.SunColorAndSpec.Z, part.Metallic);
                cb.ClipPlaneAndFlags = new Vector4(cb.ClipPlaneAndFlags.X, cb.ClipPlaneAndFlags.Y, 0f, cb.ClipPlaneAndFlags.W);
                _pipeline.UpdatePbrConstants(context, cb);

                bool isBody = part.MaterialName.Contains("CarBody", StringComparison.OrdinalIgnoreCase);
                PbrMaterialTextures mat = (usePaintDetailTex && isBody)
                    ? _carPaintMat!
                    : (part.EmbeddedTextures ?? _neutralMat!);

                _pipeline.BindMaterial(context, mat);
                _pipeline.DrawPbrStatic(context, part.Mesh);
            }
        }
    }

    private void DrawNocturnalAirParticles(
        ID3D11DeviceContext context,
        in Matrix4x4 viewProj,
        Vector3 camPos,
        Vector3 camRight,
        Vector3 camUp,
        float time)
    {
        if (_pipeline is null) return;

        int count = _activeDensity == RenderDensity.High ? _drizzleSeeds.Length : 55;
        _particleScratch.Clear();

        for (int i = 0; i < count; i++)
        {
            Vector3 seed = _drizzleSeeds[i];
            // Drift smoothly toward camera and gently downward like fine nocturnal mist/drizzle catching streetlamps
            float dz = 90f - ((seed.Z + time * (DriveSpeed * 0.85f)) % 90f);
            float py = ((seed.Y - time * 2.4f) % 9.0f + 9.0f) % 9.0f + 0.5f;
            float px = seed.X + MathF.Sin(time * 0.7f + i) * 0.25f;

            Vector3 pos = new(px, py, camPos.Z + 3.0f + dz);
            float fade = Math.Clamp(1f - dz / 90f, 0.1f, 0.85f);
            Vector4 col = (i % 3 == 0)
                ? new Vector4(0.10f, 0.36f, 0.52f, fade * 0.22f)
                : new Vector4(0.32f, 0.42f, 0.58f, fade * 0.18f);

            ProceduralMeshBuilder.AppendBillboard(_particleScratch, pos, camRight, camUp, halfSize: 0.045f, col);
        }

        if (_particleScratch.Count > 0)
        {
            _pipeline.DrawAdditiveParticles(context, viewProj, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_particleScratch));
        }
    }

    private void DrawCarShadow(ID3D11DeviceContext context, LoadedGltfModel model, in Matrix4x4 lightViewProj, in Matrix4x4 carBaseWorld, float wheelSpinRad, float time)
    {
        if (_pipeline is null) return;

        for (int n = 0; n < model.Nodes.Count; n++)
        {
            LoadedModelNode node = model.Nodes[n];
            Matrix4x4 nodeWorld = node.Name.StartsWith("Wheel_", StringComparison.OrdinalIgnoreCase)
                ? Matrix4x4.CreateRotationX(wheelSpinRad) * node.LocalTransform * carBaseWorld
                : node.LocalTransform * carBaseWorld;

            for (int p = 0; p < node.Parts.Count; p++)
            {
                _pipeline.DrawShadowStatic(context, node.Parts[p].Mesh, lightViewProj, nodeWorld, time);
            }
        }
    }

    private void DrawHighwayShadow(ID3D11DeviceContext context, in Matrix4x4 lightViewProj, int segmentCount, float time)
    {
        if (_pipeline is null || _highwayModel is null) return;

        int shadowTiles = Math.Min(segmentCount, 2);
        for (int tile = 0; tile < shadowTiles; tile++)
        {
            Matrix4x4 tileWorld = Matrix4x4.CreateTranslation(0f, 0f, tile * SegmentLength);
            for (int n = 0; n < _highwayModel.Nodes.Count; n++)
            {
                LoadedModelNode node = _highwayModel.Nodes[n];
                if (string.Equals(node.Name, "RoadDeck", StringComparison.OrdinalIgnoreCase)) continue;
                Matrix4x4 world = node.LocalTransform * tileWorld;
                for (int p = 0; p < node.Parts.Count; p++)
                {
                    _pipeline.DrawShadowStatic(context, node.Parts[p].Mesh, lightViewProj, world, time);
                }
            }
        }
    }

    private LoadedGltfModel? GetActiveCarModel() => _activeDensity switch
    {
        RenderDensity.Low => _carLowModel ?? _carMidModel ?? _carHighModel,
        RenderDensity.High => _carHighModel ?? _carMidModel ?? _carLowModel,
        _ => _carMidModel ?? _carHighModel ?? _carLowModel
    };

    private void LoadModelsOnce()
    {
        string? carLow = AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "hatch_car_low.glb");
        string? carMid = AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "hatch_car_mid.glb");
        string? carHigh = AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "hatch_car_high.glb");
        string? highwayPath = AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "highway_segment.glb");
        string? leftPath = AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "skyline_left.glb");
        string? rightPath = AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "skyline_right.glb");

        if (highwayPath is null || (carLow is null && carMid is null && carHigh is null))
        {
            _assetsLoaded = false;
            return;
        }

        if (carLow is not null) _carLowModel = GltfModelLoader.LoadFromFile(_device, _context, carLow);
        if (carMid is not null) _carMidModel = GltfModelLoader.LoadFromFile(_device, _context, carMid);
        if (carHigh is not null) _carHighModel = GltfModelLoader.LoadFromFile(_device, _context, carHigh);
        _highwayModel = GltfModelLoader.LoadFromFile(_device, _context, highwayPath);
        if (leftPath is not null) _skylineLeftModel = GltfModelLoader.LoadFromFile(_device, _context, leftPath);
        if (rightPath is not null) _skylineRightModel = GltfModelLoader.LoadFromFile(_device, _context, rightPath);
        _assetsLoaded = true;
    }

    private void ApplyQualityTier(RenderDensity density)
    {
        _activeDensity = density;

        int maxTexDim = density switch
        {
            RenderDensity.Low => 512,
            RenderDensity.High => 1024,
            _ => 1024
        };

        if (density == RenderDensity.Low)
        {
            _pipeline?.ReleaseOptionalPostTargets();
        }

        DisposeTextures();

        _roadMat = TextureAssetLoader.LoadPbrMaterial(
            _device, _context,
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "road_albedo.png"),
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "road_normal.png"),
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "road_roughness.png"),
            maxTexDim);

        _buildingMat = TextureAssetLoader.LoadPbrMaterial(
            _device, _context,
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "building_albedo.png"),
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "building_normal.png"),
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "building_roughness.png"),
            maxTexDim);

        _barrierMat = TextureAssetLoader.LoadPbrMaterial(
            _device, _context,
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "barrier_albedo.png"),
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "barrier_normal.png"),
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "barrier_roughness.png"),
            Math.Min(maxTexDim, 512));

        _carPaintMat = TextureAssetLoader.LoadPbrMaterial(
            _device, _context,
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "car_paint_albedo.png"),
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "car_paint_normal.png"),
            AssetPathResolver.ResolveFile("Assets", "Scenes", "Stability", "textures", "car_paint_roughness.png"),
            Math.Min(maxTexDim, 512));

        _neutralMat = TextureAssetLoader.CreateSolidMaterial(_device, _context, 255, 255, 255, roughnessByte: 76);
    }

    private void DisposeTextures()
    {
        _neutralMat?.Dispose(); _neutralMat = null;
        _carPaintMat?.Dispose(); _carPaintMat = null;
        _barrierMat?.Dispose(); _barrierMat = null;
        _buildingMat?.Dispose(); _buildingMat = null;
        _roadMat?.Dispose(); _roadMat = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        DisposeTextures();
        _skylineRightModel?.Dispose();
        _skylineLeftModel?.Dispose();
        _highwayModel?.Dispose();
        _carHighModel?.Dispose();
        _carMidModel?.Dispose();
        _carLowModel?.Dispose();
        _pipeline?.Dispose();
    }
}
