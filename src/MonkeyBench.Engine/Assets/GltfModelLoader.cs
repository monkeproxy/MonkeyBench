using System.Numerics;
using MonkeyBench.Engine.Rendering;
using SharpGLTF.Schema2;
using Vortice.Direct3D11;

namespace MonkeyBench.Engine.Assets;

public readonly record struct GltfMaterialOverride(
    Vector3 BaseColorLinear,
    float Metallic,
    float Roughness,
    bool IsEmissive,
    Vector3 EmissiveLinear,
    bool IsReflectiveRoad,
    bool KeepEmbeddedTextures = true);

public sealed class LoadedMeshPart : IDisposable
{
    public StaticPbrMesh Mesh { get; }
    public string MaterialName { get; }
    public float Metallic { get; }
    public float Roughness { get; }
    public bool IsEmissive { get; }
    public bool IsReflectiveRoad { get; }
    public PbrMaterialTextures? EmbeddedTextures { get; }

    public LoadedMeshPart(
        StaticPbrMesh mesh,
        string materialName,
        float metallic,
        float roughness,
        bool isEmissive,
        bool isReflectiveRoad,
        PbrMaterialTextures? embeddedTextures = null)
    {
        Mesh = mesh;
        MaterialName = materialName;
        Metallic = metallic;
        Roughness = roughness;
        IsEmissive = isEmissive;
        IsReflectiveRoad = isReflectiveRoad;
        EmbeddedTextures = embeddedTextures;
    }

    public void Dispose()
    {
        Mesh.Dispose();
        EmbeddedTextures?.Dispose();
    }
}

public sealed class LoadedModelNode : IDisposable
{
    public string Name { get; }
    public Matrix4x4 LocalTransform { get; }
    public Vector3 PivotCenter { get; }
    public bool IsSpinningWheel { get; }
    public IReadOnlyList<LoadedMeshPart> Parts { get; }

    public LoadedModelNode(
        string name,
        Matrix4x4 localTransform,
        Vector3 pivotCenter,
        bool isSpinningWheel,
        IReadOnlyList<LoadedMeshPart> parts)
    {
        Name = name;
        LocalTransform = localTransform;
        PivotCenter = pivotCenter;
        IsSpinningWheel = isSpinningWheel;
        Parts = parts;
    }

    public void Dispose()
    {
        for (int i = 0; i < Parts.Count; i++)
        {
            Parts[i].Dispose();
        }
    }
}

public sealed class LoadedGltfModel : IDisposable
{
    public IReadOnlyList<LoadedModelNode> Nodes { get; }

    public LoadedGltfModel(IReadOnlyList<LoadedModelNode> nodes)
    {
        Nodes = nodes;
    }

    public void Dispose()
    {
        for (int i = 0; i < Nodes.Count; i++)
        {
            Nodes[i].Dispose();
        }
    }
}

public static class GltfModelLoader
{
    private sealed class MaterialBatch
    {
        public string Name = "Default";
        public float Metallic;
        public float Roughness = 0.5f;
        public bool IsEmissive;
        public bool IsReflectiveRoad;
        public Material? SourceMaterial;
        public bool KeepEmbeddedTextures = true;
        public readonly List<PbrVertex> Vertices = new();
        public readonly List<uint> Indices = new();
    }

