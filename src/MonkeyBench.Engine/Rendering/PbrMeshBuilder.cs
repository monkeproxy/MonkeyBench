using System.Numerics;
using Vortice.Direct3D11;

namespace MonkeyBench.Engine.Rendering;

public sealed class PbrMeshBuilder
{
    private readonly List<PbrVertex> _vertices = new();
    private readonly List<uint> _indices = new();

    public void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector4 color, Vector3? forcedNormal = null)
    {
        Vector3 n = forcedNormal ?? ProceduralMeshBuilder.SafeNormal(Vector3.Cross(b - a, c - a));
        uint idx = (uint)_vertices.Count;
        _vertices.Add(new PbrVertex { Position = a, Normal = n, Color = color, TexCoord = uvA });
        _vertices.Add(new PbrVertex { Position = b, Normal = n, Color = color, TexCoord = uvB });
        _vertices.Add(new PbrVertex { Position = c, Normal = n, Color = color, TexCoord = uvC });
        _indices.Add(idx); _indices.Add(idx + 1); _indices.Add(idx + 2);
    }

    public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD, Vector4 color, Vector3? forcedNormal = null)
    {
        Vector3 n = forcedNormal ?? ProceduralMeshBuilder.SafeNormal(Vector3.Cross(b - a, c - a));
        uint idx = (uint)_vertices.Count;
        _vertices.Add(new PbrVertex { Position = a, Normal = n, Color = color, TexCoord = uvA });
        _vertices.Add(new PbrVertex { Position = b, Normal = n, Color = color, TexCoord = uvB });
        _vertices.Add(new PbrVertex { Position = c, Normal = n, Color = color, TexCoord = uvC });
        _vertices.Add(new PbrVertex { Position = d, Normal = n, Color = color, TexCoord = uvD });
        _indices.Add(idx); _indices.Add(idx + 1); _indices.Add(idx + 2);
        _indices.Add(idx); _indices.Add(idx + 2); _indices.Add(idx + 3);
    }

    public void AddBox(Vector3 center, Vector3 size, Vector4 color, float uvTile = 0.25f)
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

        float ux = MathF.Max(0.25f, size.X * uvTile);
        float uy = MathF.Max(0.25f, size.Y * uvTile);
        float uz = MathF.Max(0.25f, size.Z * uvTile);

        AddQuad(p001, p101, p111, p011, new(0, 0), new(ux, 0), new(ux, uy), new(0, uy), color, Vector3.UnitZ);
        AddQuad(p100, p000, p010, p110, new(0, 0), new(ux, 0), new(ux, uy), new(0, uy), color, -Vector3.UnitZ);
        AddQuad(p101, p100, p110, p111, new(0, 0), new(uz, 0), new(uz, uy), new(0, uy), color, Vector3.UnitX);
        AddQuad(p000, p001, p011, p010, new(0, 0), new(uz, 0), new(uz, uy), new(0, uy), color, -Vector3.UnitX);
        AddQuad(p011, p111, p110, p010, new(0, 0), new(ux, 0), new(ux, uz), new(0, uz), color, Vector3.UnitY);
        AddQuad(p000, p100, p101, p001, new(0, 0), new(ux, 0), new(ux, uz), new(0, uz), color, -Vector3.UnitY);
    }

    public void AddCone(Vector3 baseCenter, float radius, float height, int segments, Vector4 color, float uvScale = 1f)
    {
        Vector3 apex = baseCenter + new Vector3(0, height, 0);
        for (int i = 0; i < segments; i++)
        {
            float f0 = i / (float)segments;
            float f1 = (i + 1) / (float)segments;
            float a0 = f0 * MathF.PI * 2f;
            float a1 = f1 * MathF.PI * 2f;
            Vector3 p0 = baseCenter + new Vector3(MathF.Cos(a0) * radius, 0, MathF.Sin(a0) * radius);
            Vector3 p1 = baseCenter + new Vector3(MathF.Cos(a1) * radius, 0, MathF.Sin(a1) * radius);
            Vector3 mid = (p0 + p1) * 0.5f - baseCenter;
            Vector3 n = ProceduralMeshBuilder.SafeNormal(new Vector3(mid.X, radius * 0.55f, mid.Z));
            AddTriangle(apex, p0, p1, new(0.5f * uvScale, uvScale), new(f0 * uvScale, 0), new(f1 * uvScale, 0), color, n);
        }
    }

    public void AddCylinder(Vector3 baseCenter, float radiusBottom, float radiusTop, float height, int segments, Vector4 color, float uvScale = 1f)
    {
        for (int i = 0; i < segments; i++)
        {
            float f0 = i / (float)segments;
            float f1 = (i + 1) / (float)segments;
            float a0 = f0 * MathF.PI * 2f;
            float a1 = f1 * MathF.PI * 2f;
            float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0);
            float c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);
            Vector3 b0 = baseCenter + new Vector3(c0 * radiusBottom, 0, s0 * radiusBottom);
            Vector3 b1 = baseCenter + new Vector3(c1 * radiusBottom, 0, s1 * radiusBottom);
            Vector3 t0 = baseCenter + new Vector3(c0 * radiusTop, height, s0 * radiusTop);
            Vector3 t1 = baseCenter + new Vector3(c1 * radiusTop, height, s1 * radiusTop);
            Vector3 n = ProceduralMeshBuilder.SafeNormal(new Vector3((c0 + c1) * 0.5f, 0.08f, (s0 + s1) * 0.5f));
            AddQuad(b0, b1, t1, t0, new(f0 * uvScale, 0), new(f1 * uvScale, 0), new(f1 * uvScale, uvScale), new(f0 * uvScale, uvScale), color, n);
        }
    }

    public void AddHorizontalRing(Vector3 center, float innerR, float outerR, int segments, Vector4 color, float uvScale = 2f)
    {
        for (int i = 0; i < segments; i++)
        {
            float f0 = i / (float)segments;
            float f1 = (i + 1) / (float)segments;
            float a0 = f0 * MathF.PI * 2f;
            float a1 = f1 * MathF.PI * 2f;
            float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0);
            float c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);

            Vector3 i0 = center + new Vector3(c0 * innerR, 0, s0 * innerR);
            Vector3 i1 = center + new Vector3(c1 * innerR, 0, s1 * innerR);
            Vector3 o0 = center + new Vector3(c0 * outerR, 0, s0 * outerR);
            Vector3 o1 = center + new Vector3(c1 * outerR, 0, s1 * outerR);
            AddQuad(i0, o0, o1, i1, new(f0 * uvScale, 0), new(f0 * uvScale, 1), new(f1 * uvScale, 1), new(f1 * uvScale, 0), color, Vector3.UnitY);
        }
    }

    /// <summary>Builds a high-detail multi-tier pine tree prototype centered at origin for DX11 hardware instancing.</summary>
    public static StaticPbrMesh BuildDetailedPinePrototype(ID3D11Device device)
    {
        var b = new PbrMeshBuilder();
        Vector4 trunk = new(0.32f, 0.21f, 0.13f, 0f);
        b.AddCylinder(Vector3.Zero, 0.26f, 0.13f, 2.2f, 8, trunk, 1.5f);

        // 5 lush staggered foliage tiers (rich silhouette & crisp cast shadows!)
        float[] tierY = [1.15f, 2.15f, 3.10f, 3.95f, 4.70f];
        float[] tierR = [1.85f, 1.58f, 1.30f, 0.98f, 0.65f];
        float[] tierH = [1.75f, 1.60f, 1.45f, 1.30f, 1.25f];
        for (int t = 0; t < tierY.Length; t++)
        {
            float shade = 0.24f + t * 0.038f;
            Vector4 leaf = new(0.11f + t * 0.01f, shade, 0.14f + t * 0.01f, 0f);
            b.AddCone(new Vector3(0f, tierY[t], 0f), tierR[t], tierH[t], 9, leaf, 2.0f);
        }

        return b.Build(device);
    }

    /// <summary>Builds a faceted boulder prototype centered at origin for DX11 hardware instancing.</summary>
    public static StaticPbrMesh BuildBoulderPrototype(ID3D11Device device)
    {
        var b = new PbrMeshBuilder();
        Vector4 col = new(0.45f, 0.47f, 0.51f, 0f);
        const int segs = 10;
        Vector3 top = new(0f, 0.85f, 0f);
        Vector3 bot = new(0f, -0.45f, 0f);

        Vector3[] upper = new Vector3[segs];
        Vector3[] lower = new Vector3[segs];
        for (int i = 0; i < segs; i++)
        {
            float a = (i / (float)segs) * MathF.PI * 2f;
            float r1 = 0.72f + 0.22f * MathF.Sin(i * 2.7f);
            float r2 = 0.95f + 0.18f * MathF.Cos(i * 1.9f);
            upper[i] = new Vector3(MathF.Cos(a) * r1, 0.42f + 0.1f * MathF.Sin(i * 3.1f), MathF.Sin(a) * r1);
            lower[i] = new Vector3(MathF.Cos(a + 0.2f) * r2, -0.08f, MathF.Sin(a + 0.2f) * r2);
        }

        for (int i = 0; i < segs; i++)
        {
            int n = (i + 1) % segs;
            float u0 = i / (float)segs;
            float u1 = (i + 1) / (float)segs;
            b.AddTriangle(top, upper[i], upper[n], new(0.5f, 1f), new(u0, 0.65f), new(u1, 0.65f), col);
            b.AddQuad(lower[i], lower[n], upper[n], upper[i], new(u0, 0.2f), new(u1, 0.2f), new(u1, 0.65f), new(u0, 0.65f), col);
            b.AddTriangle(bot, lower[n], lower[i], new(0.5f, 0f), new(u1, 0.2f), new(u0, 0.2f), col * 0.85f);
        }

        return b.Build(device);
    }

    /// <summary>Builds a 3-blade crossed wind-swaying 3D grass tuft for massive instanced meadow coverage.</summary>
    public static StaticPbrMesh BuildGrassTuftPrototype(ID3D11Device device)
    {
        var b = new PbrMeshBuilder();
        Vector4 baseCol = new(0.24f, 0.50f, 0.20f, 0f);
        for (int blade = 0; blade < 4; blade++)
        {
            float a = (blade / 4f) * MathF.PI + 0.2f;
            float ca = MathF.Cos(a) * 0.26f;
            float sa = MathF.Sin(a) * 0.26f;
            float h = 0.55f + (blade % 2) * 0.22f;
            Vector3 p0 = new(-ca, 0f, -sa);
            Vector3 p1 = new(ca, 0f, sa);
            Vector3 tip = new(sa * 0.35f, h, -ca * 0.35f);
            b.AddTriangle(p0, p1, tip, new(0, 0), new(1, 0), new(0.5f, 1f), baseCol, Vector3.UnitY);
        }
        return b.Build(device);
    }

    /// <summary>Builds a detailed multi-part armored warrior/sentinel prototype for Gaming Horde instancing.</summary>
    public static StaticPbrMesh BuildArmoredWarriorPrototype(ID3D11Device device)
    {
        var b = new PbrMeshBuilder();
        Vector4 armor = new(0.75f, 0.78f, 0.85f, 0f);
        Vector4 coreGlow = new(1.0f, 0.95f, 0.90f, 0.85f);

        // Armored legs / base pedestal
        b.AddBox(new Vector3(-0.22f, 0.45f, 0f), new Vector3(0.24f, 0.90f, 0.28f), armor, 0.6f);
        b.AddBox(new Vector3(0.22f, 0.45f, 0f), new Vector3(0.24f, 0.90f, 0.28f), armor, 0.6f);
        // Chestplate + glowing reactor core
        b.AddBox(new Vector3(0f, 1.32f, 0f), new Vector3(0.76f, 0.88f, 0.46f), armor, 0.6f);
        b.AddBox(new Vector3(0f, 1.38f, 0.24f), new Vector3(0.28f, 0.28f, 0.08f), coreGlow, 0.5f);
        // Pauldrons (shoulder guards)
        b.AddBox(new Vector3(-0.56f, 1.58f, 0f), new Vector3(0.38f, 0.38f, 0.48f), armor, 0.6f);
        b.AddBox(new Vector3(0.56f, 1.58f, 0f), new Vector3(0.38f, 0.38f, 0.48f), armor, 0.6f);
        // Helmet + glowing visor
        b.AddCylinder(new Vector3(0f, 1.78f, 0f), 0.26f, 0.20f, 0.44f, 8, armor, 1f);
        b.AddBox(new Vector3(0f, 2.02f, 0.20f), new Vector3(0.32f, 0.10f, 0.12f), coreGlow, 0.5f);
        // Glowing energy blade held forward
        b.AddBox(new Vector3(0.62f, 1.48f, 0.75f), new Vector3(0.08f, 0.14f, 1.45f), coreGlow, 0.5f);

        return b.Build(device);
    }

    public StaticPbrMesh Build(ID3D11Device device)
    {
        ID3D11Buffer vb = device.CreateBuffer(_vertices.ToArray(), BindFlags.VertexBuffer);
        ID3D11Buffer ib = device.CreateBuffer(_indices.ToArray(), BindFlags.IndexBuffer);
        return new StaticPbrMesh(vb, ib, _indices.Count);
    }
}
