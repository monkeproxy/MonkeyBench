using System.Numerics;
using System.Runtime.InteropServices;
using MonkeyBench.Core.Models;
using MonkeyBench.Engine.Rendering;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace MonkeyBench.Engine.Scenes;

/// <summary>
/// Mode 3 — Gaming (Gaming laptops / Dedicated GPUs RTX / RX).
/// Alternates automatically (or locks via Settings) between:
/// 1) High-Speed FPS Subcycle: sprint bobbing, rapid 180-degree flicks, ADS FOV shifts, tracer bursts &amp; corridor transitions.
/// 2) MOBA / RPG / Soulslike Horde Subcycle: multi-threaded CPU simulation of 160-320 animated 3D entities,
///    projectile waves, AoE shockwaves, 8 dynamic point lights, and volumetric additive bloom particle bursts.
/// </summary>
public sealed unsafe class GamingScene : ISceneMode
{
    private struct HordeEntity
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Phase;
        public float Speed;
        public float Size;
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
    private ScenePipeline? _pipeline;
    private StaticGpuMesh? _fpsArenaMesh;
    private StaticGpuMesh? _hordeArenaMesh;

    private ID3D11Buffer? _dynamicWorldVb;
    private int _dynamicWorldVbCapacity;
    private WorldVertex[] _dynamicWorldScratch = Array.Empty<WorldVertex>();

    private HordeEntity[] _entities = Array.Empty<HordeEntity>();
    private Projectile[] _projectiles = Array.Empty<Projectile>();
    private BurstParticle[] _particles = Array.Empty<BurstParticle>();
    private readonly List<ParticleVertex> _billboardScratch = new(4096);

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
        : $"Gaming • Horda ({_entities.Length} Entidades + Efeitos)";