    public static LoadedGltfModel LoadFromFile(
        ID3D11Device device,
        ID3D11DeviceContext context,
        string glbPath,
        int maxEmbeddedTexDim = 1024,
        bool batchByMaterial = false,
        Func<string, bool>? isWheelGroupPredicate = null,
        Func<string, bool>? skipNodePredicate = null,
        Func<string, Vector3, float, float, Vector3, GltfMaterialOverride?>? materialCustomizer = null)
    {
        ModelRoot root = ModelRoot.Load(glbPath);
        Scene? defaultScene = root.DefaultScene ?? root.LogicalScenes.FirstOrDefault();
        if (defaultScene is null)
        {
            return new LoadedGltfModel([]);
        }

        if (!batchByMaterial)
        {
            var nodes = new List<LoadedModelNode>();
            foreach (Node rootNode in defaultScene.VisualChildren)
            {
                CollectUnbatchedNodes(device, context, rootNode, Matrix4x4.Identity, maxEmbeddedTexDim, skipNodePredicate, materialCustomizer, nodes);
            }
            return new LoadedGltfModel(nodes);
        }

        // Batched mode: merges all static body nodes by material (huge draw-call reduction for AAA models!)
        // while keeping each spinning wheel assembly cleanly grouped around its true axle pivot.
        var staticBatches = new Dictionary<string, MaterialBatch>(StringComparer.OrdinalIgnoreCase);
        var wheelGroups = new Dictionary<string, (Dictionary<string, MaterialBatch> batches, Vector3 min, Vector3 max)>(StringComparer.OrdinalIgnoreCase);

        foreach (Node rootNode in defaultScene.VisualChildren)
        {
            CollectBatched(
                rootNode,
                Matrix4x4.Identity,
                activeWheelGroup: null,
                isWheelGroupPredicate,
                skipNodePredicate,
                materialCustomizer,
                staticBatches,
                wheelGroups);
        }

        var resultNodes = new List<LoadedModelNode>();
        var staticParts = BuildPartsFromBatches(device, context, staticBatches, maxEmbeddedTexDim);
        if (staticParts.Count > 0)
        {
            resultNodes.Add(new LoadedModelNode("StaticBody", Matrix4x4.Identity, Vector3.Zero, isSpinningWheel: false, staticParts));
        }

        foreach (var kv in wheelGroups)
        {
            Vector3 pivot = (kv.Value.min + kv.Value.max) * 0.5f;
            var wheelParts = BuildPartsFromBatches(device, context, kv.Value.batches, maxEmbeddedTexDim);
            if (wheelParts.Count > 0)
            {
                resultNodes.Add(new LoadedModelNode(kv.Key, Matrix4x4.Identity, pivot, isSpinningWheel: true, wheelParts));
            }
        }

        return new LoadedGltfModel(resultNodes);
    }

    private static void CollectUnbatchedNodes(
        ID3D11Device device,
        ID3D11DeviceContext context,
        Node node,
        Matrix4x4 parentWorld,
        int maxEmbeddedTexDim,
        Func<string, bool>? skipNodePredicate,
        Func<string, Vector3, float, float, Vector3, GltfMaterialOverride?>? materialCustomizer,
        List<LoadedModelNode> dst)
    {
        string nodeName = node.Name ?? string.Empty;
        if (skipNodePredicate is not null && skipNodePredicate(nodeName))
        {
            return;
        }

        Matrix4x4 world = node.LocalMatrix * parentWorld;

        if (node.Mesh is not null)
        {
            var batches = new Dictionary<string, MaterialBatch>(StringComparer.OrdinalIgnoreCase);
            foreach (MeshPrimitive prim in node.Mesh.Primitives)
            {
                AppendPrimitiveToBatch(prim, Matrix4x4.Identity, materialCustomizer, batches, out _, out _);
            }

            var parts = BuildPartsFromBatches(device, context, batches, maxEmbeddedTexDim);
            if (parts.Count > 0)
            {
                dst.Add(new LoadedModelNode(nodeName, world, Vector3.Zero, isSpinningWheel: false, parts));
            }
        }

        foreach (Node child in node.VisualChildren)
        {
            CollectUnbatchedNodes(device, context, child, world, maxEmbeddedTexDim, skipNodePredicate, materialCustomizer, dst);
        }
    }

