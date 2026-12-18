using System.Numerics;
using System.Runtime.InteropServices;
using MonkeyBench.Core.Models;
using MonkeyBench.Engine.Rendering;
using Vortice.Direct3D11;

namespace MonkeyBench.Engine.Scenes;

/// <summary>
/// Mode 3 — Gaming (Gaming laptops / Dedicated GPUs RTX / RX).
/// RTX-class realistic game workload featuring:
/// - Mipmapped 2048x2048 PBR procedural textures (TacticalMetal &amp; RunicStone Albedo + Normal + Roughness)
/// - Real-time 2048/4096 Shadow Mapping with PCF 3x3 soft shadows (including moving instanced warriors!)
/// - Full HDR R16G16B16A16_Float Multi-Pass Separable Gaussian Bloom (3-4 iterations) + ACES Filmic Tone Mapping
/// - Automatic alternating subcycles (or locked in Settings):
///   1) High-Speed FPS: multi-level tactical complex, instanced armored architecture, 180° flicks, ADS FOV shifts, sparks/tracers.
///   2) MOBA/RPG/Soulslike Horde: 350-1000 multi-part instanced armored 3D warriors simulated on CPU (Parallel.For),
///      180 glowing projectiles, 8 dynamic colored point lights, AoE shockwaves, and 1,500-3,200 volumetric bloom particles.
/// </summary>
public sealed unsafe class GamingScene : ISceneMode
{
    private struct HordeEntity
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Yaw;
        public float Phase;
        public float Speed;
        public float Scale;
        public int Faction;
    }

    private struct Projectile
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Life;
        public Vector4 Color;
    }

    private struct BurstParticle
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Life;
        public float MaxLife;
        public float Size;
        public Vector4 Color;
    }

    private ID3D11Device _device = null!;
    private ulong _adapterVram;
    private PbrScenePipeline? _pipeline;
    private PbrMaterialTextures? _metalMat;
    private PbrMaterialTextures? _stoneMat;
    private PbrMaterialTextures? _detailMat;

    private StaticPbrMesh? _fpsArenaMesh;
    private StaticPbrMesh? _hordeArenaMesh;
    private StaticPbrMesh? _warriorProto;
    private StaticPbrMesh? _propCrateProto;
    private StaticPbrMesh? _shockwaveMesh;

    private ID3D11Buffer? _fpsPropsInstancesVb;
    private int _fpsPropCount;
    private ID3D11Buffer? _warriorInstancesVb;
    private int _warriorVbCap;
    private InstanceData[] _warriorInstancesScratch = Array.Empty<InstanceData>();

    private HordeEntity[] _entities = Array.Empty<HordeEntity>();
    private Projectile[] _projectiles = Array.Empty<Projectile>();
    private BurstParticle[] _particles = Array.Empty<BurstParticle>();
    private readonly List<ParticleVertex> _billboardScratch = new(16384);

    private RenderDensity _builtDensity = RenderDensity.Standard;
    private GamingSubcycleMode _activeSubcycle = GamingSubcycleMode.Horde;
    private double _elapsed;
    private double _burstCooldown;
    private float _shockwaveRadius;
    private float _shockwaveAlpha;
    private readonly Random _rng = new(9001);
    private bool _disposed;

    public TestMode Mode => TestMode.Gaming;

    public string? SubtleCornerTag => _activeSubcycle == GamingSubcycleMode.Fps
        ? "Gaming • FPS (Alta Velocidade / Flicks)"
        : $"Gaming • Horda ({_entities.Length} Entidades + HDR Bloom)";

    public void Initialize(ID3D11Device device, ID3D11DeviceContext context, ulong adapterDedicatedVramBytes)
    {
        _device = device;
        _adapterVram = adapterDedicatedVramBytes;

        _pipeline = new PbrScenePipeline();
        int initShadow = adapterDedicatedVramBytes >= 1536UL * 1024 * 1024 ? 4096 : 2048;
        _pipeline.Initialize(device, shadowMapSize: initShadow);

        // Allocate high-resolution mipmapped PBR texture packs (2048x2048 on dedicated GPUs -> real VRAM bandwidth!)
        int texSize = adapterDedicatedVramBytes >= 1536UL * 1024 * 1024 ? 2048 : 1024;
        _metalMat = ProceduralTextureGenerator.CreateMaterial(device, context, texSize, ProceduralMaterialStyle.TacticalMetal, 401);
        _stoneMat = ProceduralTextureGenerator.CreateMaterial(device, context, texSize, ProceduralMaterialStyle.RunicStone, 502);
        _detailMat = ProceduralTextureGenerator.CreateMaterial(device, context, texSize, ProceduralMaterialStyle.TacticalMetal, 603);

        _warriorProto = PbrMeshBuilder.BuildArmoredWarriorPrototype(device);
        _propCrateProto = BuildTacticalPropPrototype(device);
        _shockwaveMesh = BuildShockwaveUnitRing(device);

        BuildFpsTacticalArena(device);
        BuildHordeBattleArena(device);
        ConfigureSimulationDensity(RenderDensity.Standard);
    }

    public void Update(double deltaSeconds, AppSettings settings, bool isRunning)
    {
        if (settings.Density != _builtDensity)
        {
            ConfigureSimulationDensity(settings.Density);
        }

        if (settings.GamingSubcycle == GamingSubcycleMode.Auto)
        {
            _activeSubcycle = ((int)(_elapsed / 14.0) % 2 == 0)
                ? GamingSubcycleMode.Horde
                : GamingSubcycleMode.Fps;
        }
        else
        {
            _activeSubcycle = settings.GamingSubcycle;
        }

        if (!isRunning) return;

        float dt = (float)Math.Clamp(deltaSeconds, 0.0005, 0.05);
        _elapsed += dt;

        if (_activeSubcycle == GamingSubcycleMode.Horde)
        {
            UpdateHordeSimulation(dt);
        }
        else
        {
            UpdateFpsEffects(dt);
        }
    }

    public void Render(ID3D11DeviceContext context, OffscreenViewportTarget outputTarget)
    {
        if (_pipeline is null || _fpsArenaMesh is null || _hordeArenaMesh is null || _warriorProto is null)
        {
            return;
        }

        if (_activeSubcycle == GamingSubcycleMode.Fps)
        {
            RenderFpsSubcycle(context, outputTarget);
        }
        else
        {
            RenderHordeSubcycle(context, outputTarget);
        }
    }

    private void RenderFpsSubcycle(ID3D11DeviceContext context, OffscreenViewportTarget outputTarget)
    {
        float t = (float)_elapsed;
        float aspect = Math.Max(0.25f, outputTarget.Width / (float)Math.Max(1, outputTarget.Height));

        float pathT = t * 0.72f;
        float px = MathF.Sin(pathT) * 24f;
        float pz = MathF.Sin(pathT * 2f) * 18f;
        float sprintBob = MathF.Abs(MathF.Sin(t * 11.5f)) * 0.14f;
        Vector3 camPos = new(px, 2.05f + sprintBob, pz);

        float aheadT = pathT + 0.09f;
        Vector3 moveDir = Vector3.Normalize(new Vector3(MathF.Sin(aheadT) * 24f - px, 0f, MathF.Sin(aheadT * 2f) * 18f - pz));
        float baseYaw = MathF.Atan2(moveDir.X, moveDir.Z);

        float flickCycle = t % 3.6f;
        float flickAngle = (flickCycle > 2.4f && flickCycle < 3.15f)
            ? MathF.Sin(((flickCycle - 2.4f) / 0.75f) * MathF.PI) * MathF.PI
            : 0f;
        float yaw = baseYaw + flickAngle;
        float pitch = MathF.Sin(t * 2.8f) * 0.07f;

        Vector3 forward = Vector3.Normalize(new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch)));
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        Vector3 up = Vector3.Cross(right, forward);

        float adsWave = MathF.Sin(t * 2.1f);
        float adsFactor = adsWave > 0.45f ? Math.Clamp((adsWave - 0.45f) * 3.2f, 0f, 1f) : 0f;
        float fov = (88f - adsFactor * 42f) * (MathF.PI / 180f);

        Matrix4x4 view = Matrix4x4.CreateLookAt(camPos, camPos + forward * 10f, Vector3.UnitY);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.15f, 180f);
        Matrix4x4 viewProj = view * proj;

        Vector3 sunDir = Vector3.Normalize(new Vector3(0.45f, 0.82f, -0.35f));
        Matrix4x4 lightViewProj = Matrix4x4.CreateLookAt(sunDir * 60f, Vector3.Zero, Vector3.UnitY)
                                * Matrix4x4.CreateOrthographic(95f, 95f, 5f, 140f);

        // PASS 1: Shadow Map
        _pipeline!.BeginShadowPass(context);
        _pipeline.DrawShadowStatic(context, _fpsArenaMesh!, lightViewProj, Matrix4x4.Identity, t);
        if (_fpsPropsInstancesVb is not null && _propCrateProto is not null)
            _pipeline.DrawShadowInstanced(context, _propCrateProto, _fpsPropsInstancesVb, _fpsPropCount, lightViewProj, t);

        // PASS 2: Main HDR Scene Pass
        Vector3 zenith = new(0.02f, 0.03f, 0.08f);
        Vector3 horizon = new(0.07f, 0.11f, 0.20f);
        _pipeline.BeginHdrPass(context, outputTarget.Width, outputTarget.Height);
        _pipeline.DrawSky(context, new SkyConstants
        {
            CameraForwardAndFov = new Vector4(forward, MathF.Tan(fov * 0.5f)),
            CameraRightAndAspect = new Vector4(right, aspect),
            CameraUpAndTime = new Vector4(up, t),
            SunDirAndShowSun = new Vector4(sunDir, 0f),
            ZenithColor = new Vector4(zenith, 1f),
            HorizonColor = new Vector4(horizon, 1f),
            GroundColor = new Vector4(0.02f, 0.03f, 0.06f, 1f),
            SunColor = new Vector4(0.3f, 0.7f, 1.0f, 1f)
        });

        _pipeline.BeginPbrPass(context, bindReflection: false);
        var cb = new PbrFrameConstants
        {
            ViewProj = viewProj,
            World = Matrix4x4.Identity,
            LightViewProj = lightViewProj,
            CameraPosAndTime = new Vector4(camPos, t),
            SunDirAndFogDensity = new Vector4(sunDir, 0.010f),
            SunColorAndSpec = new Vector4(0.60f, 0.78f, 1.05f, 0.65f),
            FogColorAndAmbient = new Vector4(horizon, 0.65f),
            SkyZenithAndCount = new Vector4(zenith, 8f),
            ClipPlaneAndFlags = new Vector4(0f, 0f, 0f, -1000f)
        };

        cb.SetPointLight(0, camPos + forward * 5.0f, 24f, new Vector3(0.25f, 0.85f, 1.0f), 2.1f + adsFactor * 1.4f);
        cb.SetPointLight(1, new Vector3(0f, 5.5f, 0f), 34f, new Vector3(1.0f, 0.42f, 0.14f), 2.6f);
        cb.SetPointLight(2, new Vector3(-22f, 4.5f, 0f), 28f, new Vector3(0.18f, 0.88f, 1.0f), 2.2f);
        cb.SetPointLight(3, new Vector3(22f, 4.5f, 0f), 28f, new Vector3(0.80f, 0.28f, 1.0f), 2.2f);
        cb.SetPointLight(4, new Vector3(MathF.Cos(t * 3.4f) * 18f, 3.0f, MathF.Sin(t * 2.8f) * 14f), 24f, new Vector3(1.0f, 0.65f, 0.18f), 2.4f);
        cb.SetPointLight(5, new Vector3(MathF.Sin(t * 4.2f) * 18f, 3.2f, MathF.Cos(t * 3.1f) * 15f), 24f, new Vector3(0.18f, 0.98f, 0.68f), 2.2f);
        cb.SetPointLight(6, new Vector3(-12f, 6.0f, -16f), 26f, new Vector3(0.30f, 0.65f, 1.0f), 1.9f);
        cb.SetPointLight(7, new Vector3(12f, 6.0f, 16f), 26f, new Vector3(1.0f, 0.35f, 0.55f), 1.9f);

        _pipeline.UpdatePbrConstants(context, cb);
        _pipeline.BindMaterial(context, _metalMat!);
        _pipeline.DrawPbrStatic(context, _fpsArenaMesh!);

        if (_fpsPropsInstancesVb is not null && _propCrateProto is not null)
        {
            _pipeline.BindMaterial(context, _detailMat!);
            _pipeline.DrawPbrInstanced(context, _propCrateProto, _fpsPropsInstancesVb, _fpsPropCount);
        }

        // Additive sparks & glowing tactical tracer fire
        _billboardScratch.Clear();
        for (int i = 0; i < _particles.Length; i++)
        {
            ref BurstParticle p = ref _particles[i];
            if (p.Life <= 0f) continue;
            float alpha = Math.Clamp(p.Life / p.MaxLife, 0f, 1f);
            Vector4 col = new(p.Color.X * 1.4f, p.Color.Y * 1.4f, p.Color.Z * 1.4f, alpha * p.Color.W);
            ProceduralMeshBuilder.AppendBillboard(_billboardScratch, p.Position, right, up, p.Size, col);
        }
        _pipeline.DrawAdditiveParticles(context, viewProj, CollectionsMarshal.AsSpan(_billboardScratch));

        // PASS 3: Multi-Pass HDR Bloom + ACES Tone Map
        int blurIters = _builtDensity == RenderDensity.High ? 4 : 3;
        _pipeline.ExecuteHdrBloomAndToneMap(context, outputTarget, bloomThreshold: 0.80f, bloomIntensity: 0.72f, exposure: 1.08f, vignette: 0.18f, blurIterations: blurIters);
    }

    private void RenderHordeSubcycle(ID3D11DeviceContext context, OffscreenViewportTarget outputTarget)
    {
        float t = (float)_elapsed;
        float aspect = Math.Max(0.25f, outputTarget.Width / (float)Math.Max(1, outputTarget.Height));
        const float fov = 0.96f;

        float camAngle = t * 0.34f;
        float shake = _shockwaveAlpha * 0.38f;
        Vector3 camPos = new(
            MathF.Cos(camAngle) * 33f + MathF.Sin(t * 43f) * shake,
            19.5f + MathF.Sin(t * 0.55f) * 3.4f,
            MathF.Sin(camAngle) * 33f + MathF.Cos(t * 37f) * shake);
        Vector3 camTarget = new(0f, 1.6f, 0f);

        Matrix4x4 view = Matrix4x4.CreateLookAt(camPos, camTarget, Vector3.UnitY);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.25f, 190f);
        Matrix4x4 viewProj = view * proj;

        Vector3 forward = Vector3.Normalize(camTarget - camPos);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        Vector3 up = Vector3.Cross(right, forward);

        // Upload live animated warrior instance transforms (updated in parallel on CPU!)
        UploadWarriorInstances(context);

        Vector3 sunDir = Vector3.Normalize(new Vector3(0.38f, 0.86f, -0.34f));
        Matrix4x4 lightViewProj = Matrix4x4.CreateLookAt(sunDir * 60f, Vector3.Zero, Vector3.UnitY)
                                * Matrix4x4.CreateOrthographic(76f, 76f, 5f, 140f);

        // PASS 1: Real Dynamic Shadow Map including ALL 350-1000 animated armored warriors!
        _pipeline!.BeginShadowPass(context);
        _pipeline.DrawShadowStatic(context, _hordeArenaMesh!, lightViewProj, Matrix4x4.Identity, t);
        if (_warriorInstancesVb is not null)
            _pipeline.DrawShadowInstanced(context, _warriorProto!, _warriorInstancesVb, _entities.Length, lightViewProj, t);

        // PASS 2: Main HDR Scene Pass
        Vector3 zenith = new(0.04f, 0.02f, 0.09f);
        Vector3 horizon = new(0.13f, 0.07f, 0.21f);
        _pipeline.BeginHdrPass(context, outputTarget.Width, outputTarget.Height);
        _pipeline.DrawSky(context, new SkyConstants
        {
            CameraForwardAndFov = new Vector4(forward, MathF.Tan(fov * 0.5f)),
            CameraRightAndAspect = new Vector4(right, aspect),
            CameraUpAndTime = new Vector4(up, t),
            SunDirAndShowSun = new Vector4(sunDir, 0f),
            ZenithColor = new Vector4(zenith, 1f),
            HorizonColor = new Vector4(horizon, 1f),
            GroundColor = new Vector4(0.03f, 0.02f, 0.06f, 1f),
            SunColor = new Vector4(1.0f, 0.5f, 0.2f, 1f)
        });

        _pipeline.BeginPbrPass(context, bindReflection: false);
        var cb = new PbrFrameConstants
        {
            ViewProj = viewProj,
            World = Matrix4x4.Identity,
            LightViewProj = lightViewProj,
            CameraPosAndTime = new Vector4(camPos, t),
            SunDirAndFogDensity = new Vector4(sunDir, 0.0080f),
            SunColorAndSpec = new Vector4(0.68f, 0.62f, 1.02f, 0.55f),
            FogColorAndAmbient = new Vector4(horizon, 0.72f),
            SkyZenithAndCount = new Vector4(zenith, 8f),
            ClipPlaneAndFlags = new Vector4(0f, 0f, 0f, -1000f)
        };

        cb.SetPointLight(0, new Vector3(0f, 3.6f, 0f), 34f, new Vector3(0.24f, 0.85f, 1.0f), 2.4f + _shockwaveAlpha * 3.2f);
        for (int i = 1; i < 8; i++)
        {
            float la = t * (1.25f + i * 0.24f) + i * 0.9f;
            float lr = 8.5f + (i % 3) * 6.8f;
            Vector3 lCol = (i % 3) switch
            {
                0 => new Vector3(1.0f, 0.45f, 0.14f),
                1 => new Vector3(0.78f, 0.26f, 1.0f),
                _ => new Vector3(0.18f, 0.96f, 0.78f)
            };
            cb.SetPointLight(i, new Vector3(MathF.Cos(la) * lr, 3.2f + MathF.Sin(t * 4f + i) * 1.1f, MathF.Sin(la) * lr), 24f, lCol, 2.3f);
        }

        _pipeline.UpdatePbrConstants(context, cb);
        _pipeline.BindMaterial(context, _stoneMat!);
        _pipeline.DrawPbrStatic(context, _hordeArenaMesh!);

        // Instanced Multi-Part Armored Warriors (350-1000 animated PBR units!)
        if (_warriorInstancesVb is not null)
        {
            _pipeline.BindMaterial(context, _metalMat!);
            _pipeline.DrawPbrInstanced(context, _warriorProto!, _warriorInstancesVb, _entities.Length);
        }

        // Expanding emissive HDR AoE shockwave ring
        if (_shockwaveAlpha > 0.02f && _shockwaveMesh is not null)
        {
            cb.World = Matrix4x4.CreateScale(_shockwaveRadius, 1f, _shockwaveRadius) * Matrix4x4.CreateTranslation(0f, 0.16f, 0f);
            _pipeline.UpdatePbrConstants(context, cb);
            _pipeline.DrawPbrStatic(context, _shockwaveMesh);
        }

        // Dense Volumetric HDR Additive Particles & Projectiles (real GPU overdraw bursts!)
        _billboardScratch.Clear();
        for (int i = 0; i < _projectiles.Length; i++)
        {
            ref Projectile pr = ref _projectiles[i];
            if (pr.Life <= 0f) continue;
            ProceduralMeshBuilder.AppendBillboard(_billboardScratch, pr.Position, right, up, 0.95f, pr.Color * 1.5f);
        }

        for (int i = 0; i < _particles.Length; i++)
        {
            ref BurstParticle p = ref _particles[i];
            if (p.Life <= 0f) continue;
            float alpha = Math.Clamp(p.Life / p.MaxLife, 0f, 1f);
            Vector4 col = new(p.Color.X * 1.45f, p.Color.Y * 1.45f, p.Color.Z * 1.45f, alpha * p.Color.W);
            ProceduralMeshBuilder.AppendBillboard(_billboardScratch, p.Position, right, up, p.Size * (1.45f - alpha * 0.45f), col);
        }

        // Central radiant boss core
        ProceduralMeshBuilder.AppendBillboard(
            _billboardScratch,
            new Vector3(0f, 3.0f + MathF.Sin(t * 3.5f) * 0.4f, 0f),
            right, up,
            3.6f + _shockwaveAlpha * 2.8f,
            new Vector4(0.45f, 1.15f, 1.45f, 0.95f));

        _pipeline.DrawAdditiveParticles(context, viewProj, CollectionsMarshal.AsSpan(_billboardScratch));

        // PASS 3: Multi-Pass HDR Bloom (3-4 separable Gaussian blur passes) + ACES Tone Map
        int blurIters = _builtDensity == RenderDensity.High ? 4 : 3;
        _pipeline.ExecuteHdrBloomAndToneMap(context, outputTarget, bloomThreshold: 0.78f, bloomIntensity: 0.82f, exposure: 1.08f, vignette: 0.20f, blurIterations: blurIters);
    }

    private void ConfigureSimulationDensity(RenderDensity density)
    {
        _builtDensity = density;
        int shadowRes = (density == RenderDensity.High || _adapterVram >= 1536UL * 1024 * 1024) ? 4096 : 2048;
        if (density == RenderDensity.Low) shadowRes = 2048;
        _pipeline?.EnsureShadowMap(shadowRes);

        int entityCount = density switch
        {
            RenderDensity.Low => 320,
            RenderDensity.High => 960,
            _ => 600
        };
        int particleCount = density switch
        {
            RenderDensity.Low => 1100,
            RenderDensity.High => 3200,
            _ => 2000
        };

        _entities = new HordeEntity[entityCount];
        _warriorInstancesScratch = new InstanceData[entityCount];
        for (int i = 0; i < entityCount; i++)
        {
            float a = (float)(_rng.NextDouble() * Math.PI * 2.0);
            float r = 5.5f + (float)_rng.NextDouble() * 20.5f;
            _entities[i] = new HordeEntity
            {
                Position = new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r),
                Velocity = Vector3.Zero,
                Yaw = a,
                Phase = (float)(_rng.NextDouble() * Math.PI * 2.0),
                Speed = 3.8f + (float)_rng.NextDouble() * 4.8f,
                Scale = 0.65f + (float)_rng.NextDouble() * 0.42f,
                Faction = i % 3
            };
        }

        _projectiles = new Projectile[180];
        _particles = new BurstParticle[particleCount];
        BuildFpsInstancedProps(density);
    }

    private void UpdateHordeSimulation(float dt)
    {
        float t = (float)_elapsed;
        float pulseRadius = 5.5f + MathF.Sin(t * 1.4f) * 3.2f;

        Vector3[] factionTints =
        [
            new(1.15f, 0.52f, 0.24f),
            new(0.28f, 0.88f, 1.15f),
            new(0.88f, 0.42f, 1.15f)
        ];

        // Multi-threaded CPU AI + transform matrix generation for 320-960 armored warriors
        Parallel.For(0, _entities.Length, i =>
        {
            ref HordeEntity e = ref _entities[i];
            Vector3 toCenter = -e.Position;
            toCenter.Y = 0f;
            float dist = toCenter.Length();
            Vector3 dir = dist > 0.05f ? toCenter / dist : Vector3.UnitX;
            Vector3 tangent = new(-dir.Z, 0f, dir.X);

            float desiredDist = pulseRadius + (e.Faction * 4.5f) + MathF.Sin(t * 2.2f + e.Phase) * 3.8f;
            float radialForce = (dist - desiredDist) * 1.65f;
            float swirl = (e.Faction == 1 ? -1f : 1f) * e.Speed;

            Vector3 desiredVel = dir * radialForce + tangent * swirl;
            e.Velocity = Vector3.Lerp(e.Velocity, desiredVel, Math.Min(1f, dt * 4.5f));
            e.Position += e.Velocity * dt;
            e.Position.Y = MathF.Abs(MathF.Sin(t * 7.2f + e.Phase)) * 0.42f;

            float r = MathF.Sqrt(e.Position.X * e.Position.X + e.Position.Z * e.Position.Z);
            if (r > 25.0f)
            {
                e.Position.X *= 25.0f / r;
                e.Position.Z *= 25.0f / r;
            }

            if (e.Velocity.LengthSquared() > 0.04f)
            {
                e.Yaw = MathF.Atan2(e.Velocity.X, e.Velocity.Z);
            }

            Matrix4x4 m = Matrix4x4.CreateScale(e.Scale)
                        * Matrix4x4.CreateRotationY(e.Yaw)
                        * Matrix4x4.CreateTranslation(e.Position);
            _warriorInstancesScratch[i] = InstanceData.FromMatrix(m, factionTints[e.Faction], windSway: 0f);
        });

        for (int i = 0; i < _projectiles.Length; i++)
        {
            ref Projectile pr = ref _projectiles[i];
            if (pr.Life <= 0f) continue;
            pr.Position += pr.Velocity * dt;
            pr.Life -= dt;
        }

        for (int i = 0; i < _particles.Length; i++)
        {
            ref BurstParticle p = ref _particles[i];
            if (p.Life <= 0f) continue;
            p.Position += p.Velocity * dt;
            p.Velocity.Y -= 4.0f * dt;
            if (p.Position.Y < 0.25f)
            {
                p.Position.Y = 0.25f;
                p.Velocity.Y *= -0.45f;
            }
            p.Life -= dt;
        }

        if (_shockwaveAlpha > 0f)
        {
            _shockwaveRadius += dt * 24f;
            _shockwaveAlpha = Math.Max(0f, _shockwaveAlpha - dt * 0.85f);
        }

        _burstCooldown -= dt;
        if (_burstCooldown <= 0.0)
        {
            _burstCooldown = 1.35;
            SpawnHordeSkillBurst();
        }
    }

    private void SpawnHordeSkillBurst()
    {
        _shockwaveRadius = 1.4f;
        _shockwaveAlpha = 1.0f;

        Vector4[] palette =
        [
            new(1.0f, 0.48f, 0.14f, 0.92f),
            new(0.24f, 0.86f, 1.0f, 0.92f),
            new(0.84f, 0.30f, 1.0f, 0.92f)
        ];

        for (int i = 0; i < _projectiles.Length; i++)
        {
            float a = (i / (float)_projectiles.Length) * MathF.PI * 2f + (float)_elapsed;
            float spd = 11f + (i % 5) * 3.0f;
            _projectiles[i] = new Projectile
            {
                Position = new Vector3(MathF.Cos(a) * 1.6f, 1.9f, MathF.Sin(a) * 1.6f),
                Velocity = new Vector3(MathF.Cos(a) * spd, MathF.Sin(i) * 1.4f, MathF.Sin(a) * spd),
                Life = 1.35f,
                Color = palette[i % palette.Length]
            };
        }

        for (int i = 0; i < _particles.Length; i++)
        {
            Vector3 origin = (i % 3 == 0)
                ? new Vector3(0f, 2.5f, 0f)
                : _entities[i % _entities.Length].Position + new Vector3(0f, 1.3f, 0f);

            float a = (float)(_rng.NextDouble() * Math.PI * 2.0);
            float spd = 2.8f + (float)_rng.NextDouble() * 10.5f;
            float life = 0.60f + (float)_rng.NextDouble() * 1.20f;
            _particles[i] = new BurstParticle
            {
                Position = origin,
                Velocity = new Vector3(MathF.Cos(a) * spd, 2.8f + (float)_rng.NextDouble() * 7.2f, MathF.Sin(a) * spd),
                Life = life,
                MaxLife = life,
                Size = 0.60f + (float)_rng.NextDouble() * 1.55f,
                Color = palette[i % palette.Length]
            };
        }
    }

    private void UpdateFpsEffects(float dt)
    {
        for (int i = 0; i < _particles.Length; i++)
        {
            ref BurstParticle p = ref _particles[i];
            if (p.Life <= 0f)
            {
                float a = (float)(_rng.NextDouble() * Math.PI * 2.0);
                float r = 3f + (float)_rng.NextDouble() * 26f;
                float life = 0.45f + (float)_rng.NextDouble() * 1.05f;
                p = new BurstParticle
                {
                    Position = new Vector3(MathF.Cos(a) * r, 0.7f + (float)_rng.NextDouble() * 5.8f, MathF.Sin(a) * r),
                    Velocity = new Vector3((float)(_rng.NextDouble() - 0.5) * 16f, (float)(_rng.NextDouble() - 0.3) * 4.5f, (float)(_rng.NextDouble() - 0.5) * 16f),
                    Life = life,
                    MaxLife = life,
                    Size = 0.32f + (float)_rng.NextDouble() * 0.75f,
                    Color = (i % 2 == 0)
                        ? new Vector4(0.24f, 0.86f, 1.0f, 0.88f)
                        : new Vector4(1.0f, 0.50f, 0.14f, 0.88f)
                };
            }
            else
            {
                p.Position += p.Velocity * dt;
                p.Life -= dt;
            }
        }
    }

    private void UploadWarriorInstances(ID3D11DeviceContext ctx)
    {
        int count = _entities.Length;
        if (count <= 0) return;

        if (_warriorInstancesVb is null || _warriorVbCap < count)
        {
            _warriorInstancesVb?.Dispose();
            _warriorVbCap = Math.Max(count, 1024);
            _warriorInstancesVb = _device.CreateBuffer(
                (uint)(_warriorVbCap * sizeof(InstanceData)),
                BindFlags.VertexBuffer,
                ResourceUsage.Dynamic,
                CpuAccessFlags.Write);
        }

        MappedSubresource map = ctx.Map(_warriorInstancesVb, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            fixed (InstanceData* src = _warriorInstancesScratch)
            {
                long bytes = (long)count * sizeof(InstanceData);
                Buffer.MemoryCopy(src, (void*)map.DataPointer, bytes, bytes);
            }
        }
        finally { ctx.Unmap(_warriorInstancesVb, 0); }
    }

    private void BuildFpsInstancedProps(RenderDensity density)
    {
        _fpsPropsInstancesVb?.Dispose();
        int count = density switch
        {
            RenderDensity.Low => 140,
            RenderDensity.High => 420,
            _ => 260
        };

        var rng = new Random(777);
        var props = new List<InstanceData>(count);
        for (int i = 0; i < count; i++)
        {
            float x = (float)(rng.NextDouble() * 62.0 - 31.0);
            float z = (float)(rng.NextDouble() * 50.0 - 25.0);
            float distCenter = MathF.Sqrt(x * x + z * z);
            if (distCenter < 5.5f) continue;

            float sx = 0.6f + (float)rng.NextDouble() * 1.4f;
            float sy = 0.6f + (float)rng.NextDouble() * 2.2f;
            float sz = 0.6f + (float)rng.NextDouble() * 1.4f;
            float rotY = (float)(rng.NextDouble() * Math.PI * 2.0);
            Matrix4x4 m = Matrix4x4.CreateScale(sx, sy, sz) * Matrix4x4.CreateRotationY(rotY) * Matrix4x4.CreateTranslation(x, 0f, z);
            float shade = 0.72f + (float)rng.NextDouble() * 0.40f;
            props.Add(InstanceData.FromMatrix(m, new Vector3(shade * 0.9f, shade * 0.96f, shade * 1.05f), 0f));
        }
        _fpsPropCount = props.Count;
        _fpsPropsInstancesVb = _device.CreateBuffer(props.ToArray(), BindFlags.VertexBuffer);
    }

    private static StaticPbrMesh BuildTacticalPropPrototype(ID3D11Device device)
    {
        var b = new PbrMeshBuilder();
        Vector4 body = new(0.24f, 0.28f, 0.36f, 0f);
        Vector4 trim = new(0.20f, 0.80f, 1.0f, 0.85f);
        b.AddBox(new Vector3(0f, 0.55f, 0f), new Vector3(1.2f, 1.1f, 1.2f), body, 0.7f);
        b.AddBox(new Vector3(0f, 1.15f, 0f), new Vector3(0.95f, 0.12f, 0.95f), body * 1.15f, 0.7f);
        b.AddBox(new Vector3(0f, 0.92f, 0f), new Vector3(1.24f, 0.08f, 1.24f), trim, 0.5f);
        return b.Build(device);
    }

    private static StaticPbrMesh BuildShockwaveUnitRing(ID3D11Device device)
    {
        var b = new PbrMeshBuilder();
        b.AddHorizontalRing(Vector3.Zero, 0.88f, 1.0f, 48, new Vector4(1.0f, 0.52f, 0.16f, 0.95f), 4f);
        return b.Build(device);
    }

    private void BuildFpsTacticalArena(ID3D11Device device)
    {
        var b = new PbrMeshBuilder();
        Vector4 deck = new(0.14f, 0.17f, 0.24f, 0f);
        Vector4 wall = new(0.20f, 0.24f, 0.33f, 0f);
        Vector4 cyanNeon = new(0.18f, 0.84f, 1.0f, 0.95f);
        Vector4 orangeNeon = new(1.0f, 0.48f, 0.14f, 0.95f);

        b.AddBox(new Vector3(0f, -0.4f, 0f), new Vector3(76f, 0.8f, 64f), deck, 0.18f);
        b.AddBox(new Vector3(0f, 5.5f, -32f), new Vector3(76f, 11f, 1.5f), wall, 0.22f);
        b.AddBox(new Vector3(0f, 5.5f, 32f), new Vector3(76f, 11f, 1.5f), wall, 0.22f);
        b.AddBox(new Vector3(-38f, 5.5f, 0f), new Vector3(1.5f, 11f, 64f), wall, 0.22f);
        b.AddBox(new Vector3(38f, 5.5f, 0f), new Vector3(1.5f, 11f, 64f), wall, 0.22f);

        for (int ix = -2; ix <= 2; ix++)
        {
            for (int iz = -2; iz <= 2; iz++)
            {
                if (ix == 0 && iz == 0) continue;
                float x = ix * 12f;
                float z = iz * 10f;
                b.AddBox(new Vector3(x, 5.0f, z), new Vector3(2.4f, 10f, 2.4f), wall, 0.35f);
                b.AddBox(new Vector3(x, 4.8f, z), new Vector3(2.58f, 0.28f, 2.58f), (ix + iz) % 2 == 0 ? cyanNeon : orangeNeon, 0.5f);
            }
        }

        for (int g = -2; g <= 2; g++)
        {
            b.AddBox(new Vector3(0f, 9.2f, g * 10f), new Vector3(74f, 0.9f, 1.3f), wall, 0.25f);
            b.AddBox(new Vector3(g * 12f, 9.2f, 0f), new Vector3(1.3f, 0.9f, 62f), wall, 0.25f);
        }

        b.AddCylinder(new Vector3(0f, 0f, 0f), 2.5f, 1.9f, 7.2f, 12, wall, 2f);
        b.AddHorizontalRing(new Vector3(0f, 0.08f, 0f), 3.6f, 4.2f, 40, orangeNeon, 4f);
        b.AddHorizontalRing(new Vector3(0f, 0.08f, 0f), 14.5f, 15.0f, 48, cyanNeon, 6f);

        _fpsArenaMesh = b.Build(device);
    }

    private void BuildHordeBattleArena(ID3D11Device device)
    {
        var b = new PbrMeshBuilder();
        Vector4 stoneDark = new(0.14f, 0.15f, 0.22f, 0f);
        Vector4 stoneMid = new(0.20f, 0.22f, 0.31f, 0f);
        Vector4 runeCyan = new(0.20f, 0.82f, 1.0f, 0.92f);
        Vector4 runePurple = new(0.72f, 0.28f, 1.0f, 0.92f);
        Vector4 runeOrange = new(1.0f, 0.46f, 0.14f, 0.95f);

        b.AddCylinder(new Vector3(0f, -1.5f, 0f), 29.5f, 28.5f, 1.5f, 48, stoneDark, 6f);
        b.AddHorizontalRing(new Vector3(0f, 0.04f, 0f), 0f, 28.5f, 48, stoneDark, 8f);
        b.AddHorizontalRing(new Vector3(0f, 0.09f, 0f), 5.6f, 6.1f, 48, runeCyan, 6f);
        b.AddHorizontalRing(new Vector3(0f, 0.09f, 0f), 13.8f, 14.3f, 56, runePurple, 8f);
        b.AddHorizontalRing(new Vector3(0f, 0.09f, 0f), 24.0f, 24.8f, 56, runeOrange, 10f);

        for (int i = 0; i < 16; i++)
        {
            float a = (i / 16f) * MathF.PI * 2f;
            Vector3 p = new(MathF.Cos(a) * 27.2f, 0f, MathF.Sin(a) * 27.2f);
            b.AddCylinder(p, 1.35f, 0.78f, 10.5f, 8, stoneMid, 2f);
            b.AddCone(p + new Vector3(0f, 10.5f, 0f), 0.78f, 2.4f, 8, i % 2 == 0 ? runeCyan : runePurple, 1f);
        }

        b.AddCylinder(new Vector3(0f, 0f, 0f), 3.0f, 2.2f, 0.9f, 16, stoneMid, 2f);
        _hordeArenaMesh = b.Build(device);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _warriorInstancesVb?.Dispose();
        _fpsPropsInstancesVb?.Dispose();
        _shockwaveMesh?.Dispose();
        _propCrateProto?.Dispose();
        _warriorProto?.Dispose();
        _hordeArenaMesh?.Dispose();
        _fpsArenaMesh?.Dispose();
        _detailMat?.Dispose();
        _stoneMat?.Dispose();
        _metalMat?.Dispose();
        _pipeline?.Dispose();
    }
}