    public void Initialize(ID3D11Device device)
    {
        _device = device;
        _pipeline = new ScenePipeline();
        _pipeline.Initialize(device);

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

    public void Render(ID3D11DeviceContext context, int viewportWidth, int viewportHeight)
    {
        if (_pipeline is null || _fpsArenaMesh is null || _hordeArenaMesh is null)
        {
            return;
        }

        if (_activeSubcycle == GamingSubcycleMode.Fps)
        {
            RenderFpsSubcycle(context, viewportWidth, viewportHeight);
        }
        else
        {
            RenderHordeSubcycle(context, viewportWidth, viewportHeight);
        }
    }

    private void RenderFpsSubcycle(ID3D11DeviceContext context, int w, int h)
    {
        float t = (float)_elapsed;
        float aspect = Math.Max(0.25f, w / (float)Math.Max(1, h));

        // High-speed figure-eight tactical run through corridors & open central hall
        float pathT = t * 0.72f;
        float px = MathF.Sin(pathT) * 24f;
        float pz = MathF.Sin(pathT * 2f) * 18f;
        float sprintBob = MathF.Abs(MathF.Sin(t * 11.5f)) * 0.14f;
        Vector3 camPos = new(px, 2.05f + sprintBob, pz);

        // Tangent direction + rapid 180-degree tactical flicks every ~3.5s
        float aheadT = pathT + 0.09f;
        Vector3 moveDir = Vector3.Normalize(new Vector3(
            MathF.Sin(aheadT) * 24f - px,
            0f,
            MathF.Sin(aheadT * 2f) * 18f - pz));

        float baseYaw = MathF.Atan2(moveDir.X, moveDir.Z);
        float flickCycle = t % 3.6f;
        float flickAngle = 0f;
        if (flickCycle > 2.4f && flickCycle < 3.15f)
        {
            float f = (flickCycle - 2.4f) / 0.75f;
            // Rapid snap to 180° and snap back
            flickAngle = MathF.Sin(f * MathF.PI) * MathF.PI;
        }
        float yaw = baseYaw + flickAngle;
        float pitch = MathF.Sin(t * 2.8f) * 0.07f;

        Vector3 forward = Vector3.Normalize(new Vector3(
            MathF.Sin(yaw) * MathF.Cos(pitch),
            MathF.Sin(pitch),
            MathF.Cos(yaw) * MathF.Cos(pitch)));
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        Vector3 up = Vector3.Cross(right, forward);

        // Rapid ADS (Aim Down Sights) FOV alternation: 88 deg <-> 46 deg
        float adsWave = MathF.Sin(t * 2.1f);
        float adsFactor = adsWave > 0.45f ? Math.Clamp((adsWave - 0.45f) * 3.2f, 0f, 1f) : 0f;
        float fov = (88f - adsFactor * 42f) * (MathF.PI / 180f);

        Matrix4x4 view = Matrix4x4.CreateLookAt(camPos, camPos + forward * 10f, Vector3.UnitY);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.15f, 160f);
        Matrix4x4 viewProj = view * proj;

        Vector3 zenith = new(0.03f, 0.04f, 0.09f);
        Vector3 horizon = new(0.08f, 0.12f, 0.22f);

        _pipeline!.DrawSky(context, new SkyConstants
        {
            CameraForwardAndFov = new Vector4(forward, MathF.Tan(fov * 0.5f)),
            CameraRightAndAspect = new Vector4(right, aspect),
            CameraUpAndTime = new Vector4(up, t),
            SunDirAndShowSun = new Vector4(0.3f, 0.6f, 0.5f, 0f),
            ZenithColor = new Vector4(zenith, 1f),
            HorizonColor = new Vector4(horizon, 1f),
            GroundColor = new Vector4(0.03f, 0.04f, 0.07f, 1f),
            SunColor = new Vector4(0.3f, 0.7f, 1.0f, 1f)
        });

        _pipeline.BeginWorldPass(context);

        var cb = new WorldConstants
        {
            World = Matrix4x4.Identity,
            WorldViewProj = viewProj,
            CameraPosAndTime = new Vector4(camPos, t),
            SunDirAndFogDensity = new Vector4(Vector3.Normalize(new Vector3(0.4f, 0.85f, -0.35f)), 0.011f),
            SunColorAndSpec = new Vector4(0.55f, 0.75f, 1.0f, 0.42f),
            FogColorAndAmbient = new Vector4(horizon, 0.72f),
            SkyZenithAndCount = new Vector4(zenith, 6f)
        };

        // 6 dynamic tactical lights + muzzle/tracer flash lights
        cb.SetPointLight(0, camPos + forward * 4.5f, 22f, new Vector3(0.25f, 0.80f, 1.0f), 1.4f + adsFactor * 0.9f);
        cb.SetPointLight(1, new Vector3(0f, 5.5f, 0f), 32f, new Vector3(1.0f, 0.42f, 0.18f), 1.7f);
        cb.SetPointLight(2, new Vector3(-20f, 4.5f, 0f), 26f, new Vector3(0.20f, 0.85f, 0.95f), 1.4f);
        cb.SetPointLight(3, new Vector3(20f, 4.5f, 0f), 26f, new Vector3(0.75f, 0.30f, 1.0f), 1.4f);
        cb.SetPointLight(4, new Vector3(MathF.Cos(t * 3.4f) * 16f, 3.0f, MathF.Sin(t * 2.8f) * 14f), 22f, new Vector3(1.0f, 0.65f, 0.2f), 1.6f);
        cb.SetPointLight(5, new Vector3(MathF.Sin(t * 4.2f) * 18f, 3.2f, MathF.Cos(t * 3.1f) * 15f), 22f, new Vector3(0.2f, 0.95f, 0.65f), 1.5f);

        _pipeline.UpdateWorldConstants(context, cb);
        _pipeline.DrawStaticMesh(context, _fpsArenaMesh!);

        // Render high-speed tracer projectiles + muzzle/impact sparks
        _billboardScratch.Clear();
        for (int i = 0; i < _particles.Length; i++)
        {
            ref BurstParticle p = ref _particles[i];
            if (p.Life <= 0f) continue;
            float alpha = Math.Clamp(p.Life / p.MaxLife, 0f, 1f);
            Vector4 col = new(p.Color.X, p.Color.Y, p.Color.Z, alpha * p.Color.W);
            ProceduralMeshBuilder.AppendBillboard(_billboardScratch, p.Position, right, up, p.Size, col);
        }

        _pipeline.DrawAdditiveParticles(_device, context, viewProj, CollectionsMarshal.AsSpan(_billboardScratch));
    }

