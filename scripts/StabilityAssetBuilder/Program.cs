using System.Numerics;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;

namespace StabilityAssetBuilder;

using Mesh = MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;
using Vertex = VertexBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;

internal static class Program
{
    private const float SegmentLength = 80f;

    private static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--inspect")
        {
            InspectGlb(args[1]);
            return 0;
        }

        bool carOnly = args.Contains("--car-only", StringComparer.OrdinalIgnoreCase);
        string repoRoot = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) is string argPath
            ? Path.GetFullPath(argPath)
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

        string outDir = Path.Combine(repoRoot, "Assets", "Scenes", "Stability");
        string texDir = Path.Combine(outDir, "textures");
        Directory.CreateDirectory(outDir);
        Directory.CreateDirectory(texDir);

        if (carOnly)
        {
            Console.WriteLine($"Regenerating 3 sculpted black hatchback LOD GLBs -> {outDir}");
            BuildBlackHatchback(Path.Combine(outDir, "hatch_car_low.glb"), detailTier: 0);
            BuildBlackHatchback(Path.Combine(outDir, "hatch_car_mid.glb"), detailTier: 1);
            BuildBlackHatchback(Path.Combine(outDir, "hatch_car_high.glb"), detailTier: 2);
        }
        else
        {
            Console.WriteLine($"Generating Midnight Neon Expressway assets -> {outDir}");
            TextureGenerator.GenerateAll(texDir);
            Console.WriteLine("  [OK] Pre-baked PBR PNG textures generated.");
            BuildBlackHatchback(Path.Combine(outDir, "hatch_car_low.glb"), detailTier: 0);
            BuildBlackHatchback(Path.Combine(outDir, "hatch_car_mid.glb"), detailTier: 1);
            BuildBlackHatchback(Path.Combine(outDir, "hatch_car_high.glb"), detailTier: 2);
            BuildHighwaySegment(Path.Combine(outDir, "highway_segment.glb"));
            BuildSkylineLeft(Path.Combine(outDir, "skyline_left.glb"));
            BuildSkylineRight(Path.Combine(outDir, "skyline_right.glb"));
        }

        foreach (string glb in Directory.GetFiles(outDir, "*.glb"))
        {
            var model = ModelRoot.Load(glb);
            int prims = model.LogicalMeshes.Sum(m => m.Primitives.Count);
            int verts = model.LogicalMeshes.Sum(m => m.Primitives.Sum(p => p.GetVertexAccessor("POSITION").Count));
            long kb = new FileInfo(glb).Length / 1024;
            Console.WriteLine($"  [OK] {Path.GetFileName(glb)} ({kb} KB, {model.LogicalNodes.Count} nodes, {prims} primitives, {verts} verts)");
        }

        return 0;
    }

    private static void BuildBlackHatchback(string outputPath, int detailTier)
    {
        var scene = new SceneBuilder($"BlackCompactHatchback_L{detailTier}");

        // Rich obsidian-black metallic clearcoat vs darker matte diffuser for crisp form separation!
        var matBodyBlack = MeshHelpers.MakeMaterial("CarBodyBlack", new Vector3(0.015f, 0.018f, 0.026f), metallic: 0.84f, roughness: 0.13f);
        var matTrimGloss = MeshHelpers.MakeMaterial("CarTrimGloss", new Vector3(0.006f, 0.007f, 0.010f), metallic: 0.48f, roughness: 0.18f);
        var matTrimSatin = MeshHelpers.MakeMaterial("CarTrimSatin", new Vector3(0.18f, 0.21f, 0.26f), metallic: 0.88f, roughness: 0.22f);
        var matBumperMatte = MeshHelpers.MakeMaterial("CarBumperMatte", new Vector3(0.0045f, 0.0050f, 0.0070f), metallic: 0.08f, roughness: 0.78f);
        var matGlass = MeshHelpers.MakeMaterial("CarGlassSmoked", new Vector3(0.005f, 0.008f, 0.015f), metallic: 0.36f, roughness: 0.05f);
        var matTailHousing = MeshHelpers.MakeMaterial("CarTailHousing", new Vector3(0.022f, 0.004f, 0.006f), metallic: 0.42f, roughness: 0.10f);
        var matTailLed = MeshHelpers.MakeMaterial("EmissiveTailRed", new Vector3(1.0f, 0.035f, 0.045f), metallic: 0f, roughness: 0.12f, emissive: new Vector3(2.25f, 0.04f, 0.05f));
        var matTailAccent = MeshHelpers.MakeMaterial("EmissiveTailDeep", new Vector3(1.0f, 0.06f, 0.03f), metallic: 0f, roughness: 0.14f, emissive: new Vector3(1.55f, 0.05f, 0.035f));
        var matHeadLed = MeshHelpers.MakeMaterial("EmissiveHeadlight", new Vector3(0.80f, 0.93f, 1.0f), metallic: 0f, roughness: 0.12f, emissive: new Vector3(2.0f, 2.5f, 3.0f));
        var matPlate = MeshHelpers.MakeMaterial("EmissivePlate", new Vector3(0.42f, 0.48f, 0.56f), metallic: 0f, roughness: 0.35f, emissive: new Vector3(0.24f, 0.28f, 0.34f));
        var matPlateStripe = MeshHelpers.MakeMaterial("EmissivePlateBlue", new Vector3(0.05f, 0.24f, 0.78f), metallic: 0f, roughness: 0.35f, emissive: new Vector3(0.04f, 0.20f, 0.62f));
        var matTire = MeshHelpers.MakeMaterial("CarTire", new Vector3(0.009f, 0.009f, 0.012f), metallic: 0.04f, roughness: 0.84f);
        var matRimDark = MeshHelpers.MakeMaterial("CarRimDark", new Vector3(0.018f, 0.020f, 0.026f), metallic: 0.82f, roughness: 0.22f);
        var matRimSilver = MeshHelpers.MakeMaterial("CarRimSilver", new Vector3(0.48f, 0.52f, 0.60f), metallic: 0.94f, roughness: 0.15f);

        int bodySubdiv = detailTier; // 0 = Low, 1 = Mid, 2 = High (visible smoothness progression!)
        int curveSegs = detailTier == 0 ? 10 : (detailTier == 1 ? 18 : 26);
        int wheelSegs = detailTier == 0 ? 12 : (detailTier == 1 ? 20 : 28);

        Vector4 white = Vector4.One;
        var bodyMesh = new Mesh("HatchBodyMesh");

        (float z, float yBot, float yMid, float ySh, float yRoof, float wBot, float wMid, float wSh, float wRoof, float endCurve)[] stations =
        [
            (-1.89f, 0.34f, 0.64f, 0.98f, 1.38f, 0.72f, 0.82f, 0.81f, 0.60f, +0.11f),
            (-1.76f, 0.25f, 0.65f, 1.01f, 1.47f, 0.82f, 0.88f, 0.86f, 0.65f, +0.07f),
            (-1.48f, 0.22f, 0.66f, 1.03f, 1.53f, 0.85f, 0.90f, 0.88f, 0.68f, +0.02f),
            (-1.05f, 0.22f, 0.65f, 1.03f, 1.55f, 0.85f, 0.90f, 0.88f, 0.69f,  0.00f),
            (-0.35f, 0.22f, 0.64f, 1.01f, 1.55f, 0.85f, 0.89f, 0.87f, 0.69f,  0.00f),
            (+0.32f, 0.22f, 0.62f, 0.98f, 1.52f, 0.85f, 0.89f, 0.86f, 0.67f,  0.00f),
            (+0.88f, 0.23f, 0.60f, 0.94f, 1.05f, 0.84f, 0.88f, 0.85f, 0.74f, -0.02f),
            (+1.42f, 0.25f, 0.56f, 0.84f, 0.90f, 0.82f, 0.86f, 0.83f, 0.70f, -0.05f),
            (+1.80f, 0.29f, 0.52f, 0.70f, 0.74f, 0.76f, 0.81f, 0.77f, 0.62f, -0.09f),
            (+1.91f, 0.35f, 0.48f, 0.58f, 0.61f, 0.64f, 0.69f, 0.65f, 0.52f, -0.11f)
        ];

        BuildSubdividedHatchCage(bodyMesh, matBodyBlack, stations, subdivisions: bodySubdiv);

        static float RearSurfaceZ(float x, float y)
        {
            float nx = Math.Clamp(x / 0.86f, -1f, 1f);
            float curveX = 0.095f * nx * nx;
            float slopeY = y > 1.02f ? (y - 1.02f) * 0.26f : 0f;
            float lowerTuck = y < 0.42f ? (0.42f - y) * 0.14f : 0f;
            return -1.885f + curveX + slopeY + lowerTuck;
        }

        // Upper rear roof spoiler + center high-mount LED slit + shark-fin antenna
        AddCurvedStrip(bodyMesh, matBodyBlack, xHalf: 0.63f, y0: 1.445f, y1: 1.505f, zOff0: -0.045f, zOff1: +0.025f, thickness: 0.12f, segs: curveSegs, RearSurfaceZ);
        AddCurvedStrip(bodyMesh, matTailLed, xHalf: 0.16f, y0: 1.456f, y1: 1.476f, zOff0: -0.048f, zOff1: -0.048f, thickness: 0.018f, segs: 8, RearSurfaceZ);

        if (detailTier >= 1)
        {
            var finCage = new SubdivisionQuadMesh();
            AddBoxToQuadCage(finCage, new Vector3(0f, 1.565f, -1.16f), new Vector3(0.055f, 0.075f, 0.20f));
            finCage.SubdivideCatmullClark(detailTier).EmitToMesh(bodyMesh, matTrimGloss);
        }

        // Curved smoked panoramic rear hatch window
        AddCurvedRearPanel(bodyMesh, matGlass, xHalfBot: 0.66f, xHalfTop: 0.56f, yBot: 1.045f, yTop: 1.435f, zBias: -0.016f, segs: curveSegs, RearSurfaceZ);

        // Side dark windows
        MeshHelpers.AddQuad(bodyMesh, matGlass,
            new(+0.855f, 1.03f, -1.46f), new(+0.855f, 1.00f, +0.76f),
            new(+0.695f, 1.49f, +0.26f), new(+0.695f, 1.49f, -1.38f),
            new(0, 0), new(1, 0), new(1, 1), new(0, 1), white);
        MeshHelpers.AddQuad(bodyMesh, matGlass,
            new(-0.855f, 1.00f, +0.76f), new(-0.855f, 1.03f, -1.46f),
            new(-0.695f, 1.49f, -1.38f), new(-0.695f, 1.49f, +0.26f),
            new(0, 0), new(1, 0), new(1, 1), new(0, 1), white);

        // Signature BYD Dolphin Mini curved wrap-around full-width LED lightbar
        AddCurvedStrip(bodyMesh, matTailHousing, xHalf: 0.81f, y0: 0.935f, y1: 1.045f, zOff0: -0.022f, zOff1: -0.022f, thickness: 0.055f, segs: curveSegs, RearSurfaceZ);
        AddCurvedStrip(bodyMesh, matTailLed, xHalf: 0.80f, y0: 1.002f, y1: 1.032f, zOff0: -0.032f, zOff1: -0.032f, thickness: 0.022f, segs: curveSegs, RearSurfaceZ);
        AddCurvedPartialStrip(bodyMesh, matTailLed, xStart: -0.80f, xEnd: -0.34f, y0: 0.950f, y1: 0.980f, zOff: -0.032f, thickness: 0.022f, segs: Math.Max(6, curveSegs / 2), RearSurfaceZ);
        AddCurvedPartialStrip(bodyMesh, matTailLed, xStart: +0.34f, xEnd: +0.80f, y0: 0.950f, y1: 0.980f, zOff: -0.032f, thickness: 0.022f, segs: Math.Max(6, curveSegs / 2), RearSurfaceZ);

        // Sleek satin-metallic rear trunk character accent & minimalist emblem bar (Mid & High tiers for crisp volume readability!)
        if (detailTier >= 1)
        {
            AddCurvedStrip(bodyMesh, matTrimSatin, xHalf: 0.14f, y0: 0.865f, y1: 0.885f, zOff0: -0.018f, zOff1: -0.018f, thickness: 0.015f, segs: 8, RearSurfaceZ);
        }
        if (detailTier >= 2)
        {
            // Subtle crisp brushed-metallic lower diffuser accent trim (High quality detail!)
            AddCurvedStrip(bodyMesh, matTrimSatin, xHalf: 0.50f, y0: 0.556f, y1: 0.572f, zOff0: -0.026f, zOff1: -0.026f, thickness: 0.016f, segs: 16, RearSurfaceZ);
        }

        // Sculpted curved matte-black trapezoid lower rear bumper diffuser
        AddCurvedRearPanel(bodyMesh, matBumperMatte, xHalfBot: 0.72f, xHalfTop: 0.50f, yBot: 0.25f, yTop: 0.56f, zBias: -0.022f, segs: curveSegs, RearSurfaceZ);

        // Clean centered license plate + low centered red rear fog/brake lamp
        float plateZ = RearSurfaceZ(0f, 0.44f) - 0.034f;
        MeshHelpers.AddBox(bodyMesh, matTrimGloss, new Vector3(0f, 0.44f, plateZ + 0.008f), new Vector3(0.42f, 0.155f, 0.018f), white);
        MeshHelpers.AddBox(bodyMesh, matPlate, new Vector3(0f, 0.436f, plateZ), new Vector3(0.38f, 0.130f, 0.014f), white);
        MeshHelpers.AddBox(bodyMesh, matPlateStripe, new Vector3(0f, 0.488f, plateZ - 0.003f), new Vector3(0.38f, 0.024f, 0.010f), white);
        AddCurvedStrip(bodyMesh, matTailLed, xHalf: 0.125f, y0: 0.285f, y1: 0.318f, zOff0: -0.036f, zOff1: -0.036f, thickness: 0.020f, segs: 8, RearSurfaceZ);

        // Diagonal red corner bumper reflectors (/   \)
        foreach (float side in new[] { -1f, +1f })
        {
            Vector3 pTop = new(side * 0.55f, 0.525f, RearSurfaceZ(side * 0.55f, 0.525f) - 0.030f);
            Vector3 pBot = new(side * 0.69f, 0.320f, RearSurfaceZ(side * 0.69f, 0.320f) - 0.030f);
            MeshHelpers.AddTubeSegment(bodyMesh, matTailAccent, pTop, pBot, 0.022f, detailTier >= 1 ? 8 : 5, white);
        }

        // Smooth subdivided gloss-black compact wing mirrors
        foreach (float side in new[] { -1f, +1f })
        {
            if (detailTier >= 1)
            {
                var mirrorCage = new SubdivisionQuadMesh();
                AddBoxToQuadCage(mirrorCage, new Vector3(side * 0.94f, 1.07f, +0.44f), new Vector3(0.22f, 0.11f, 0.15f));
                mirrorCage.SubdivideCatmullClark(detailTier).EmitToMesh(bodyMesh, matBodyBlack);
            }
            else
            {
                MeshHelpers.AddBox(bodyMesh, matBodyBlack, new Vector3(side * 0.94f, 1.07f, +0.44f), new Vector3(0.18f, 0.09f, 0.13f), white);
            }
            MeshHelpers.AddTubeSegment(bodyMesh, matTrimGloss,
                new Vector3(side * 0.84f, 1.04f, +0.46f),
                new Vector3(side * 0.91f, 1.065f, +0.44f), 0.024f, 6, white);
        }

        // Sleek front angular LED headlights (also illuminate oncoming traffic cars!)
        foreach (float side in new[] { -1f, +1f })
        {
            MeshHelpers.AddBox(bodyMesh, matHeadLed, new Vector3(side * 0.56f, 0.68f, +1.86f), new Vector3(0.36f, 0.068f, 0.055f), white);
        }

        scene.AddRigidMesh(bodyMesh, new NodeBuilder("HatchBody"));

        // Slightly wider planted rear stance (x = ±0.835, width = 0.235) so rear tires read firmly grounded!
        (string name, Vector3 pos, float width)[] wheels =
        [
            ("Wheel_FL", new Vector3(+0.81f, 0.31f, +1.18f), 0.215f),
            ("Wheel_FR", new Vector3(-0.81f, 0.31f, +1.18f), 0.215f),
            ("Wheel_RL", new Vector3(+0.835f, 0.31f, -1.14f), 0.235f),
            ("Wheel_RR", new Vector3(-0.835f, 0.31f, -1.14f), 0.235f)
        ];

        foreach (var w in wheels)
        {
            var wheelMesh = new Mesh($"{w.name}_Mesh");
            if (detailTier >= 1)
            {
                AddRoundedTireX(wheelMesh, matTire, radius: 0.31f, width: w.width, radialSegs: wheelSegs);
            }
            else
            {
                MeshHelpers.AddCylinderX(wheelMesh, matTire, Vector3.Zero, radius: 0.31f, width: w.width, segments: wheelSegs, white);
            }
            MeshHelpers.AddCylinderX(wheelMesh, matRimDark, Vector3.Zero, radius: 0.208f, width: w.width - 0.005f, segments: Math.Max(12, wheelSegs - 4), white);
            MeshHelpers.AddCylinderX(wheelMesh, matRimSilver, Vector3.Zero, radius: 0.055f, width: w.width + 0.008f, segments: 12, white);
            for (int s = 0; s < 5; s++)
            {
                float a = s * MathF.PI * 2f / 5f;
                Vector3 dir = new(0f, MathF.Cos(a), MathF.Sin(a));
                MeshHelpers.AddTubeSegment(wheelMesh, matRimSilver, dir * 0.045f, dir * 0.196f, 0.021f, detailTier >= 1 ? 8 : 5, white);
            }

            scene.AddRigidMesh(wheelMesh, new NodeBuilder(w.name).WithLocalTranslation(w.pos));
        }

        scene.ToGltf2().SaveGLB(outputPath);
    }

    private static void BuildSubdividedHatchCage(
        Mesh target,
        MaterialBuilder mat,
        (float z, float yBot, float yMid, float ySh, float yRoof, float wBot, float wMid, float wSh, float wRoof, float endCurve)[] stations,
        int subdivisions)
    {
        var cage = new SubdivisionQuadMesh();
        const int ringPts = 12; // Closed symmetric 12-point ring: allows clean 5-quad end caps with zero poles!
        int nSt = stations.Length;
        var idx = new int[nSt, ringPts];

        for (int s = 0; s < nSt; s++)
        {
            var st = stations[s];
            // Ordered counter-clockwise looking from -Z toward +Z? Let's trace:
            //  0: top-right-inner, 1: top-right-outer, 2: shoulder-right, 3: mid-right, 4: bot-right-outer, 5: bot-right-inner
            //  6: bot-left-inner,  7: bot-left-outer,  8: mid-left,       9: shoulder-left, 10: top-left-outer, 11: top-left-inner
            (float x, float y)[] profile =
            [
                (-st.wRoof * 0.42f, st.yRoof + 0.025f), // 0
                (-st.wRoof,         st.yRoof - 0.020f), // 1
                (-st.wSh,           st.ySh),            // 2
                (-st.wMid,          st.yMid),           // 3
                (-st.wBot,          st.yBot + 0.045f),  // 4
                (-st.wBot * 0.45f,  st.yBot),           // 5
                (+st.wBot * 0.45f,  st.yBot),           // 6
                (+st.wBot,          st.yBot + 0.045f),  // 7
                (+st.wMid,          st.yMid),           // 8
                (+st.wSh,           st.ySh),            // 9
                (+st.wRoof,         st.yRoof - 0.020f), // 10
                (+st.wRoof * 0.42f, st.yRoof + 0.025f)  // 11
            ];

            for (int r = 0; r < ringPts; r++)
            {
                float x = profile[r].x;
                float y = profile[r].y;
                float nx = x / MathF.Max(st.wMid, 0.1f);
                // Convex horizontal wrap at rear/front ends so the tailgate & bumper curve organically!
                float zCurved = st.z + st.endCurve * (nx * nx);
                idx[s, r] = cage.AddVertex(new Vector3(x, y, zCurved));
            }
        }

        // Longitudinal side/roof/underbody quads (strictly outward winding: verified with right-hand rule!)
        // At r=0->11 (top, +X direction) and s->s+1 (+Z direction):
        //   (s,0)->(s,11) is +X, (s,0)->(s+1,0) is +Z, Cross(+Z, +X) = +Y (OUTWARD UP!).
        // So quad (s, r), (s+1, r), (s+1, rn), (s, rn) has Cross(s+1-s, rn-r) -> let's check r=0, rn=1 (-X):
        //   b-a = (s+1,0)-(s,0) = +Z; c-a = (s+1,1)-(s,0) = -X + Z; Cross(+Z, -X) = -Y (INWARD!)
        // Therefore quad (s, r), (s, rn), (s+1, rn), (s+1, r) has:
        //   b-a = -X, c-a = -X + Z -> Cross(-X, +Z) = +Y (OUTWARD UP!)
        for (int s = 0; s < nSt - 1; s++)
        {
            for (int r = 0; r < ringPts; r++)
            {
                int rn = (r + 1) % ringPts;
                cage.AddQuad(idx[s, r], idx[s, rn], idx[s + 1, rn], idx[s + 1, r]);
            }
        }

        // Clean manifold 5-quad rear end cap (s = 0, normal = -Z):
        // Pairs right side (0..5) across to left side (11..6):
        //   Strip k (k = 0..4): (k, 11-k, 10-k, k+1) -> b-a = +X, c-a = +X - Y -> Cross(+X, -Y) = -Z (OUTWARD REAR!)
        for (int k = 0; k < 5; k++)
        {
            cage.AddQuad(idx[0, k], idx[0, 11 - k], idx[0, 10 - k], idx[0, k + 1]);
        }

        // Clean manifold 5-quad front end cap (s = nSt - 1, normal = +Z):
        int last = nSt - 1;
        for (int k = 0; k < 5; k++)
        {
            cage.AddQuad(idx[last, k], idx[last, k + 1], idx[last, 10 - k], idx[last, 11 - k]);
        }

        SubdivisionQuadMesh smooth = cage.SubdivideCatmullClark(subdivisions);
        smooth.EmitToMesh(target, mat, invertWinding: false);
    }

    private static void AddBoxToQuadCage(SubdivisionQuadMesh cage, Vector3 center, Vector3 size)
    {
        Vector3 h = size * 0.5f;
        int p000 = cage.AddVertex(center + new Vector3(-h.X, -h.Y, -h.Z));
        int p100 = cage.AddVertex(center + new Vector3(+h.X, -h.Y, -h.Z));
        int p110 = cage.AddVertex(center + new Vector3(+h.X, +h.Y, -h.Z));
        int p010 = cage.AddVertex(center + new Vector3(-h.X, +h.Y, -h.Z));
        int p001 = cage.AddVertex(center + new Vector3(-h.X, -h.Y, +h.Z));
        int p101 = cage.AddVertex(center + new Vector3(+h.X, -h.Y, +h.Z));
        int p111 = cage.AddVertex(center + new Vector3(+h.X, +h.Y, +h.Z));
        int p011 = cage.AddVertex(center + new Vector3(-h.X, +h.Y, +h.Z));

        cage.AddQuad(p001, p101, p111, p011); // +Z
        cage.AddQuad(p100, p000, p010, p110); // -Z
        cage.AddQuad(p101, p100, p110, p111); // +X
        cage.AddQuad(p000, p001, p011, p010); // -X
        cage.AddQuad(p011, p111, p110, p010); // +Y
        cage.AddQuad(p000, p100, p101, p001); // -Y
    }

    private static void AddCurvedRearPanel(
        Mesh mesh, MaterialBuilder mat,
        float xHalfBot, float xHalfTop, float yBot, float yTop, float zBias, int segs,
        Func<float, float, float> rearZ)
    {
        Vector4 white = Vector4.One;
        for (int i = 0; i < segs; i++)
        {
            float u0 = i / (float)segs;
            float u1 = (i + 1) / (float)segs;
            float xb0 = -xHalfBot + u0 * (2f * xHalfBot);
            float xb1 = -xHalfBot + u1 * (2f * xHalfBot);
            float xt0 = -xHalfTop + u0 * (2f * xHalfTop);
            float xt1 = -xHalfTop + u1 * (2f * xHalfTop);

            Vector3 b0 = new(xb0, yBot, rearZ(xb0, yBot) + zBias);
            Vector3 b1 = new(xb1, yBot, rearZ(xb1, yBot) + zBias);
            Vector3 t1 = new(xt1, yTop, rearZ(xt1, yTop) + zBias);
            Vector3 t0 = new(xt0, yTop, rearZ(xt0, yTop) + zBias);

            MeshHelpers.AddQuad(mesh, mat, b1, b0, t0, t1, new(u1, 0), new(u0, 0), new(u0, 1), new(u1, 1), white);
        }
    }

    private static void AddCurvedStrip(
        Mesh mesh, MaterialBuilder mat,
        float xHalf, float y0, float y1, float zOff0, float zOff1, float thickness, int segs,
        Func<float, float, float> rearZ)
    {
        AddCurvedPartialStrip(mesh, mat, -xHalf, +xHalf, y0, y1, (zOff0 + zOff1) * 0.5f, thickness, segs, rearZ);
    }

    private static void AddCurvedPartialStrip(
        Mesh mesh, MaterialBuilder mat,
        float xStart, float xEnd, float y0, float y1, float zOff, float thickness, int segs,
        Func<float, float, float> rearZ)
    {
        Vector4 white = Vector4.One;
        for (int i = 0; i < segs; i++)
        {
            float u0 = i / (float)segs;
            float u1 = (i + 1) / (float)segs;
            float x0 = xStart + u0 * (xEnd - xStart);
            float x1 = xStart + u1 * (xEnd - xStart);

            float zb0 = rearZ(x0, y0) + zOff;
            float zb1 = rearZ(x1, y0) + zOff;
            float zt0 = rearZ(x0, y1) + zOff;
            float zt1 = rearZ(x1, y1) + zOff;

            Vector3 fB0 = new(x0, y0, zb0);
            Vector3 fB1 = new(x1, y0, zb1);
            Vector3 fT1 = new(x1, y1, zt1);
            Vector3 fT0 = new(x0, y1, zt0);

            Vector3 rB0 = new(x0, y0, zb0 + thickness);
            Vector3 rB1 = new(x1, y0, zb1 + thickness);
            Vector3 rT1 = new(x1, y1, zt1 + thickness);
            Vector3 rT0 = new(x0, y1, zt0 + thickness);

            // Rear-facing visible face (-Z)
            MeshHelpers.AddQuad(mesh, mat, fB1, fB0, fT0, fT1, new(u1, 0), new(u0, 0), new(u0, 1), new(u1, 1), white);
            // Top & bottom beveled thickness faces
            MeshHelpers.AddQuad(mesh, mat, fT0, rT0, rT1, fT1, new(u0, 0), new(u0, 1), new(u1, 1), new(u1, 0), white);
            MeshHelpers.AddQuad(mesh, mat, rB0, fB0, fB1, rB1, new(u0, 0), new(u0, 1), new(u1, 1), new(u1, 0), white);

            if (i == 0)
            {
                MeshHelpers.AddQuad(mesh, mat, rB0, rT0, fT0, fB0, new(0, 0), new(0, 1), new(1, 1), new(1, 0), white);
            }
            if (i == segs - 1)
            {
                MeshHelpers.AddQuad(mesh, mat, fB1, fT1, rT1, rB1, new(0, 0), new(0, 1), new(1, 1), new(1, 0), white);
            }
        }
    }

    private static void AddRoundedTireX(Mesh mesh, MaterialBuilder mat, float radius, float width, int radialSegs)
    {
        // Smooth rounded-shoulder tire profile (5 rings across X width for realistic rounded tread corners!)
        float hw = width * 0.5f;
        (float x, float r)[] prof =
        [
            (-hw,         radius * 0.68f),
            (-hw,         radius * 0.91f),
            (-hw * 0.80f, radius),
            (+hw * 0.80f, radius),
            (+hw,         radius * 0.91f),
            (+hw,         radius * 0.68f)
        ];

        Vector4 white = Vector4.One;
        var prim = mesh.UsePrimitive(mat);
        for (int i = 0; i < radialSegs; i++)
        {
            float a0 = (i / (float)radialSegs) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)radialSegs) * MathF.PI * 2f;
            float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0);
            float c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);

            for (int k = 0; k < prof.Length - 1; k++)
            {
                Vector3 p00 = new(prof[k].x, c0 * prof[k].r, s0 * prof[k].r);
                Vector3 p10 = new(prof[k + 1].x, c0 * prof[k + 1].r, s0 * prof[k + 1].r);
                Vector3 p11 = new(prof[k + 1].x, c1 * prof[k + 1].r, s1 * prof[k + 1].r);
                Vector3 p01 = new(prof[k].x, c1 * prof[k].r, s1 * prof[k].r);

                Vector3 n0 = MeshHelpers.SafeNormal(new Vector3(prof[k].x * 0.4f, c0, s0));
                Vector3 n1 = MeshHelpers.SafeNormal(new Vector3(prof[k + 1].x * 0.4f, c1, s1));

                var v00 = new Vertex(new VertexPositionNormal(p00, n0), new VertexColor1Texture1(white, new Vector2(0, 0)));
                var v10 = new Vertex(new VertexPositionNormal(p10, n0), new VertexColor1Texture1(white, new Vector2(1, 0)));
                var v11 = new Vertex(new VertexPositionNormal(p11, n1), new VertexColor1Texture1(white, new Vector2(1, 1)));
                var v01 = new Vertex(new VertexPositionNormal(p01, n1), new VertexColor1Texture1(white, new Vector2(0, 1)));
                prim.AddTriangle(v00, v10, v11);
                prim.AddTriangle(v00, v11, v01);
            }
        }
    }

    private static void BuildHighwaySegment(string outputPath)
    {
        var scene = new SceneBuilder("MidnightExpresswayScene");

        // Linear-calibrated dark metallic materials + vibrant multi-color neon LEDs
        var matRoad = MeshHelpers.MakeMaterial("RoadSurface", Vector3.One, metallic: 0.08f, roughness: 0.12f);
        var matSteel = MeshHelpers.MakeMaterial("ExpresswaySteel", new Vector3(0.026f, 0.030f, 0.040f), metallic: 0.72f, roughness: 0.34f);
        // Textured dark matte charcoal concrete (uses barrier_albedo/normal/roughness.png -> zero purple plastic!)
        var matConcrete = MeshHelpers.MakeMaterial("BarrierConcrete", Vector3.One, metallic: 0.05f, roughness: 0.80f);
        var matCyanLed = MeshHelpers.MakeMaterial("EmissiveCyanLed", new Vector3(0.02f, 0.85f, 1.0f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(0.02f, 0.82f, 0.96f));
        var matBlueLed = MeshHelpers.MakeMaterial("EmissiveBlueLed", new Vector3(0.14f, 0.38f, 1.0f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(0.12f, 0.40f, 0.95f));
        var matVioletLed = MeshHelpers.MakeMaterial("EmissiveVioletLed", new Vector3(0.68f, 0.12f, 1.0f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(0.66f, 0.10f, 0.92f));
        var matLampCool = MeshHelpers.MakeMaterial("EmissiveLampCool", new Vector3(0.82f, 0.92f, 1.0f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(0.82f, 0.90f, 1.0f));
        var matAmberStud = MeshHelpers.MakeMaterial("EmissiveAmberStud", new Vector3(1.0f, 0.52f, 0.06f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(0.95f, 0.46f, 0.04f));
        // Refined sleek dark midnight-teal gantry sign boards (no loud mint-green blocks!)
        var matSignDark = MeshHelpers.MakeMaterial("EmissiveSignMidnight", new Vector3(0.012f, 0.085f, 0.115f), metallic: 0.20f, roughness: 0.35f, emissive: new Vector3(0.008f, 0.062f, 0.088f));
        var matSignBorder = MeshHelpers.MakeMaterial("EmissiveSignBorder", new Vector3(0.42f, 0.88f, 1.0f), metallic: 0f, roughness: 0.2f, emissive: new Vector3(0.28f, 0.72f, 0.88f));

        Vector4 white = Vector4.One;

        // 1. Rain-slicked black expressway deck (x = -8.5 .. +12.5, z = 0 .. 80)
        var roadMesh = new Mesh("RoadDeckMesh");
        MeshHelpers.AddQuad(
            roadMesh, matRoad,
            new(-8.5f, 0f, 0f),
            new(+12.5f, 0f, 0f),
            new(+12.5f, 0f, SegmentLength),
            new(-8.5f, 0f, SegmentLength),
            new(0f, 0f), new(1f, 0f), new(1f, 4f), new(0f, 4f),
            white, Vector3.UnitY);
        scene.AddRigidMesh(roadMesh, new NodeBuilder("RoadDeck"));

        // 2. Core expressway structure (beveled Jersey barriers, neon LED rails, smooth arched streetlights, cat's-eye studs)
        var propsMesh = new Mesh("HighwayPropsMesh");

        // Beveled concrete center median Jersey barrier along x = +2.0
        AddJerseyBarrier(propsMesh, matConcrete, centerX: +2.0f, baseHalfW: 0.56f, topHalfW: 0.24f, height: 0.82f);

        // Sleek, refined embedded LED strips along the beveled concrete median (thinner & more architectural!)
        MeshHelpers.AddBox(propsMesh, matCyanLed, new Vector3(+1.46f, 0.36f, SegmentLength * 0.5f), new Vector3(0.045f, 0.042f, SegmentLength), white);
        MeshHelpers.AddBox(propsMesh, matCyanLed, new Vector3(+2.54f, 0.36f, SegmentLength * 0.5f), new Vector3(0.045f, 0.042f, SegmentLength), white);

        // Beveled outer expressway Jersey barriers + tubular steel safety rails + refined thin LED rails
        foreach (float bx in new[] { -8.75f, +12.75f })
        {
            float inward = bx < 0 ? +1f : -1f;
            AddJerseyBarrier(propsMesh, matConcrete, centerX: bx, baseHalfW: 0.45f, topHalfW: 0.22f, height: 0.92f);
            MeshHelpers.AddBox(propsMesh, bx < 0 ? matBlueLed : matVioletLed,
                new Vector3(bx + inward * 0.34f, 0.45f, SegmentLength * 0.5f),
                new Vector3(0.045f, 0.045f, SegmentLength), white);
            // Sleek twin brushed-steel upper guardrails + vertical stanchions
            MeshHelpers.AddTubeSegment(propsMesh, matSteel,
                new Vector3(bx + inward * 0.14f, 1.18f, 0f),
                new Vector3(bx + inward * 0.14f, 1.18f, SegmentLength), 0.05f, 8, white);
            MeshHelpers.AddTubeSegment(propsMesh, matSteel,
                new Vector3(bx + inward * 0.14f, 1.46f, 0f),
                new Vector3(bx + inward * 0.14f, 1.46f, SegmentLength), 0.045f, 8, white);

            for (int p = 0; p < 16; p++)
            {
                float pz = p * 5f + 2.5f;
                MeshHelpers.AddCylinderY(propsMesh, matSteel, new Vector3(bx + inward * 0.14f, 0.88f, pz), 0.055f, 0.05f, 0.64f, 8, white);
            }
        }

        // Reflective cat's-eye road studs pulsing cleanly along lane boundaries every 8m
        for (int i = 0; i < 10; i++)
        {
            float sz = i * 8f + 4f;
            MeshHelpers.AddBox(propsMesh, matAmberStud, new Vector3(-4.75f, 0.018f, sz), new Vector3(0.11f, 0.025f, 0.16f), white);
            MeshHelpers.AddBox(propsMesh, matAmberStud, new Vector3(-1.65f, 0.018f, sz), new Vector3(0.11f, 0.025f, 0.16f), white);
            MeshHelpers.AddBox(propsMesh, matCyanLed, new Vector3(+1.15f, 0.018f, sz), new Vector3(0.10f, 0.024f, 0.15f), white);
            MeshHelpers.AddBox(propsMesh, matCyanLed, new Vector3(-7.85f, 0.018f, sz), new Vector3(0.10f, 0.024f, 0.15f), white);
        }

        // Smooth swept modern LED twin-arm highway streetlamps every 20m along center median
        for (int i = 0; i < 4; i++)
        {
            float lz = i * 20f + 10f;
            // Tapered smooth tubular mast (12 radial segments)
            MeshHelpers.AddCylinderY(propsMesh, matSteel, new Vector3(+2.0f, 0.78f, lz), 0.15f, 0.09f, 6.8f, 12, white);

            foreach (float side in new[] { -1f, +1f })
            {
                const int segs = 12;
                Vector3 prev = new(+2.0f, 7.45f, lz);
                for (int s = 1; s <= segs; s++)
                {
                    float u = s / (float)segs;
                    float xOff = side * MathF.Pow(u, 0.82f) * 3.15f;
                    float yOff = MathF.Sin(u * MathF.PI * 0.58f) * 1.65f;
                    Vector3 cur = new(+2.0f + xOff, 7.45f + yOff, lz);
                    MeshHelpers.AddTubeSegment(propsMesh, matSteel, prev, cur, 0.062f * (1f - u * 0.30f), 10, white);
                    prev = cur;
                }
                // Sleek aerodynamic luminaire housing + crisp glowing LED strip underneath
                MeshHelpers.AddBox(propsMesh, matSteel, prev + new Vector3(side * 0.20f, 0.03f, 0f), new Vector3(0.75f, 0.09f, 0.28f), white);
                MeshHelpers.AddBox(propsMesh, matLampCool, prev + new Vector3(side * 0.20f, -0.025f, 0f), new Vector3(0.64f, 0.045f, 0.20f), white);
            }
        }

        scene.AddRigidMesh(propsMesh, new NodeBuilder("HighwayProps"));

        // 3. Detailed architectural bridge arch + illuminated expressway gantry (separate node so High/Standard can showcase full richness)
        var detailMesh = new Mesh("HighwayArchAndGantryMesh");

        // Dramatic smooth parabolic architectural steel bridge arch spanning the highway at z = 24m (NFS / Tokyo Bay style!)
        {
            float az = 22f;
            const int archSegs = 28;
            float spanHalf = 12.6f;
            float archCenterX = 2.0f;
            float archPeakY = 13.8f;

            Vector3 prevOuter = Vector3.Zero, prevInner = Vector3.Zero;
            for (int s = 0; s <= archSegs; s++)
            {
                float u = s / (float)archSegs; // 0..1
                float ang = u * MathF.PI;
                float x = archCenterX - MathF.Cos(ang) * spanHalf;
                float y = MathF.Sin(ang) * archPeakY;
                Vector3 curOuter = new(x, y, az);
                Vector3 curInner = new(x, MathF.Max(0.4f, y - 0.52f), az);

                if (s > 0)
                {
                    MeshHelpers.AddTubeSegment(detailMesh, matSteel, prevOuter, curOuter, 0.34f, 10, white);
                    MeshHelpers.AddTubeSegment(detailMesh, matSteel, prevOuter + new Vector3(0, 0, 1.4f), curOuter + new Vector3(0, 0, 1.4f), 0.34f, 10, white);
                    // Glowing cyan LED light tube tracing the inner underside of the bridge arch!
                    MeshHelpers.AddTubeSegment(detailMesh, matCyanLed, prevInner, curInner, 0.065f, 8, white);
                    MeshHelpers.AddTubeSegment(detailMesh, matVioletLed, prevInner + new Vector3(0, 0, 1.4f), curInner + new Vector3(0, 0, 1.4f), 0.065f, 8, white);
                    // Cross-brace struts every 3 segments
                    if (s % 3 == 0)
                    {
                        MeshHelpers.AddTubeSegment(detailMesh, matSteel, curOuter, curOuter + new Vector3(0, 0, 1.4f), 0.14f, 8, white);
                    }
                }
                prevOuter = curOuter;
                prevInner = curInner;
            }
        }

        // Sleek illuminated overhead expressway truss gantry at z = 60m with glowing emerald-teal directional boards
        {
            float gz = 60f;
            // Twin tubular lattice upright piers
            foreach (float gx in new[] { -9.4f, +13.4f })
            {
                MeshHelpers.AddCylinderY(detailMesh, matSteel, new Vector3(gx, 0f, gz - 0.35f), 0.22f, 0.18f, 8.2f, 10, white);
                MeshHelpers.AddCylinderY(detailMesh, matSteel, new Vector3(gx, 0f, gz + 0.35f), 0.22f, 0.18f, 8.2f, 10, white);
            }

            // Horizontal truss chords
            MeshHelpers.AddTubeSegment(detailMesh, matSteel, new(-9.4f, 7.8f, gz - 0.35f), new(+13.4f, 7.8f, gz - 0.35f), 0.14f, 8, white);
            MeshHelpers.AddTubeSegment(detailMesh, matSteel, new(-9.4f, 7.8f, gz + 0.35f), new(+13.4f, 7.8f, gz + 0.35f), 0.14f, 8, white);
            MeshHelpers.AddTubeSegment(detailMesh, matSteel, new(-9.4f, 6.85f, gz - 0.35f), new(+13.4f, 6.85f, gz - 0.35f), 0.12f, 8, white);
            MeshHelpers.AddTubeSegment(detailMesh, matSteel, new(-9.4f, 6.85f, gz + 0.35f), new(+13.4f, 6.85f, gz + 0.35f), 0.12f, 8, white);

            // Diagonal truss bracing
            for (int k = 0; k < 14; k++)
            {
                float x0 = -9.4f + k * (22.8f / 14f);
                float x1 = -9.4f + (k + 1) * (22.8f / 14f);
                MeshHelpers.AddTubeSegment(detailMesh, matSteel, new(x0, 6.85f, gz - 0.35f), new(x1, 7.8f, gz - 0.35f), 0.055f, 6, white);
                MeshHelpers.AddTubeSegment(detailMesh, matSteel, new(x0, 7.8f, gz + 0.35f), new(x1, 6.85f, gz + 0.35f), 0.055f, 6, white);
            }

            // Two sleek dark midnight-teal expressway signs with crisp thin cyan borders (never blocking or competing with the Moon!)
            foreach (float sx in new[] { -3.2f, +7.2f })
            {
                MeshHelpers.AddBox(detailMesh, matSteel, new Vector3(sx, 7.35f, gz - 0.44f), new Vector3(5.6f, 1.48f, 0.12f), white);
                MeshHelpers.AddBox(detailMesh, matSignDark, new Vector3(sx, 7.35f, gz - 0.51f), new Vector3(5.32f, 1.24f, 0.03f), white);
                MeshHelpers.AddBox(detailMesh, matSignBorder, new Vector3(sx, 7.96f, gz - 0.54f), new Vector3(5.32f, 0.034f, 0.02f), white);
                MeshHelpers.AddBox(detailMesh, matSignBorder, new Vector3(sx, 6.74f, gz - 0.54f), new Vector3(5.32f, 0.034f, 0.02f), white);
                MeshHelpers.AddBox(detailMesh, matSignBorder, new Vector3(sx - 0.5f, 7.50f, gz - 0.54f), new Vector3(2.6f, 0.085f, 0.02f), white);
                MeshHelpers.AddBox(detailMesh, matSignBorder, new Vector3(sx - 0.9f, 7.18f, gz - 0.54f), new Vector3(1.8f, 0.065f, 0.02f), white);
                MeshHelpers.AddBox(detailMesh, matCyanLed, new Vector3(sx + 1.65f, 7.35f, gz - 0.54f), new Vector3(0.14f, 0.52f, 0.02f), white);
            }
        }

        scene.AddRigidMesh(detailMesh, new NodeBuilder("HighwayDetails"));
        scene.ToGltf2().SaveGLB(outputPath);
    }

    private static void BuildSkylineLeft(string outputPath)
    {
        var scene = new SceneBuilder("SkylineLeftScene");
        var matFacade = MeshHelpers.MakeMaterial("BuildingFacade", Vector3.One, metallic: 0.35f, roughness: 0.28f);
        var matObsidian = MeshHelpers.MakeMaterial("BuildingDark", new Vector3(0.018f, 0.022f, 0.034f), metallic: 0.60f, roughness: 0.28f);
        var matCyan = MeshHelpers.MakeMaterial("EmissiveCyanTrim", new Vector3(0.02f, 0.88f, 1.0f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(0.02f, 0.90f, 1.0f));
        var matBlue = MeshHelpers.MakeMaterial("EmissiveBlueTrim", new Vector3(0.14f, 0.44f, 1.0f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(0.14f, 0.46f, 1.0f));
        var matViolet = MeshHelpers.MakeMaterial("EmissiveVioletTrim", new Vector3(0.72f, 0.16f, 1.0f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(0.76f, 0.14f, 1.0f));
        var matRedBeacon = MeshHelpers.MakeMaterial("EmissiveBeaconRed", new Vector3(1.0f, 0.08f, 0.10f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(1.0f, 0.06f, 0.08f));

        var mesh = new Mesh("SkylineLeftMesh");
        Vector4 white = Vector4.One;

        // 1. Sleek smooth elliptical glass skyscraper with glowing electric-cyan vertical fin (x=+22, z=12)
        AddSmoothCylinderTower(mesh, matFacade, matObsidian, matCyan, matRedBeacon, new Vector3(+22.5f, 0f, 12f), rx: 4.8f, rz: 6.2f, height: 52f, segments: 24, neonSideX: -1, addVerticalFin: true);

        // 2. Stepped modern luxury setback tower with royal-blue architectural crown only (clean variety!)
        AddSteppedLuxuryTower(mesh, matFacade, matObsidian, matBlue, matRedBeacon, new Vector3(+24.0f, 0f, 34f), baseW: 11f, baseD: 11f, totalH: 64f, neonSideX: -1, addVerticalFins: false);

        // 3. Chamfered octagonal tower with electric-violet fin & crown
        AddSmoothCylinderTower(mesh, matFacade, matObsidian, matViolet, matRedBeacon, new Vector3(+21.8f, 0f, 56f), rx: 5.2f, rz: 5.2f, height: 46f, segments: 8, neonSideX: -1, addVerticalFin: true);

        // 4. Stepped glass tower with subtle cyan corner blades
        AddSteppedLuxuryTower(mesh, matFacade, matObsidian, matCyan, matRedBeacon, new Vector3(+23.5f, 0f, 74f), baseW: 9.5f, baseD: 10.5f, totalH: 56f, neonSideX: -1, addVerticalFins: true);

        // Background metropolitan depth silhouettes (no harsh vertical stripes -> clean deep atmospheric silhouettes!)
        AddSmoothCylinderTower(mesh, matFacade, matObsidian, matBlue, matRedBeacon, new Vector3(+40f, 0f, 6f), 6.5f, 6.5f, 78f, 20, -1, addVerticalFin: false);
        AddSteppedLuxuryTower(mesh, matFacade, matObsidian, matViolet, matRedBeacon, new Vector3(+48f, 0f, 26f), 13f, 13f, 88f, -1, addVerticalFins: false);
        AddSmoothCylinderTower(mesh, matFacade, matObsidian, matCyan, matRedBeacon, new Vector3(+42f, 0f, 48f), 7.0f, 5.5f, 72f, 20, -1, addVerticalFin: false);
        AddSteppedLuxuryTower(mesh, matFacade, matObsidian, matBlue, matRedBeacon, new Vector3(+50f, 0f, 68f), 12f, 14f, 82f, -1, addVerticalFins: false);

        scene.AddRigidMesh(mesh, new NodeBuilder("SkylineLeft"));
        scene.ToGltf2().SaveGLB(outputPath);
    }

    private static void BuildSkylineRight(string outputPath)
    {
        var scene = new SceneBuilder("SkylineRightScene");
        var matFacade = MeshHelpers.MakeMaterial("BuildingFacade", Vector3.One, metallic: 0.35f, roughness: 0.28f);
        var matObsidian = MeshHelpers.MakeMaterial("BuildingDark", new Vector3(0.018f, 0.022f, 0.034f), metallic: 0.60f, roughness: 0.28f);
        var matCyan = MeshHelpers.MakeMaterial("EmissiveCyanTrim", new Vector3(0.02f, 0.88f, 1.0f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(0.02f, 0.90f, 1.0f));
        var matBlue = MeshHelpers.MakeMaterial("EmissiveBlueTrim", new Vector3(0.14f, 0.44f, 1.0f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(0.14f, 0.46f, 1.0f));
        var matAmber = MeshHelpers.MakeMaterial("EmissiveAmberTrim", new Vector3(1.0f, 0.54f, 0.10f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(1.0f, 0.50f, 0.08f));
        var matRedBeacon = MeshHelpers.MakeMaterial("EmissiveBeaconRed", new Vector3(1.0f, 0.08f, 0.10f), metallic: 0f, roughness: 0.15f, emissive: new Vector3(1.0f, 0.06f, 0.08f));

        var mesh = new Mesh("SkylineRightMesh");

        // 1. Sleek stepped glass financial tower with vertical cyan light blade
        AddSteppedLuxuryTower(mesh, matFacade, matObsidian, matCyan, matRedBeacon, new Vector3(-18.5f, 0f, 14f), baseW: 10.5f, baseD: 10.5f, totalH: 58f, neonSideX: +1, addVerticalFins: true);

        // 2. Smooth 24-segment circular glass skyscraper with illuminated penthouse crown only
        AddSmoothCylinderTower(mesh, matFacade, matObsidian, matBlue, matRedBeacon, new Vector3(-19.2f, 0f, 36f), rx: 5.4f, rz: 5.4f, height: 66f, segments: 24, neonSideX: +1, addVerticalFin: false);

        // 3. Modern faceted amber-trimmed skyscraper
        AddSmoothCylinderTower(mesh, matFacade, matObsidian, matAmber, matRedBeacon, new Vector3(-17.8f, 0f, 56f), rx: 4.8f, rz: 6.4f, height: 48f, segments: 12, neonSideX: +1, addVerticalFin: true);

        // 4. Stepped sleek tower near segment boundary (crown only for clean organic rhythm)
        AddSteppedLuxuryTower(mesh, matFacade, matObsidian, matBlue, matRedBeacon, new Vector3(-19.0f, 0f, 74f), baseW: 9.8f, baseD: 10.2f, totalH: 54f, neonSideX: +1, addVerticalFins: false);

        // Background metropolitan depth silhouettes (deep atmospheric silhouettes)
        AddSmoothCylinderTower(mesh, matFacade, matObsidian, matCyan, matRedBeacon, new Vector3(-35f, 0f, 8f), 6.5f, 6.5f, 84f, 20, +1, addVerticalFin: false);
        AddSteppedLuxuryTower(mesh, matFacade, matObsidian, matAmber, matRedBeacon, new Vector3(-43f, 0f, 28f), 13f, 12f, 76f, +1, addVerticalFins: false);
        AddSmoothCylinderTower(mesh, matFacade, matObsidian, matBlue, matRedBeacon, new Vector3(-37f, 0f, 50f), 7.2f, 6.0f, 90f, 20, +1, addVerticalFin: false);
        AddSteppedLuxuryTower(mesh, matFacade, matObsidian, matCyan, matRedBeacon, new Vector3(-44f, 0f, 70f), 12f, 13f, 74f, +1, addVerticalFins: false);

        scene.AddRigidMesh(mesh, new NodeBuilder("SkylineRight"));
        scene.ToGltf2().SaveGLB(outputPath);
    }

    private static void AddJerseyBarrier(Mesh mesh, MaterialBuilder mat, float centerX, float baseHalfW, float topHalfW, float height)
    {
        // Smooth sloped 4-segment Jersey barrier profile along Z = 0..SegmentLength
        Vector4 white = Vector4.One;
        float midY = height * 0.34f;
        float midHalfW = baseHalfW * 0.62f;

        (float y0, float w0, float y1, float w1)[] tiers =
        [
            (0f, baseHalfW, midY, midHalfW),
            (midY, midHalfW, height, topHalfW)
        ];

        foreach (var t in tiers)
        {
            // Left (+X) slope
            MeshHelpers.AddQuad(mesh, mat,
                new(centerX + t.w0, t.y0, 0f), new(centerX + t.w0, t.y0, SegmentLength),
                new(centerX + t.w1, t.y1, SegmentLength), new(centerX + t.w1, t.y1, 0f),
                new(0, 0), new(8, 0), new(8, 1), new(0, 1), white);
            // Right (-X) slope
            MeshHelpers.AddQuad(mesh, mat,
                new(centerX - t.w0, t.y0, SegmentLength), new(centerX - t.w0, t.y0, 0f),
                new(centerX - t.w1, t.y1, 0f), new(centerX - t.w1, t.y1, SegmentLength),
                new(0, 0), new(8, 0), new(8, 1), new(0, 1), white);
        }

        // Top flat cap
        MeshHelpers.AddQuad(mesh, mat,
            new(centerX - topHalfW, height, 0f), new(centerX + topHalfW, height, 0f),
            new(centerX + topHalfW, height, SegmentLength), new(centerX - topHalfW, height, SegmentLength),
            new(0, 0), new(1, 0), new(1, 16), new(0, 16), white, Vector3.UnitY);
    }

    /// <summary>
    /// Smooth elliptical/circular skyscraper with interpolated smooth radial normals (no harsh flat faceting!),
    /// recessed dark crown, glowing horizontal penthouse ring, vertical neon blade, and red aviation spire beacon.
    /// </summary>
    private static void AddSmoothCylinderTower(
        Mesh mesh,
        MaterialBuilder matFacade,
        MaterialBuilder matDark,
        MaterialBuilder matNeon,
        MaterialBuilder matBeacon,
        Vector3 basePos,
        float rx,
        float rz,
        float height,
        int segments,
        int neonSideX,
        bool addVerticalFin = true)
    {
        Vector4 white = Vector4.One;
        var prim = mesh.UsePrimitive(matFacade);
        float perim = MathF.PI * (rx + rz);
        float uTiles = MathF.Max(1f, MathF.Round(perim * 0.08f));
        float vTiles = MathF.Max(1f, height * 0.065f);

        for (int i = 0; i < segments; i++)
        {
            float f0 = i / (float)segments;
            float f1 = (i + 1) / (float)segments;
            float a0 = f0 * MathF.PI * 2f;
            float a1 = f1 * MathF.PI * 2f;
            float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0);
            float c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);

            // True smooth radial normals for silky reflections!
            Vector3 n0 = Vector3.Normalize(new Vector3(c0 / rx, 0f, s0 / rz));
            Vector3 n1 = Vector3.Normalize(new Vector3(c1 / rx, 0f, s1 / rz));

            Vector3 b0 = basePos + new Vector3(c0 * rx, 0f, s0 * rz);
            Vector3 b1 = basePos + new Vector3(c1 * rx, 0f, s1 * rz);
            Vector3 t0 = basePos + new Vector3(c0 * rx * 0.94f, height, s0 * rz * 0.94f);
            Vector3 t1 = basePos + new Vector3(c1 * rx * 0.94f, height, s1 * rz * 0.94f);

            var vb0 = new Vertex(new VertexPositionNormal(b0, n0), new VertexColor1Texture1(white, new Vector2(f0 * uTiles, 0f)));
            var vb1 = new Vertex(new VertexPositionNormal(b1, n1), new VertexColor1Texture1(white, new Vector2(f1 * uTiles, 0f)));
            var vt1 = new Vertex(new VertexPositionNormal(t1, n1), new VertexColor1Texture1(white, new Vector2(f1 * uTiles, vTiles)));
            var vt0 = new Vertex(new VertexPositionNormal(t0, n0), new VertexColor1Texture1(white, new Vector2(f0 * uTiles, vTiles)));
            prim.AddTriangle(vb0, vb1, vt1);
            prim.AddTriangle(vb0, vt1, vt0);
        }

        // Architectural recessed dark crown + glowing horizontal penthouse neon band
        MeshHelpers.AddCylinderY(mesh, matDark, basePos + new Vector3(0f, height, 0f), rx * 0.92f, rx * 0.72f, 4.2f, Math.Min(segments, 16), white);
        MeshHelpers.AddCylinderY(mesh, matNeon, basePos + new Vector3(0f, height - 0.55f, 0f), rx * 0.96f, rx * 0.96f, 0.38f, Math.Min(segments, 16), white);

        if (addVerticalFin)
        {
            float finX = basePos.X + neonSideX * (rx * 0.97f);
            MeshHelpers.AddBox(mesh, matNeon, new Vector3(finX, height * 0.50f, basePos.Z), new Vector3(0.14f, height * 0.92f, 0.20f), white);
        }

        // Rooftop antenna spire + glowing red aviation warning beacon
        MeshHelpers.AddCylinderY(mesh, matDark, basePos + new Vector3(0f, height + 4.2f, 0f), 0.24f, 0.04f, 10.5f, 8, white);
        MeshHelpers.AddBox(mesh, matBeacon, basePos + new Vector3(0f, height + 14.8f, 0f), new Vector3(0.32f, 0.32f, 0.32f), white);
    }

    private static void AddSteppedLuxuryTower(
        Mesh mesh,
        MaterialBuilder matFacade,
        MaterialBuilder matDark,
        MaterialBuilder matNeon,
        MaterialBuilder matBeacon,
        Vector3 basePos,
        float baseW,
        float baseD,
        float totalH,
        int neonSideX,
        bool addVerticalFins = true)
    {
        Vector4 white = Vector4.One;
        float h1 = totalH * 0.52f;
        float h2 = totalH * 0.30f;
        float h3 = totalH * 0.18f;

        // Tier 1 (main tower body)
        MeshHelpers.AddBox(mesh, matFacade, basePos + new Vector3(0f, h1 * 0.5f, 0f), new Vector3(baseW, h1, baseD), white, 0.08f);
        // Illuminated setback neon ledge
        MeshHelpers.AddBox(mesh, matNeon, basePos + new Vector3(0f, h1 + 0.14f, 0f), new Vector3(baseW + 0.22f, 0.24f, baseD + 0.22f), white);

        // Tier 2 (recessed mid section)
        float w2 = baseW * 0.78f, d2 = baseD * 0.78f;
        MeshHelpers.AddBox(mesh, matFacade, basePos + new Vector3(0f, h1 + h2 * 0.5f, 0f), new Vector3(w2, h2, d2), white, 0.08f);
        MeshHelpers.AddBox(mesh, matNeon, basePos + new Vector3(0f, h1 + h2 + 0.12f, 0f), new Vector3(w2 + 0.18f, 0.22f, d2 + 0.18f), white);

        // Tier 3 (penthouse crown)
        float w3 = baseW * 0.54f, d3 = baseD * 0.54f;
        MeshHelpers.AddBox(mesh, matDark, basePos + new Vector3(0f, h1 + h2 + h3 * 0.5f, 0f), new Vector3(w3, h3, d3), white, 0.08f);

        if (addVerticalFins)
        {
            float edgeX = basePos.X + neonSideX * (baseW * 0.5f + 0.06f);
            MeshHelpers.AddBox(mesh, matNeon, new Vector3(edgeX, h1 * 0.5f, basePos.Z - baseD * 0.45f), new Vector3(0.12f, h1 * 0.96f, 0.14f), white);
            MeshHelpers.AddBox(mesh, matNeon, new Vector3(edgeX, h1 * 0.5f, basePos.Z + baseD * 0.45f), new Vector3(0.12f, h1 * 0.96f, 0.14f), white);
        }

        // Spire + red aviation beacon
        MeshHelpers.AddCylinderY(mesh, matDark, basePos + new Vector3(0f, totalH, 0f), 0.28f, 0.05f, 12f, 8, white);
        MeshHelpers.AddBox(mesh, matBeacon, basePos + new Vector3(0f, totalH + 12.1f, 0f), new Vector3(0.32f, 0.32f, 0.32f), white);
    }

    private static void InspectGlb(string path)
    {
        var model = ModelRoot.Load(path);
        Console.WriteLine($"=== INSPECT: {path} ===");
        Console.WriteLine($"Scenes: {model.LogicalScenes.Count}, Nodes: {model.LogicalNodes.Count}, Meshes: {model.LogicalMeshes.Count}, Materials: {model.LogicalMaterials.Count}, Images: {model.LogicalImages.Count}");
        Vector3 minAll = new(float.MaxValue), maxAll = new(float.MinValue);

        void Walk(Node n, Matrix4x4 parent, int depth)
        {
            Matrix4x4 w = n.LocalMatrix * parent;
            string indent = new(' ', depth * 2);
            if (n.Mesh is not null)
            {
                Vector3 mn = new(float.MaxValue), mx = new(float.MinValue);
                int vCount = 0;
                foreach (var p in n.Mesh.Primitives)
                {
                    var pos = p.GetVertexAccessor("POSITION")?.AsVector3Array();
                    if (pos is null) continue;
                    vCount += pos.Count;
                    foreach (var v in pos)
                    {
                        Vector3 tv = Vector3.Transform(v, w);
                        mn = Vector3.Min(mn, tv);
                        mx = Vector3.Max(mx, tv);
                        minAll = Vector3.Min(minAll, tv);
                        maxAll = Vector3.Max(maxAll, tv);
                    }
                }
                string mats = string.Join(", ", n.Mesh.Primitives.Select(p => p.Material?.Name ?? "null").Distinct());
                Console.WriteLine($"{indent}[Node] '{n.Name}' verts={vCount} mats=[{mats}] bbox=({mn.X:F2},{mn.Y:F2},{mn.Z:F2})..({mx.X:F2},{mx.Y:F2},{mx.Z:F2}) localT={n.LocalMatrix.Translation}");
            }
            else
            {
                Console.WriteLine($"{indent}[Group] '{n.Name}' localT={n.LocalMatrix.Translation}");
            }
            foreach (var c in n.VisualChildren) Walk(c, w, depth + 1);
        }

        var sc = model.DefaultScene ?? model.LogicalScenes[0];
        foreach (var rn in sc.VisualChildren) Walk(rn, Matrix4x4.Identity, 0);
        Console.WriteLine($"TOTAL BBOX: ({minAll.X:F3}, {minAll.Y:F3}, {minAll.Z:F3}) .. ({maxAll.X:F3}, {maxAll.Y:F3}, {maxAll.Z:F3})");
        Console.WriteLine($"SIZE: ({maxAll.X - minAll.X:F3}, {maxAll.Y - minAll.Y:F3}, {maxAll.Z - minAll.Z:F3})");
    }
}
