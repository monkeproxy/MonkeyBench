using System.Numerics;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;

namespace StabilityAssetBuilder;

using Mesh = MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;
using Vertex = VertexBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;

/// <summary>
/// Pure-managed Catmull-Clark quad subdivision surface builder for smooth, organic automotive bodywork.
/// Converts a clean automotive quad control cage into silky G2-smooth curved geometry with smooth vertex normals.
/// </summary>
internal sealed class SubdivisionQuadMesh
{
    private readonly List<Vector3> _verts = new();
    private readonly List<(int a, int b, int c, int d)> _quads = new();

    public int AddVertex(Vector3 p)
    {
        _verts.Add(p);
        return _verts.Count - 1;
    }

    public void AddQuad(int a, int b, int c, int d)
    {
        _quads.Add((a, b, c, d));
    }

    public SubdivisionQuadMesh SubdivideCatmullClark(int iterations)
    {
        SubdivisionQuadMesh current = this;
        for (int iter = 0; iter < iterations; iter++)
        {
            current = current.SubdivideOnce();
        }
        return current;
    }

    private SubdivisionQuadMesh SubdivideOnce()
    {
        int nV = _verts.Count;
        int nF = _quads.Count;

        // 1. Face points = centroid of each quad
        var facePoints = new Vector3[nF];
        var vertAdjFaces = new List<int>[nV];
        for (int i = 0; i < nV; i++) vertAdjFaces[i] = new List<int>(4);

        var edgeMap = new Dictionary<(int, int), (int f0, int f1)>();

        void RegisterEdge(int u, int v, int fIdx)
        {
            var key = u < v ? (u, v) : (v, u);
            if (edgeMap.TryGetValue(key, out var existing))
            {
                edgeMap[key] = (existing.f0, fIdx);
            }
            else
            {
                edgeMap[key] = (fIdx, -1);
            }
        }

        for (int f = 0; f < nF; f++)
        {
            var (a, b, c, d) = _quads[f];
            facePoints[f] = (_verts[a] + _verts[b] + _verts[c] + _verts[d]) * 0.25f;
            vertAdjFaces[a].Add(f);
            vertAdjFaces[b].Add(f);
            vertAdjFaces[c].Add(f);
            vertAdjFaces[d].Add(f);

            RegisterEdge(a, b, f);
            RegisterEdge(b, c, f);
            RegisterEdge(c, d, f);
            RegisterEdge(d, a, f);
        }

        // 2. Edge points & edge adjacency per vertex
        var edgePointIndices = new Dictionary<(int, int), int>(edgeMap.Count);
        var edgeMidpointsPerVert = new List<(Vector3 mid, bool isBoundary)>[nV];
        for (int i = 0; i < nV; i++) edgeMidpointsPerVert[i] = new List<(Vector3, bool)>(4);

        var next = new SubdivisionQuadMesh();

        // Reserve indices 0..nV-1 for updated original vertices
        for (int i = 0; i < nV; i++) next._verts.Add(Vector3.Zero);

        // Add face points at indices nV..nV+nF-1
        int faceOffset = next._verts.Count;
        for (int f = 0; f < nF; f++) next._verts.Add(facePoints[f]);

        // Add edge points
        foreach (var kv in edgeMap)
        {
            var (u, v) = kv.Key;
            var (f0, f1) = kv.Value;
            Vector3 mid = (_verts[u] + _verts[v]) * 0.5f;
            bool isBoundary = f1 < 0;

            Vector3 ep = isBoundary
                ? mid
                : (_verts[u] + _verts[v] + facePoints[f0] + facePoints[f1]) * 0.25f;

            int epIdx = next.AddVertex(ep);
            edgePointIndices[kv.Key] = epIdx;

            edgeMidpointsPerVert[u].Add((mid, isBoundary));
            edgeMidpointsPerVert[v].Add((mid, isBoundary));
        }

        // 3. Update original vertices with Catmull-Clark rule
        for (int i = 0; i < nV; i++)
        {
            Vector3 p = _verts[i];
            var edges = edgeMidpointsPerVert[i];
            var faces = vertAdjFaces[i];

            int boundaryCount = 0;
            Vector3 boundaryMidSum = Vector3.Zero;
            for (int e = 0; e < edges.Count; e++)
            {
                if (edges[e].isBoundary)
                {
                    boundaryMidSum += edges[e].mid;
                    boundaryCount++;
                }
            }

            if (boundaryCount >= 2)
            {
                next._verts[i] = p * 0.5f + (boundaryMidSum / boundaryCount) * 0.5f;
            }
            else if (faces.Count >= 3 && edges.Count == faces.Count)
            {
                int n = faces.Count;
                Vector3 fAvg = Vector3.Zero;
                for (int f = 0; f < n; f++) fAvg += facePoints[faces[f]];
                fAvg /= n;

                Vector3 rAvg = Vector3.Zero;
                for (int e = 0; e < n; e++) rAvg += edges[e].mid;
                rAvg /= n;

                next._verts[i] = (fAvg + 2f * rAvg + (n - 3f) * p) / n;
            }
            else
            {
                next._verts[i] = p;
            }
        }

        // 4. Emit 4 child quads per original quad
        int GetEdgeIdx(int u, int v) => edgePointIndices[u < v ? (u, v) : (v, u)];

        for (int f = 0; f < nF; f++)
        {
            var (a, b, c, d) = _quads[f];
            int fp = faceOffset + f;
            int eAB = GetEdgeIdx(a, b);
            int eBC = GetEdgeIdx(b, c);
            int eCD = GetEdgeIdx(c, d);
            int eDA = GetEdgeIdx(d, a);

            next.AddQuad(a, eAB, fp, eDA);
            next.AddQuad(b, eBC, fp, eAB);
            next.AddQuad(c, eCD, fp, eBC);
            next.AddQuad(d, eDA, fp, eCD);
        }

        return next;
    }

    public void EmitToMesh(Mesh target, MaterialBuilder mat, bool invertWinding = false)
    {
        int nV = _verts.Count;
        var normals = new Vector3[nV];

        // Compute smooth area-weighted vertex normals
        foreach (var (a, b, c, d) in _quads)
        {
            Vector3 va = _verts[a], vb = _verts[b], vc = _verts[c], vd = _verts[d];
            Vector3 n = invertWinding
                ? Vector3.Cross(vc - va, vb - va) + Vector3.Cross(vd - va, vc - va)
                : Vector3.Cross(vb - va, vc - va) + Vector3.Cross(vc - va, vd - va);
            normals[a] += n;
            normals[b] += n;
            normals[c] += n;
            normals[d] += n;
        }

        for (int i = 0; i < nV; i++)
        {
            normals[i] = MeshHelpers.SafeNormal(normals[i]);
        }

        var prim = target.UsePrimitive(mat);
        Vector4 white = Vector4.One;

        foreach (var (a, b, c, d) in _quads)
        {
            Vertex MakeV(int idx)
            {
                Vector3 p = _verts[idx];
                Vector2 uv = new(p.X * 0.35f + 0.5f, p.Z * 0.25f + 0.5f);
                return new Vertex(new VertexPositionNormal(p, normals[idx]), new VertexColor1Texture1(white, uv));
            }

            var va = MakeV(a);
            var vb = MakeV(b);
            var vc = MakeV(c);
            var vd = MakeV(d);

            if (invertWinding)
            {
                prim.AddTriangle(va, vc, vb);
                prim.AddTriangle(va, vd, vc);
            }
            else
            {
                prim.AddTriangle(va, vb, vc);
                prim.AddTriangle(va, vc, vd);
            }
        }
    }
}