    private void RenderHordeSubcycle(ID3D11DeviceContext context, int w, int h)
    {
        float t = (float)_elapsed;
        float aspect = Math.Max(0.25f, w / (float)Math.Max(1, h));
        const float fov = 0.95f;

        // Dynamic MOBA/Action-RPG orbiting combat camera with subtle combat shake during AoE bursts
        float camAngle = t * 0.34f;
        float shake = _shockwaveAlpha * 0.35f;
        Vector3 camPos = new(
            MathF.Cos(camAngle) * 32f + MathF.Sin(t * 43f) * shake,
            19.5f + MathF.Sin(t * 0.55f) * 3.2f,
            MathF.Sin(camAngle) * 32f + MathF.Cos(t * 37f) * shake);
        Vector3 camTarget = new(0f, 1.4f, 0f);

        Matrix4x4 view = Matrix4x4.CreateLookAt(camPos, camTarget, Vector3.UnitY);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.25f, 180f);
        Matrix4x4 viewProj = view * proj;

        Vector3 forward = Vector3.Normalize(camTarget - camPos);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        Vector3 up = Vector3.Cross(right, forward);

        Vector3 zenith = new(0.05f, 0.03f, 0.11f);
        Vector3 horizon = new(0.14f, 0.08f, 0.22f);

        _pipeline!.DrawSky(context, new SkyConstants
        {
            CameraForwardAndFov = new Vector4(forward, MathF.Tan(fov * 0.5f)),
            CameraRightAndAspect = new Vector4(right, aspect),
            CameraUpAndTime = new Vector4(up, t),
            SunDirAndShowSun = new Vector4(0.2f, 0.7f, 0.3f, 0f),
            ZenithColor = new Vector4(zenith, 1f),
            HorizonColor = new Vector4(horizon, 1f),
            GroundColor = new Vector4(0.04f, 0.03f, 0.07f, 1f),
            SunColor = new Vector4(1.0f, 0.5f, 0.2f, 1f)
        });

        _pipeline.BeginWorldPass(context);

        var cb = new WorldConstants
        {
            World = Matrix4x4.Identity,
            WorldViewProj = viewProj,
            CameraPosAndTime = new Vector4(camPos, t),
            SunDirAndFogDensity = new Vector4(Vector3.Normalize(new Vector3(0.35f, 0.85f, -0.35f)), 0.0085f),
            SunColorAndSpec = new Vector4(0.65f, 0.58f, 0.95f, 0.45f),
            FogColorAndAmbient = new Vector4(horizon, 0.78f),
            SkyZenithAndCount = new Vector4(zenith, 8f)
        };

        // 8 dynamic colored spell / combat lights (central boss pulse + 7 orbiting projectiles/bursts)
        cb.SetPointLight(0, new Vector3(0f, 3.2f, 0f), 30f, new Vector3(0.25f, 0.82f, 1.0f), 1.6f + _shockwaveAlpha * 2.2f);
        for (int i = 1; i < 8; i++)
        {
            float la = t * (1.2f + i * 0.23f) + i * 0.9f;
            float lr = 8f + (i % 3) * 6.5f;
            Vector3 lCol = (i % 3) switch
            {
                0 => new Vector3(1.0f, 0.45f, 0.14f),
                1 => new Vector3(0.75f, 0.28f, 1.0f),
                _ => new Vector3(0.18f, 0.92f, 0.76f)
            };
            cb.SetPointLight(i, new Vector3(MathF.Cos(la) * lr, 2.8f + MathF.Sin(t * 4f + i) * 1.1f, MathF.Sin(la) * lr), 20f, lCol, 1.55f);
        }

