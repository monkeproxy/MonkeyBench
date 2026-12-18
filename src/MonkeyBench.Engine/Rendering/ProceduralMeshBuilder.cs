using System.Numerics;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace MonkeyBench.Engine.Rendering;

public sealed class ProceduralMeshBuilder
{
    private readonly List<WorldVertex> _vertices = new();
    private readonly List<uint> _indices = new();

    public void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector4 color, Vector3? forcedNormal = null)
    {
        Vector3 normal = forcedNormal ?? SafeNormal(Vector3.Cross(b - a, c - a));
        uint idx = (uint)_vertices.Count;
        _vertices.Add(new WorldVertex { Position = a, Normal = normal, Color = color });
        _vertices.Add(new WorldVertex { Position = b, Normal = normal, Color = color });
        _vertices.Add(new WorldVertex { Position = c, Normal = normal, Color = color });
        _indices.Add(idx);
        _indices.Add(idx + 1);
        _indices.Add(idx + 2);
    }

    public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector4 color, Vector3? forcedNormal = null)
    {
        Vector3 normal = forcedNormal ?? SafeNormal(Vector3.Cross(b - a, c - a));
        uint idx = (uint)_vertices.Count;
        _vertices.Add(new WorldVertex { Position = a, Normal = normal, Color = color });
        _vertices.Add(new WorldVertex { Position = b, Normal = normal, Color = color });
        _vertices.Add(new WorldVertex { Position = c, Normal = normal, Color = color });
        _vertices.Add(new WorldVertex { Position = d, Normal = normal, Color = color });
        _indices.Add(idx); _indices.Add(idx + 1); _indices.Add(idx + 2);
        _indices.Add(idx); _indices.Add(idx + 2); _indices.Add(idx + 3);
    }

    public void AddBox(Vector3 center, Vector3 size, Vector4 color)
    {
        Vector3 h = size * 0.5f;
        Vector3 p000 = center + new Vector3(-h.X, -h.Y, -h.Z);
        Vector3 p100 = center + new Vector3(h.X, -h.Y, -h.Z);
        Vector3 p110 = center + new Vector3(h.X, h.Y, -h.Z);
        Vector3 p010 = center + new Vector3(-h.X, h.Y, -h.Z);
        Vector3 p001 = center + new Vector3(-h.X, -h.Y, h.Z);
        Vector3 p101 = center + new Vector3(h.X, -h.Y, h.Z);
        Vector3 p111 = center + new Vector3(h.X, h.Y, h.Z);
        Vector3 p011 = center + new Vector3(-h.X, h.Y, h.Z);

        AddQuad(p001, p101, p111, p011, color, Vector3.UnitZ);
        AddQuad(p100, p000, p010, p110, color, -Vector3.UnitZ);
        AddQuad(p101, p100, p110, p111, color, Vector3.UnitX);
        AddQuad(p000, p001, p011, p010, color, -Vector3.UnitX);
        AddQuad(p011, p111, p110, p010, color, Vector3.UnitY);
        AddQuad(p000, p100, p101, p001, color, -Vector3.UnitY);
    }

    public void AddCone(Vector3 baseCenter, float radius, float height, int segments, Vector4 color)
    {
        Vector3 apex = baseCenter + new Vector3(0, height, 0);
        for (int i = 0; i < segments; i++)
        {
            float a0 = (i / (float)segments) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)segments) * MathF.PI * 2f;
            Vector3 p0 = baseCenter + new Vector3(MathF.Cos(a0) * radius, 0, MathF.Sin(a0) * radius);
            Vector3 p1 = baseCenter + new Vector3(MathF.Cos(a1) * radius, 0, MathF.Sin(a1) * radius);
            Vector3 mid = (p0 + p1) * 0.5f - baseCenter;
            Vector3 n = SafeNormal(new Vector3(mid.X, radius * 0.65f, mid.Z));
            AddTriangle(apex, p0, p1, color, n);
        }
    }

    public void AddCylinder(Vector3 baseCenter, float radiusBottom, float radiusTop, float height, int segments, Vector4 color)
    {
        for (int i = 0; i < segments; i++)
        {
            float a0 = (i / (float)segments) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)segments) * MathF.PI * 2f;
            float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0);
            float c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);
            Vector3 b0 = baseCenter + new Vector3(c0 * radiusBottom, 0, s0 * radiusBottom);
            Vector3 b1 = baseCenter + new Vector3(c1 * radiusBottom, 0, s1 * radiusBottom);
            Vector3 t0 = baseCenter + new Vector3(c0 * radiusTop, height, s0 * radiusTop);
            Vector3 t1 = baseCenter + new Vector3(c1 * radiusTop, height, s1 * radiusTop);
            Vector3 n = SafeNormal(new Vector3((c0 + c1) * 0.5f, 0.1f, (s0 + s1) * 0.5f));
            AddQuad(b0, b1, t1, t0, color, n);
        }
    }

    public void AddPineTree(Vector3 groundPos, float scale, float colorVariance)
    {
        Vector4 trunk = new(0.28f, 0.19f, 0.12f, 0f);
        float g = Math.Clamp(0.32f + colorVariance * 0.12f, 0.20f, 0.52f);
        Vector4 leaf1 = new(0.10f, g, 0.14f, 0f);
        Vector4 leaf2 = new(0.12f, g + 0.05f, 0.16f, 0f);
        Vector4 leaf3 = new(0.15f, g + 0.09f, 0.18f, 0f);

        AddCylinder(groundPos, 0.22f * scale, 0.14f * scale, 1.3f * scale, 5, trunk);
        AddCone(groundPos + new Vector3(0, 1.0f * scale, 0), 1.35f * scale, 2.2f * scale, 6, leaf1);
        AddCone(groundPos + new Vector3(0, 2.3f * scale, 0), 1.05f * scale, 1.9f * scale, 6, leaf2);
        AddCone(groundPos + new Vector3(0, 3.4f * scale, 0), 0.72f * scale, 1.5f * scale, 6, leaf3);
    }

    public void AddRock(Vector3 center, float radius, float seed)
    {
        Vector4 col = new(0.36f + (seed % 0.08f), 0.38f + (seed % 0.07f), 0.42f + (seed % 0.06f), 0f);
        float sx = radius * (0.85f + (seed * 1.3f % 0.45f));
        float sy = radius * (0.55f + (seed * 2.1f % 0.35f));
        float sz = radius * (0.85f + (seed * 3.7f % 0.45f));

        Vector3 top = center + new Vector3(0, sy, 0);
        Vector3 bot = center + new Vector3(0, -sy * 0.5f, 0);
        const int seg = 6;
        Span<Vector3> ring = stackalloc Vector3[seg];
        for (int i = 0; i < seg; i++)
        {
            float a = (i / (float)seg) * MathF.PI * 2f + seed;
            float rMod = 0.8f + 0.35f * MathF.Sin(i * 2.1f + seed * 5f);
            ring[i] = center + new Vector3(MathF.Cos(a) * sx * rMod, sy * 0.1f, MathF.Sin(a) * sz * rMod);
        }

        for (int i = 0; i < seg; i++)
        {
            Vector3 a = ring[i];
            Vector3 b = ring[(i + 1) % seg];
            Vector3 nUp = SafeNormal(Vector3.Cross(b - top, a - top));
            if (nUp.Y < 0) nUp = -nUp;
            AddTriangle(top, a, b, col, nUp);
            AddTriangle(bot, b, a, col * 0.82f, SafeNormal((a + b) * 0.5f - center));
        }
    }

    public void AddHorizontalRing(Vector3 center, float innerR, float outerR, int segments, Vector4 color)
    {
        for (int i = 0; i < segments; i++)
        {
            float a0 = (i / (float)segments) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)segments) * MathF.PI * 2f;
            float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0);
            float c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);

            Vector3 i0 = center + new Vector3(c0 * innerR, 0, s0 * innerR);
            Vector3 i1 = center + new Vector3(c1 * innerR, 0, s1 * innerR);
            Vector3 o0 = center + new Vector3(c0 * outerR, 0, s0 * outerR);
            Vector3 o1 = center + new Vector3(c1 * outerR, 0, s1 * outerR);
            AddQuad(i0, o0, o1, i1, color, Vector3.UnitY);
        }
    }

    public void AddLine(Vector3 a, Vector3 b, Vector4 color)
    {
        _vertices.Add(new WorldVertex { Position = a, Normal = Vector3.UnitY, Color = color });
        _vertices.Add(new WorldVertex { Position = b, Normal = Vector3.UnitY, Color = color });
    }

    public StaticGpuMesh BuildTriangleMesh(ID3D11Device device)
    {
        ID3D11Buffer vb = device.CreateBuffer(_vertices.ToArray(), BindFlags.VertexBuffer);
        ID3D11Buffer ib = device.CreateBuffer(_indices.ToArray(), BindFlags.IndexBuffer);
        return new StaticGpuMesh(vb, ib, _vertices.Count, _indices.Count, PrimitiveTopology.TriangleList);
    }

    public StaticGpuMesh BuildLineMesh(ID3D11Device device)
    {
        ID3D11Buffer vb = device.CreateBuffer(_vertices.ToArray(), BindFlags.VertexBuffer);
        return new StaticGpuMesh(vb, null, _vertices.Count, 0, PrimitiveTopology.LineList);
    }

    public static Vector3 SafeNormal(Vector3 v)
    {
        float len = v.Length();
        return len > 1e-5f ? v / len : Vector3.UnitY;
    }

    public static void AppendBillboard(
        List<ParticleVertex> dst,
        Vector3 center,
        Vector3 camRight,
        Vector3 camUp,
        float halfSize,
        Vector4 color)
    {
        Vector3 r = camRight * halfSize;
        Vector3 u = camUp * halfSize;
        Vector3 p0 = center - r - u;
        Vector3 p1 = center + r - u;
        Vector3 p2 = center + r + u;
        Vector3 p3 = center - r + u;

        dst.Add(new ParticleVertex { Position = p0, Uv = new Vector2(-1, -1), Color = color });
        dst.Add(new ParticleVertex { Position = p1, Uv = new Vector2(1, -1), Color = color });
        dst.Add(new ParticleVertex { Position = p2, Uv = new Vector2(1, 1), Color = color });
        dst.Add(new ParticleVertex { Position = p0, Uv = new Vector2(-1, -1), Color = color });
        dst.Add(new ParticleVertex { Position = p2, Uv = new Vector2(1, 1), Color = color });
        dst.Add(new ParticleVertex { Position = p3, Uv = new Vector2(-1, 1), Color = color });
    }
}
