using System.Numerics;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

namespace StabilityAssetBuilder;

using Vertex = VertexBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;

internal static class MeshHelpers
{
    public static MaterialBuilder MakeMaterial(
        string name,
        Vector3 baseColor,
        float metallic = 0.1f,
        float roughness = 0.5f,
        Vector3? emissive = null)
    {
        var mat = new MaterialBuilder(name)
            .WithMetallicRoughnessShader()
            .WithBaseColor(new Vector4(baseColor, 1f))
            .WithMetallicRoughness(metallic, roughness)
            .WithDoubleSide(true);

        if (emissive.HasValue && emissive.Value.LengthSquared() > 1e-5f)
        {
            mat.WithEmissive(emissive.Value);
        }

        return mat;
    }

    public static void AddQuad(
        MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty> mesh,
        MaterialBuilder mat,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD,
        Vector4 color,
        Vector3? forcedNormal = null)
    {
        Vector3 n = forcedNormal ?? SafeNormal(Vector3.Cross(b - a, c - a));
        var prim = mesh.UsePrimitive(mat);
        var va = new Vertex(new VertexPositionNormal(a, n), new VertexColor1Texture1(color, uvA));
        var vb = new Vertex(new VertexPositionNormal(b, n), new VertexColor1Texture1(color, uvB));
        var vc = new Vertex(new VertexPositionNormal(c, n), new VertexColor1Texture1(color, uvC));
        var vd = new Vertex(new VertexPositionNormal(d, n), new VertexColor1Texture1(color, uvD));
        prim.AddTriangle(va, vb, vc);
        prim.AddTriangle(va, vc, vd);
    }

    public static void AddTriangle(
        MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty> mesh,
        MaterialBuilder mat,
        Vector3 a, Vector3 b, Vector3 c,
        Vector2 uvA, Vector2 uvB, Vector2 uvC,
        Vector4 color,
        Vector3? forcedNormal = null)
    {
        Vector3 n = forcedNormal ?? SafeNormal(Vector3.Cross(b - a, c - a));
        var prim = mesh.UsePrimitive(mat);
        var va = new Vertex(new VertexPositionNormal(a, n), new VertexColor1Texture1(color, uvA));
        var vb = new Vertex(new VertexPositionNormal(b, n), new VertexColor1Texture1(color, uvB));
        var vc = new Vertex(new VertexPositionNormal(c, n), new VertexColor1Texture1(color, uvC));
        prim.AddTriangle(va, vb, vc);
    }

    public static void AddBox(
        MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty> mesh,
        MaterialBuilder mat,
        Vector3 center,
        Vector3 size,
        Vector4 color,
        float uvScale = 0.2f)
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

        float ux = MathF.Max(0.25f, size.X * uvScale);
        float uy = MathF.Max(0.25f, size.Y * uvScale);
        float uz = MathF.Max(0.25f, size.Z * uvScale);