        _pipeline.UpdateWorldConstants(context, cb);
        _pipeline.DrawStaticMesh(context, _hordeArenaMesh!);

        // Build & upload dynamic 3D entity meshes + expanding AoE shockwave ring on the GPU
        int vertexCount = BuildDynamicHordeVertices(t);
        UploadAndDrawDynamicWorld(context, vertexCount);

        // Render projectiles + hundreds of additive volumetric bloom particles (real GPU overdraw bursts)
        _billboardScratch.Clear();
        for (int i = 0; i < _projectiles.Length; i++)
        {
            ref Projectile pr = ref _projectiles[i];
            if (pr.Life <= 0f) continue;
            ProceduralMeshBuilder.AppendBillboard(_billboardScratch, pr.Position, right, up, 0.85f, pr.Color);
        }

        for (int i = 0; i < _particles.Length; i++)
        {
            ref BurstParticle p = ref _particles[i];
            if (p.Life <= 0f) continue;
            float alpha = Math.Clamp(p.Life / p.MaxLife, 0f, 1f);
            Vector4 col = new(p.Color.X, p.Color.Y, p.Color.Z, alpha * p.Color.W);
            ProceduralMeshBuilder.AppendBillboard(_billboardScratch, p.Position, right, up, p.Size * (1.4f - alpha * 0.4f), col);
        }

        // Central boss energy core glow
        ProceduralMeshBuilder.AppendBillboard(
            _billboardScratch,
            new Vector3(0f, 2.8f + MathF.Sin(t * 3.5f) * 0.4f, 0f),
            right, up,
            3.2f + _shockwaveAlpha * 2.4f,
            new Vector4(0.32f, 0.85f, 1.0f, 0.92f));