    private static void CollectBatched(
        Node node,
        Matrix4x4 parentWorld,
        string? activeWheelGroup,
        Func<string, bool>? isWheelGroupPredicate,
        Func<string, bool>? skipNodePredicate,
        Func<string, Vector3, float, float, Vector3, GltfMaterialOverride?>? materialCustomizer,
        Dictionary<string, MaterialBatch> staticBatches,
        Dictionary<string, (Dictionary<string, MaterialBatch> batches, Vector3 min, Vector3 max)> wheelGroups)
    {
        string nodeName = node.Name ?? string.Empty;
        if (skipNodePredicate is not null && skipNodePredicate(nodeName))
        {
            return;
        }

        // For wheel assemblies, straighten any pre-posed front-wheel steering yaw so the car drives straight!
        Matrix4x4 local = node.LocalMatrix;
        string? wheelGroup = activeWheelGroup;
        if (wheelGroup is null && isWheelGroupPredicate is not null && isWheelGroupPredicate(nodeName))
        {
            wheelGroup = nodeName;
            // Remove steering twist from front wheel group while preserving translation
            if (nodeName.Contains("Front", StringComparison.OrdinalIgnoreCase))
            {
                local = Matrix4x4.CreateTranslation(local.Translation);
            }
        }

        Matrix4x4 world = local * parentWorld;

        if (node.Mesh is not null)
        {
            // Keep brake pads/calipers static even if nested inside a Wheel group
            bool isStaticBrakePart = wheelGroup is not null &&
                (nodeName.Contains("BrakePad", StringComparison.OrdinalIgnoreCase) ||
                 nodeName.Contains("Caliper", StringComparison.OrdinalIgnoreCase));

            Dictionary<string, MaterialBatch> targetBatches;
            bool trackWheelBounds = false;
            if (wheelGroup is not null && !isStaticBrakePart)
            {
                if (!wheelGroups.TryGetValue(wheelGroup, out var wg))
                {
                    wg = (new Dictionary<string, MaterialBatch>(StringComparer.OrdinalIgnoreCase), new Vector3(float.MaxValue), new Vector3(float.MinValue));
                    wheelGroups[wheelGroup] = wg;
                }
                targetBatches = wg.batches;
                trackWheelBounds = true;
            }
            else
            {
                targetBatches = staticBatches;
            }

            foreach (MeshPrimitive prim in node.Mesh.Primitives)
            {
                AppendPrimitiveToBatch(prim, world, materialCustomizer, targetBatches, out Vector3 pMin, out Vector3 pMax);
                if (trackWheelBounds && wheelGroup is not null)
                {
                    var wg = wheelGroups[wheelGroup];
                    wheelGroups[wheelGroup] = (wg.batches, Vector3.Min(wg.min, pMin), Vector3.Max(wg.max, pMax));
                }
            }
        }

        foreach (Node child in node.VisualChildren)
        {
            CollectBatched(child, world, wheelGroup, isWheelGroupPredicate, skipNodePredicate, materialCustomizer, staticBatches, wheelGroups);
        }
    }