        AddQuad(mesh, mat, p001, p101, p111, p011, new(0, 0), new(ux, 0), new(ux, uy), new(0, uy), color, Vector3.UnitZ);
        AddQuad(mesh, mat, p100, p000, p010, p110, new(0, 0), new(ux, 0), new(ux, uy), new(0, uy), color, -Vector3.UnitZ);
        AddQuad(mesh, mat, p101, p100, p110, p111, new(0, 0), new(uz, 0), new(uz, uy), new(0, uy), color, Vector3.UnitX);
        AddQuad(mesh, mat, p000, p001, p011, p010, new(0, 0), new(uz, 0), new(uz, uy), new(0, uy), color, -Vector3.UnitX);
        AddQuad(mesh, mat, p011, p111, p110, p010, new(0, 0), new(ux, 0), new(ux, uz), new(0, uz), color, Vector3.UnitY);
        AddQuad(mesh, mat, p000, p100, p101, p001, new(0, 0), new(ux, 0), new(ux, uz), new(0, uz), color, -Vector3.UnitY);
    }

    /// <summary>
    /// Extrudes a symmetric cross-section profile along Z (profile points are in YZ, with half-width W at each point).
    /// Produces crisp sports-car hull geometry with clean outward normals!
    /// </summary>
    public static void AddExtrudedHull(
        MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty> mesh,
        MaterialBuilder mat,
        (float z, float yBot, float yTop, float halfWBot, float halfWTop)[] stations,
        Vector4 color,
        bool capBack = true,
        bool capFront = true)
    {
        for (int i = 0; i < stations.Length - 1; i++)
        {
            var s0 = stations[i];
            var s1 = stations[i + 1];

            Vector3 lB0 = new(+s0.halfWBot, s0.yBot, s0.z);
            Vector3 lT0 = new(+s0.halfWTop, s0.yTop, s0.z);
            Vector3 rB0 = new(-s0.halfWBot, s0.yBot, s0.z);
            Vector3 rT0 = new(-s0.halfWTop, s0.yTop, s0.z);

            Vector3 lB1 = new(+s1.halfWBot, s1.yBot, s1.z);
            Vector3 lT1 = new(+s1.halfWTop, s1.yTop, s1.z);
            Vector3 rB1 = new(-s1.halfWBot, s1.yBot, s1.z);
            Vector3 rT1 = new(-s1.halfWTop, s1.yTop, s1.z);

            float v0 = (s0.z + 2.2f) * 0.25f;
            float v1 = (s1.z + 2.2f) * 0.25f;

            // Top surface
            AddQuad(mesh, mat, rT0, lT0, lT1, rT1, new(0, v0), new(1, v0), new(1, v1), new(0, v1), color);
            // Bottom surface
            AddQuad(mesh, mat, lB0, rB0, rB1, lB1, new(0, v0), new(1, v0), new(1, v1), new(0, v1), color);
            // Left (+X) flank
            AddQuad(mesh, mat, lB0, lB1, lT1, lT0, new(v0, 0), new(v1, 0), new(v1, 1), new(v0, 1), color);
            // Right (-X) flank
            AddQuad(mesh, mat, rB1, rB0, rT0, rT1, new(v1, 0), new(v0, 0), new(v0, 1), new(v1, 1), color);
        }

        if (capBack)
        {
            var s = stations[0];
            AddQuad(
                mesh, mat,
                new(-s.halfWBot, s.yBot, s.z),
                new(+s.halfWBot, s.yBot, s.z),
                new(+s.halfWTop, s.yTop, s.z),
                new(-s.halfWTop, s.yTop, s.z),
                new(0, 0), new(1, 0), new(1, 1), new(0, 1),
                color, -Vector3.UnitZ);
        }

        if (capFront)
        {
            var s = stations[^1];
            AddQuad(
                mesh, mat,
                new(+s.halfWBot, s.yBot, s.z),
                new(-s.halfWBot, s.yBot, s.z),
                new(-s.halfWTop, s.yTop, s.z),
                new(+s.halfWTop, s.yTop, s.z),
                new(0, 0), new(1, 0), new(1, 1), new(0, 1),
                color, Vector3.UnitZ);
        }
    }

    public static void AddCylinderY(
        MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty> mesh,
        MaterialBuilder mat,
        Vector3 baseCenter,
        float radiusBottom,
        float radiusTop,
        float height,
        int segments,
        Vector4 color,
        bool capTop = true,
        bool capBottom = false,
        float uvScale = 0.25f)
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

            Vector3 n = SafeNormal(new Vector3((c0 + c1) * 0.5f, (radiusBottom - radiusTop) / MathF.Max(height, 0.01f), (s0 + s1) * 0.5f));
            float u0 = f0 * radiusBottom * 2f * MathF.PI * uvScale;
            float u1 = f1 * radiusBottom * 2f * MathF.PI * uvScale;
            float vh = height * uvScale;
            AddQuad(mesh, mat, b0, b1, t1, t0, new(u0, 0), new(u1, 0), new(u1, vh), new(u0, vh), color, n);

            if (capTop && radiusTop > 1e-4f)
            {
                Vector3 tc = baseCenter + new Vector3(0, height, 0);
                AddTriangle(mesh, mat, tc, t0, t1, new(0.5f, 0.5f), new(c0 * 0.5f + 0.5f, s0 * 0.5f + 0.5f), new(c1 * 0.5f + 0.5f, s1 * 0.5f + 0.5f), color, Vector3.UnitY);
            }

            if (capBottom && radiusBottom > 1e-4f)
            {
                AddTriangle(mesh, mat, baseCenter, b1, b0, new(0.5f, 0.5f), new(c1 * 0.5f + 0.5f, s1 * 0.5f + 0.5f), new(c0 * 0.5f + 0.5f, s0 * 0.5f + 0.5f), color, -Vector3.UnitY);
            }
        }
    }

    public static void AddCylinderX(
        MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty> mesh,
        MaterialBuilder mat,
        Vector3 center,
        float radius,
        float width,
        int segments,
        Vector4 color,
        bool capSides = true)
    {
        float hx = width * 0.5f;
        for (int i = 0; i < segments; i++)
        {
            float f0 = i / (float)segments;
            float f1 = (i + 1) / (float)segments;
            float a0 = f0 * MathF.PI * 2f;
            float a1 = f1 * MathF.PI * 2f;
            float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0);
            float c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);

            Vector3 pL0 = center + new Vector3(-hx, c0 * radius, s0 * radius);
            Vector3 pL1 = center + new Vector3(-hx, c1 * radius, s1 * radius);
            Vector3 pR0 = center + new Vector3(+hx, c0 * radius, s0 * radius);
            Vector3 pR1 = center + new Vector3(+hx, c1 * radius, s1 * radius);

            Vector3 n = SafeNormal(new Vector3(0, (c0 + c1) * 0.5f, (s0 + s1) * 0.5f));
            AddQuad(mesh, mat, pL0, pR0, pR1, pL1, new(0, f0), new(1, f0), new(1, f1), new(0, f1), color, n);

            if (capSides)
            {
                Vector3 cL = center + new Vector3(-hx, 0, 0);
                Vector3 cR = center + new Vector3(+hx, 0, 0);
                AddTriangle(mesh, mat, cL, pL1, pL0, new(0.5f, 0.5f), new(c1 * 0.5f + 0.5f, s1 * 0.5f + 0.5f), new(c0 * 0.5f + 0.5f, s0 * 0.5f + 0.5f), color, -Vector3.UnitX);
                AddTriangle(mesh, mat, cR, pR0, pR1, new(0.5f, 0.5f), new(c0 * 0.5f + 0.5f, s0 * 0.5f + 0.5f), new(c1 * 0.5f + 0.5f, s1 * 0.5f + 0.5f), color, Vector3.UnitX);
            }
        }
    }

    public static void AddTubeSegment(
        MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty> mesh,
        MaterialBuilder mat,
        Vector3 p0,
        Vector3 p1,
        float radius,
        int sides,
        Vector4 color)
    {
        Vector3 axis = p1 - p0;
        float len = axis.Length();
        if (len < 1e-5f) return;
        Vector3 fwd = axis / len;
        Vector3 refUp = MathF.Abs(Vector3.Dot(fwd, Vector3.UnitY)) > 0.92f ? Vector3.UnitX : Vector3.UnitY;
        Vector3 right = Vector3.Normalize(Vector3.Cross(fwd, refUp));
        Vector3 up = Vector3.Cross(right, fwd);

        for (int i = 0; i < sides; i++)
        {
            float a0 = (i / (float)sides) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)sides) * MathF.PI * 2f;
            Vector3 d0 = right * MathF.Cos(a0) + up * MathF.Sin(a0);
            Vector3 d1 = right * MathF.Cos(a1) + up * MathF.Sin(a1);
            Vector3 n = SafeNormal(d0 + d1);

            AddQuad(
                mesh, mat,
                p0 + d0 * radius,
                p0 + d1 * radius,
                p1 + d1 * radius,
                p1 + d0 * radius,
                new(0, 0), new(1, 0), new(1, 1), new(0, 1),
                color, n);
        }
    }

    public static Vector3 SafeNormal(Vector3 v)
    {
        float len = v.Length();
        return len > 1e-5f ? v / len : Vector3.UnitY;
    }
}