        _pipeline.DrawAdditiveParticles(_device, context, viewProj, CollectionsMarshal.AsSpan(_billboardScratch));
    }

    private void ConfigureSimulationDensity(RenderDensity density)
    {
        _builtDensity = density;
        int entityCount = density switch
        {
            RenderDensity.Low => 120,
            RenderDensity.High => 320,
            _ => 200
        };
        int particleCount = density switch
        {
            RenderDensity.Low => 320,
            RenderDensity.High => 960,
            _ => 600
        };

        _entities = new HordeEntity[entityCount];
        for (int i = 0; i < entityCount; i++)
        {
            float a = (float)(_rng.NextDouble() * Math.PI * 2.0);
            float r = 6f + (float)_rng.NextDouble() * 19f;
            _entities[i] = new HordeEntity
            {
                Position = new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r),
                Velocity = Vector3.Zero,
                Phase = (float)(_rng.NextDouble() * Math.PI * 2.0),
                Speed = 3.5f + (float)_rng.NextDouble() * 4.5f,
                Size = 0.55f + (float)_rng.NextDouble() * 0.45f,
                Faction = i % 3
            };
        }

        _projectiles = new Projectile[96];
        _particles = new BurstParticle[particleCount];
        // 18 vertices per entity (6 triangular faces) + 96 vertices for shockwave ring
        int neededVerts = entityCount * 18 + 256;
        _dynamicWorldScratch = new WorldVertex[neededVerts];
    }

    private void UpdateHordeSimulation(float dt)
    {
        float t = (float)_elapsed;
        float pulseRadius = 5.5f + MathF.Sin(t * 1.4f) * 3.0f;

        // Multi-threaded CPU entity flocking / pursuit / orbiting simulation
        Parallel.For(0, _entities.Length, i =>
        {
            ref HordeEntity e = ref _entities[i];
            Vector3 toCenter = -e.Position;
            toCenter.Y = 0f;
            float dist = toCenter.Length();
            Vector3 dir = dist > 0.05f ? toCenter / dist : Vector3.UnitX;
            Vector3 tangent = new(-dir.Z, 0f, dir.X);

            // Orbit around central boss while lunging in/out
            float desiredDist = pulseRadius + (e.Faction * 4.2f) + MathF.Sin(t * 2.2f + e.Phase) * 3.8f;
            float radialForce = (dist - desiredDist) * 1.6f;
            float swirl = (e.Faction == 1 ? -1f : 1f) * e.Speed;

            Vector3 desiredVel = dir * radialForce + tangent * swirl;
            e.Velocity = Vector3.Lerp(e.Velocity, desiredVel, Math.Min(1f, dt * 4.5f));
            e.Position += e.Velocity * dt;
            e.Position.Y = MathF.Abs(MathF.Sin(t * 6.5f + e.Phase)) * 0.45f;

            // Clamp inside arena bounds
            float r = MathF.Sqrt(e.Position.X * e.Position.X + e.Position.Z * e.Position.Z);
            if (r > 24.5f)
            {
                e.Position.X *= 24.5f / r;
                e.Position.Z *= 24.5f / r;
            }
        });

        // Update projectiles
        for (int i = 0; i < _projectiles.Length; i++)
        {
            ref Projectile pr = ref _projectiles[i];
            if (pr.Life <= 0f) continue;
            pr.Position += pr.Velocity * dt;
            pr.Life -= dt;
        }

        // Update burst particles
        for (int i = 0; i < _particles.Length; i++)
        {
            ref BurstParticle p = ref _particles[i];
            if (p.Life <= 0f) continue;
            p.Position += p.Velocity * dt;
            p.Velocity.Y -= 3.8f * dt;
            if (p.Position.Y < 0.2f)
            {
                p.Position.Y = 0.2f;
                p.Velocity.Y *= -0.45f;
            }
            p.Life -= dt;
        }

        // Expanding AoE shockwave
        if (_shockwaveAlpha > 0f)
        {
            _shockwaveRadius += dt * 22f;
            _shockwaveAlpha = Math.Max(0f, _shockwaveAlpha - dt * 0.85f);
        }

        // Periodic teamfight / boss skill burst every ~1.6s
        _burstCooldown -= dt;
        if (_burstCooldown <= 0.0)
        {
            _burstCooldown = 1.45;
            SpawnHordeSkillBurst();
        }
    }

    private void SpawnHordeSkillBurst()
    {
        _shockwaveRadius = 1.2f;
        _shockwaveAlpha = 1.0f;

        Vector4[] palette =
        [
            new(1.0f, 0.48f, 0.14f, 0.92f),
            new(0.24f, 0.86f, 1.0f, 0.92f),
            new(0.80f, 0.32f, 1.0f, 0.92f)
        ];

        // Radial volley of glowing projectiles
        for (int i = 0; i < _projectiles.Length; i++)
        {
            float a = (i / (float)_projectiles.Length) * MathF.PI * 2f + (float)_elapsed;
            float spd = 11f + (i % 4) * 3.2f;
            _projectiles[i] = new Projectile
            {
                Position = new Vector3(MathF.Cos(a) * 1.4f, 1.8f, MathF.Sin(a) * 1.4f),
                Velocity = new Vector3(MathF.Cos(a) * spd, MathF.Sin(i) * 1.2f, MathF.Sin(a) * spd),
                Life = 1.35f,
                Color = palette[i % palette.Length]
            };
        }

        // Dense volumetric particle burst across arena + entity clashes
        for (int i = 0; i < _particles.Length; i++)
        {
            Vector3 origin = (i % 3 == 0)
                ? new Vector3(0f, 2.2f, 0f)
                : _entities[i % _entities.Length].Position + new Vector3(0f, 1.2f, 0f);

            float a = (float)(_rng.NextDouble() * Math.PI * 2.0);
            float spd = 2.5f + (float)_rng.NextDouble() * 9.5f;
            float life = 0.65f + (float)_rng.NextDouble() * 1.15f;
            _particles[i] = new BurstParticle
            {
                Position = origin,
                Velocity = new Vector3(MathF.Cos(a) * spd, 2.5f + (float)_rng.NextDouble() * 6.5f, MathF.Sin(a) * spd),
                Life = life,
                MaxLife = life,
                Size = 0.55f + (float)_rng.NextDouble() * 1.35f,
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
                float r = 4f + (float)_rng.NextDouble() * 24f;
                float life = 0.5f + (float)_rng.NextDouble() * 1.1f;
                p = new BurstParticle
                {
                    Position = new Vector3(MathF.Cos(a) * r, 0.8f + (float)_rng.NextDouble() * 5.2f, MathF.Sin(a) * r),
                    Velocity = new Vector3((float)(_rng.NextDouble() - 0.5) * 14f, (float)(_rng.NextDouble() - 0.3) * 4f, (float)(_rng.NextDouble() - 0.5) * 14f),
                    Life = life,
                    MaxLife = life,
                    Size = 0.25f + (float)_rng.NextDouble() * 0.55f,
                    Color = (i % 2 == 0)
                        ? new Vector4(0.24f, 0.84f, 1.0f, 0.85f)
                        : new Vector4(1.0f, 0.52f, 0.16f, 0.85f)
                };
            }
            else
            {
                p.Position += p.Velocity * dt;
                p.Life -= dt;
            }
        }
    }

    private int BuildDynamicHordeVertices(float t)
    {
        int v = 0;
        Vector4[] factionColors =
        [
            new(0.98f, 0.42f, 0.16f, 0.38f), // fiery orange warrior
            new(0.22f, 0.80f, 0.98f, 0.38f), // cyber cyan mage
            new(0.76f, 0.34f, 0.98f, 0.38f)  // arcane violet stalker
        ];

        for (int i = 0; i < _entities.Length; i++)
        {
            ref HordeEntity e = ref _entities[i];
            Vector4 col = factionColors[e.Faction];
            float s = e.Size;
            float h = s * 2.35f;
            Vector3 c = e.Position;
            Vector3 apex = new(c.X, c.Y + h, c.Z);

            float rot = t * 2.2f + e.Phase;
            float ca = MathF.Cos(rot) * s;
            float sa = MathF.Sin(rot) * s;

            Vector3 p0 = new(c.X + ca, c.Y + 0.15f, c.Z + sa);
            Vector3 p1 = new(c.X - sa, c.Y + 0.15f, c.Z + ca);
            Vector3 p2 = new(c.X - ca, c.Y + 0.15f, c.Z - sa);
            Vector3 p3 = new(c.X + sa, c.Y + 0.15f, c.Z - ca);

            WriteTri(ref v, apex, p0, p1, col);
            WriteTri(ref v, apex, p1, p2, col);
            WriteTri(ref v, apex, p2, p3, col);
            WriteTri(ref v, apex, p3, p0, col);
        }

        // Expanding emissive AoE shockwave ring on the arena floor
        if (_shockwaveAlpha > 0.02f)
        {
            const int segs = 32;
            float rIn = Math.Max(0.4f, _shockwaveRadius - 0.75f);
            float rOut = _shockwaveRadius;
            Vector4 ringCol = new(1.0f * _shockwaveAlpha, 0.48f * _shockwaveAlpha, 0.14f * _shockwaveAlpha, 0.95f);

            for (int i = 0; i < segs && v + 6 <= _dynamicWorldScratch.Length; i++)
            {
                float a0 = (i / (float)segs) * MathF.PI * 2f;
                float a1 = ((i + 1) / (float)segs) * MathF.PI * 2f;
                Vector3 i0 = new(MathF.Cos(a0) * rIn, 0.14f, MathF.Sin(a0) * rIn);
                Vector3 i1 = new(MathF.Cos(a1) * rIn, 0.14f, MathF.Sin(a1) * rIn);
                Vector3 o0 = new(MathF.Cos(a0) * rOut, 0.14f, MathF.Sin(a0) * rOut);
                Vector3 o1 = new(MathF.Cos(a1) * rOut, 0.14f, MathF.Sin(a1) * rOut);
                WriteTri(ref v, i0, o0, o1, ringCol, Vector3.UnitY);
                WriteTri(ref v, i0, o1, i1, ringCol, Vector3.UnitY);
            }
        }

        return v;
    }

    private void WriteTri(ref int idx, Vector3 a, Vector3 b, Vector3 c, Vector4 color, Vector3? forcedNormal = null)
    {
        if (idx + 3 > _dynamicWorldScratch.Length) return;
        Vector3 n = forcedNormal ?? ProceduralMeshBuilder.SafeNormal(Vector3.Cross(b - a, c - a));
        _dynamicWorldScratch[idx++] = new WorldVertex { Position = a, Normal = n, Color = color };
        _dynamicWorldScratch[idx++] = new WorldVertex { Position = b, Normal = n, Color = color };
        _dynamicWorldScratch[idx++] = new WorldVertex { Position = c, Normal = n, Color = color };
    }

    private void UploadAndDrawDynamicWorld(ID3D11DeviceContext ctx, int vertexCount)
    {
        if (vertexCount <= 0) return;

        if (_dynamicWorldVb is null || _dynamicWorldVbCapacity < vertexCount)
        {
            _dynamicWorldVb?.Dispose();
            _dynamicWorldVbCapacity = Math.Max(vertexCount + 512, 4096);
            _dynamicWorldVb = _device.CreateBuffer(
                (uint)(_dynamicWorldVbCapacity * sizeof(WorldVertex)),
                BindFlags.VertexBuffer,
                ResourceUsage.Dynamic,
                CpuAccessFlags.Write);
        }

        MappedSubresource map = ctx.Map(_dynamicWorldVb, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            fixed (WorldVertex* src = _dynamicWorldScratch)
            {
                long bytes = (long)vertexCount * sizeof(WorldVertex);
                Buffer.MemoryCopy(src, (void*)map.DataPointer, bytes, bytes);
            }
        }
        finally
        {
            ctx.Unmap(_dynamicWorldVb, 0);
        }

        _pipeline!.DrawDynamicWorldBuffer(ctx, _dynamicWorldVb, vertexCount, PrimitiveTopology.TriangleList);
    }

    private void BuildFpsTacticalArena(ID3D11Device device)
    {
        var b = new ProceduralMeshBuilder();
        Vector4 deck = new(0.11f, 0.14f, 0.20f, 0f);
        Vector4 wall = new(0.16f, 0.20f, 0.28f, 0f);
        Vector4 cover = new(0.22f, 0.26f, 0.34f, 0f);
        Vector4 cyanNeon = new(0.18f, 0.82f, 1.0f, 0.92f);
        Vector4 orangeNeon = new(1.0f, 0.48f, 0.16f, 0.92f);

        // Tactical main floor
        b.AddBox(new Vector3(0f, -0.4f, 0f), new Vector3(72f, 0.8f, 60f), deck);

        // Perimeter armored walls
        b.AddBox(new Vector3(0f, 5f, -30f), new Vector3(72f, 10f, 1.5f), wall);
        b.AddBox(new Vector3(0f, 5f, 30f), new Vector3(72f, 10f, 1.5f), wall);
        b.AddBox(new Vector3(-36f, 5f, 0f), new Vector3(1.5f, 10f, 60f), wall);
        b.AddBox(new Vector3(36f, 5f, 0f), new Vector3(1.5f, 10f, 60f), wall);

        // Corridor bays & architectural pillars with glowing strips
        for (int ix = -2; ix <= 2; ix++)
        {
            for (int iz = -2; iz <= 2; iz++)
            {
                if (ix == 0 && iz == 0) continue;
                float x = ix * 12f;
                float z = iz * 10f;
                b.AddBox(new Vector3(x, 4.5f, z), new Vector3(2.2f, 9f, 2.2f), wall);
                b.AddBox(new Vector3(x, 4.5f, z), new Vector3(2.35f, 0.25f, 2.35f), (ix + iz) % 2 == 0 ? cyanNeon : orangeNeon);
            }
        }

        // Overhead structural gantries (create closed-to-open corridor feeling during FPS sprint)
        for (int g = -2; g <= 2; g++)
        {
            b.AddBox(new Vector3(0f, 8.6f, g * 10f), new Vector3(70f, 0.8f, 1.2f), wall);
            b.AddBox(new Vector3(g * 12f, 8.6f, 0f), new Vector3(1.2f, 0.8f, 58f), wall);
        }

        // Tactical low cover barriers & central reactor core
        for (int i = 0; i < 12; i++)
        {
            float a = (i / 12f) * MathF.PI * 2f;
            float r = i % 2 == 0 ? 11f : 21f;
            b.AddBox(new Vector3(MathF.Cos(a) * r, 0.85f, MathF.Sin(a) * r), new Vector3(3.2f, 1.7f, 1.1f), cover);
        }

        b.AddCylinder(new Vector3(0f, 0f, 0f), 2.4f, 1.8f, 6.5f, 8, wall);
        b.AddHorizontalRing(new Vector3(0f, 0.08f, 0f), 3.6f, 4.1f, 32, orangeNeon);
        b.AddHorizontalRing(new Vector3(0f, 0.08f, 0f), 14.5f, 14.9f, 48, cyanNeon);

        _fpsArenaMesh = b.BuildTriangleMesh(device);
    }

    private void BuildHordeBattleArena(ID3D11Device device)
    {
        var b = new ProceduralMeshBuilder();
        Vector4 stoneDark = new(0.11f, 0.12f, 0.18f, 0f);
        Vector4 stoneMid = new(0.16f, 0.17f, 0.25f, 0f);
        Vector4 runeCyan = new(0.20f, 0.78f, 1.0f, 0.88f);
        Vector4 runePurple = new(0.66f, 0.28f, 0.96f, 0.88f);
        Vector4 runeOrange = new(1.0f, 0.45f, 0.15f, 0.92f);

        // Tiered circular stone battleground
        b.AddCylinder(new Vector3(0f, -1.2f, 0f), 28f, 27.2f, 1.2f, 40, stoneDark);
        b.AddHorizontalRing(new Vector3(0f, 0.05f, 0f), 0f, 27.2f, 40, stoneDark);
        b.AddHorizontalRing(new Vector3(0f, 0.08f, 0f), 5.6f, 6.0f, 40, runeCyan);
        b.AddHorizontalRing(new Vector3(0f, 0.08f, 0f), 13.5f, 14.0f, 48, runePurple);
        b.AddHorizontalRing(new Vector3(0f, 0.08f, 0f), 23.2f, 24.0f, 48, runeOrange);

        // 12 towering perimeter arena obelisks
        for (int i = 0; i < 12; i++)
        {
            float a = (i / 12f) * MathF.PI * 2f;
            Vector3 p = new(MathF.Cos(a) * 26.2f, 0f, MathF.Sin(a) * 26.2f);
            b.AddCylinder(p, 1.3f, 0.75f, 9.5f, 6, stoneMid);
            b.AddCone(p + new Vector3(0f, 9.5f, 0f), 0.75f, 2.2f, 6, i % 2 == 0 ? runeCyan : runePurple);
        }

        // Central shrine / boss pedestal
        b.AddCylinder(new Vector3(0f, 0f, 0f), 2.8f, 2.1f, 0.8f, 12, stoneMid);

        _hordeArenaMesh = b.BuildTriangleMesh(device);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _dynamicWorldVb?.Dispose();
        _hordeArenaMesh?.Dispose();
        _fpsArenaMesh?.Dispose();
        _pipeline?.Dispose();
    }
}