    private static void AppendPrimitiveToBatch(
        MeshPrimitive prim,
        in Matrix4x4 transform,
        Func<string, Vector3, float, float, Vector3, GltfMaterialOverride?>? materialCustomizer,
        Dictionary<string, MaterialBatch> batches,
        out Vector3 minPos,
        out Vector3 maxPos)
    {
        minPos = new Vector3(float.MaxValue);
        maxPos = new Vector3(float.MinValue);

        Accessor? posAcc = prim.GetVertexAccessor("POSITION");
        if (posAcc is null) return;

        IList<Vector3> positions = posAcc.AsVector3Array();
        if (positions.Count == 0) return;

        IList<Vector3>? normals = prim.GetVertexAccessor("NORMAL")?.AsVector3Array();
        IList<Vector2>? uvs = prim.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array();
        IList<Vector4>? colors = prim.GetVertexAccessor("COLOR_0")?.AsColorArray();

        Material? mat = prim.Material;
        string matName = string.IsNullOrWhiteSpace(mat?.Name) ? "DefaultDark" : mat.Name;

        Vector3 baseColor = Vector3.One;
        float metallic = 0.1f;
        float roughness = 0.5f;
        Vector3 emissive = Vector3.Zero;

        if (mat is not null)
        {
            MaterialChannel? baseChannel = mat.FindChannel("BaseColor");
            if (baseChannel.HasValue)
            {
                Vector4 bc = baseChannel.Value.Color;
                baseColor = new Vector3(bc.X, bc.Y, bc.Z);
            }

            MaterialChannel? mrChannel = mat.FindChannel("MetallicRoughness");
            if (mrChannel.HasValue)
            {
                metallic = (float)mrChannel.Value.GetFactor("MetallicFactor");
                roughness = (float)mrChannel.Value.GetFactor("RoughnessFactor");
            }

            // Carefully detect true emissive materials (avoiding SharpGLTF default Vector4.One on empty Emissive channels)
            MaterialChannel? emChannel = mat.FindChannel("Emissive");
            if (emChannel.HasValue)
            {
                Vector4 ec = emChannel.Value.Color;
                bool looksLikeDummyWhite = MathF.Abs(ec.X - 1f) < 1e-4f && MathF.Abs(ec.Y - 1f) < 1e-4f && MathF.Abs(ec.Z - 1f) < 1e-4f;
                bool nameIndicatesLight =
                    matName.Contains("Emissive", StringComparison.OrdinalIgnoreCase) ||
                    matName.Contains("Light", StringComparison.OrdinalIgnoreCase) ||
                    matName.Contains("Lamp", StringComparison.OrdinalIgnoreCase) ||
                    matName.Contains("Neon", StringComparison.OrdinalIgnoreCase) ||
                    matName.Contains("Sign", StringComparison.OrdinalIgnoreCase) ||
                    matName.Contains("Dashboard", StringComparison.OrdinalIgnoreCase);

                if ((!looksLikeDummyWhite || nameIndicatesLight) && (ec.X > 0.01f || ec.Y > 0.01f || ec.Z > 0.01f))
                {
                    emissive = new Vector3(ec.X, ec.Y, ec.Z);
                }
            }
        }

        bool isEmissive = emissive.LengthSquared() > 0.002f;
        bool isReflectiveRoad = matName.Contains("RoadSurface", StringComparison.OrdinalIgnoreCase);
        bool keepEmbeddedTextures = true;

        if (materialCustomizer is not null)
        {
            GltfMaterialOverride? custom = materialCustomizer(matName, baseColor, metallic, roughness, emissive);
            if (custom.HasValue)
            {
                baseColor = custom.Value.BaseColorLinear;
                metallic = custom.Value.Metallic;
                roughness = custom.Value.Roughness;
                isEmissive = custom.Value.IsEmissive;
                emissive = custom.Value.EmissiveLinear;
                isReflectiveRoad = custom.Value.IsReflectiveRoad;
                keepEmbeddedTextures = custom.Value.KeepEmbeddedTextures;
            }
        }

        string batchKey = matName;
        if (!batches.TryGetValue(batchKey, out MaterialBatch? batch))
        {
            batch = new MaterialBatch
            {
                Name = matName,
                Metallic = metallic,
                Roughness = roughness,
                IsEmissive = isEmissive,
                IsReflectiveRoad = isReflectiveRoad,
                SourceMaterial = mat,
                KeepEmbeddedTextures = keepEmbeddedTextures
            };
            batches[batchKey] = batch;
        }

        Vector3 tintRgb = isEmissive ? emissive : baseColor;
        float materialTag = isReflectiveRoad ? -1.0f : (isEmissive ? 1.0f : 0.0f);

        bool hasTransform = transform != Matrix4x4.Identity;
        uint baseVertexOffset = (uint)batch.Vertices.Count;

        for (int i = 0; i < positions.Count; i++)
        {
            Vector3 p = hasTransform ? Vector3.Transform(positions[i], transform) : positions[i];
            minPos = Vector3.Min(minPos, p);
            maxPos = Vector3.Max(maxPos, p);

            Vector3 n = normals is not null && i < normals.Count
                ? (hasTransform ? ProceduralMeshBuilder.SafeNormal(Vector3.TransformNormal(normals[i], transform)) : normals[i])
                : Vector3.UnitY;

            Vector3 vCol = colors is not null && i < colors.Count
                ? new Vector3(colors[i].X, colors[i].Y, colors[i].Z) * tintRgb
                : tintRgb;

            batch.Vertices.Add(new PbrVertex
            {
                Position = p,
                Normal = n,
                Color = new Vector4(vCol, materialTag),
                TexCoord = uvs is not null && i < uvs.Count ? uvs[i] : Vector2.Zero
            });
        }

        foreach ((int a, int b, int c) in prim.GetTriangleIndices())
        {
            uint ia = baseVertexOffset + (uint)a;
            uint ib = baseVertexOffset + (uint)b;
            uint ic = baseVertexOffset + (uint)c;
            batch.Indices.Add(ia);
            batch.Indices.Add(ib);
            batch.Indices.Add(ic);

            if (normals is null)
            {
                PbrVertex va = batch.Vertices[(int)ia];
                PbrVertex vb = batch.Vertices[(int)ib];
                PbrVertex vc = batch.Vertices[(int)ic];
                Vector3 fn = ProceduralMeshBuilder.SafeNormal(Vector3.Cross(vb.Position - va.Position, vc.Position - va.Position));
                va.Normal = fn; vb.Normal = fn; vc.Normal = fn;
                batch.Vertices[(int)ia] = va;
                batch.Vertices[(int)ib] = vb;
                batch.Vertices[(int)ic] = vc;
            }
        }
    }

    private static List<LoadedMeshPart> BuildPartsFromBatches(
        ID3D11Device device,
        ID3D11DeviceContext context,
        Dictionary<string, MaterialBatch> batches,
        int maxEmbeddedTexDim)
    {
        var parts = new List<LoadedMeshPart>(batches.Count);

        foreach (MaterialBatch batch in batches.Values)
        {
            if (batch.Vertices.Count == 0 || batch.Indices.Count == 0)
            {
                continue;
            }

            ID3D11Buffer vb = device.CreateBuffer(batch.Vertices.ToArray(), BindFlags.VertexBuffer);
            ID3D11Buffer ib = device.CreateBuffer(batch.Indices.ToArray(), BindFlags.IndexBuffer);
            var gpuMesh = new StaticPbrMesh(vb, ib, batch.Indices.Count);

            PbrMaterialTextures? embeddedTextures = null;
            if (batch.KeepEmbeddedTextures && batch.SourceMaterial is not null)
            {
                ReadOnlySpan<byte> aBytes = GetEmbeddedImageBytes(batch.SourceMaterial, "BaseColor");
                ReadOnlySpan<byte> nBytes = GetEmbeddedImageBytes(batch.SourceMaterial, "Normal");
                ReadOnlySpan<byte> mrBytes = GetEmbeddedImageBytes(batch.SourceMaterial, "MetallicRoughness");

                if (!aBytes.IsEmpty || !nBytes.IsEmpty || !mrBytes.IsEmpty)
                {
                    embeddedTextures = TextureAssetLoader.LoadPbrMaterialFromMemory(
                        device, context, aBytes, nBytes, mrBytes, batch.Roughness, maxEmbeddedTexDim);
                }
            }

            parts.Add(new LoadedMeshPart(
                gpuMesh,
                batch.Name,
                batch.Metallic,
                batch.Roughness,
                batch.IsEmissive,
                batch.IsReflectiveRoad,
                embeddedTextures));
        }

        return parts;
    }

    private static ReadOnlySpan<byte> GetEmbeddedImageBytes(Material mat, string channelName)
    {
        MaterialChannel? ch = mat.FindChannel(channelName);
        if (!ch.HasValue || ch.Value.Texture?.PrimaryImage is null)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        return ch.Value.Texture.PrimaryImage.Content.Content.Span;
    }
}
