using System.Numerics;

namespace StabilityAssetBuilder;

internal static class TextureGenerator
{
    public static void GenerateAll(string texturesDir)
    {
        Directory.CreateDirectory(texturesDir);
        GenerateRoadTextures(texturesDir, 1024);
        GenerateBuildingTextures(texturesDir, 1024);
        GenerateBarrierTextures(texturesDir, 512);
        GenerateCarPaintTextures(texturesDir, 512);
    }

    private static void GenerateRoadTextures(string dir, int size)
    {
        byte[] albedo = new byte[size * size * 4];
        byte[] normal = new byte[size * size * 4];
        byte[] rough = new byte[size * size * 4];
        float[] heights = new float[size * size];

        for (int y = 0; y < size; y++)
        {
            float v = y / (float)size;
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size;
                int idx = y * size + x;
                int p = idx * 4;

                float grain = FbmTile(u * 72f, v * 72f, 72, 3, 17);
                float fine = Hash2(x, y, 91);
                float puddleField = FbmTile(u * 4f, v * 4f, 4, 4, 211);
                float puddleDetail = FbmTile(u * 10f, v * 10f, 10, 3, 331);

                // Distinct organic rain puddles (kept slightly more restrained so dark wet tarmac dominates cleanly)
                float puddleRaw = puddleField * 0.72f + puddleDetail * 0.28f;
                float puddleMask = SmoothStep(0.56f, 0.63f, puddleRaw);

                float tireTrack =
                    MathF.Exp(-MathF.Pow((u - 0.252f) * 28f, 2f)) +
                    MathF.Exp(-MathF.Pow((u - 0.105f) * 28f, 2f)) +
                    MathF.Exp(-MathF.Pow((u - 0.395f) * 28f, 2f)) +
                    MathF.Exp(-MathF.Pow((u - 0.605f) * 28f, 2f)) +
                    MathF.Exp(-MathF.Pow((u - 0.748f) * 28f, 2f));

                // Deep refined charcoal-black wet tarmac (rich dark contrast beneath the black car!)
                float baseLum = 0.072f + grain * 0.028f + fine * 0.010f - tireTrack * 0.012f - puddleMask * 0.026f;
                float r = MathF.Max(0.026f, baseLum * 0.94f);
                float g = MathF.Max(0.029f, baseLum * 0.99f);
                float b = MathF.Max(0.036f, baseLum * 1.10f);

                float dampRough = 0.46f + (grain - 0.5f) * 0.16f - tireTrack * 0.06f;
                float finalRough = Lerp(dampRough, 0.06f, puddleMask);

                heights[idx] = (grain * 0.56f + fine * 0.24f) * (1f - puddleMask * 0.90f);

                // Crisp dashed white lane markings (2 dashes per 20m tile)
                float dashPhase = (v * 2.0f) % 1.0f;
                bool inDash = dashPhase > 0.14f && dashPhase < 0.48f;
                float whitePaint = 0f;
                if (inDash)
                {
                    whitePaint = MathF.Max(whitePaint, Stripe(u, 0.179f, 0.0042f));
                    whitePaint = MathF.Max(whitePaint, Stripe(u, 0.326f, 0.0042f));
                    whitePaint = MathF.Max(whitePaint, Stripe(u, 0.674f, 0.0042f));
                    whitePaint = MathF.Max(whitePaint, Stripe(u, 0.821f, 0.0042f));
                }

                whitePaint = MathF.Max(whitePaint, Stripe(u, 0.031f, 0.0042f));
                whitePaint = MathF.Max(whitePaint, Stripe(u, 0.969f, 0.0042f));

                if (whitePaint > 0.01f)
                {
                    r = Lerp(r, 0.84f, whitePaint);
                    g = Lerp(g, 0.88f, whitePaint);
                    b = Lerp(b, 0.94f, whitePaint);
                    finalRough = Lerp(finalRough, 0.38f, whitePaint);
                    puddleMask *= (1f - whitePaint * 0.78f);
                }

                // Subtle cool-cyan shoulder guide lines near median
                float innerLine = MathF.Max(Stripe(u, 0.460f, 0.0038f), Stripe(u, 0.540f, 0.0038f));
                if (innerLine > 0.01f)
                {
                    r = Lerp(r, 0.36f, innerLine);
                    g = Lerp(g, 0.76f, innerLine);
                    b = Lerp(b, 0.92f, innerLine);
                    finalRough = Lerp(finalRough, 0.34f, innerLine);
                    puddleMask *= (1f - innerLine * 0.75f);
                }

                if (u > 0.476f && u < 0.524f)
                {
                    r = 0.055f + grain * 0.018f;
                    g = 0.058f + grain * 0.018f;
                    b = 0.068f + grain * 0.020f;
                    finalRough = 0.72f;
                    puddleMask = 0f;
                }

                albedo[p + 0] = ToByte(r);
                albedo[p + 1] = ToByte(g);
                albedo[p + 2] = ToByte(b);
                albedo[p + 3] = 255;

                rough[p + 0] = ToByte(Math.Clamp(finalRough, 0.04f, 0.95f));
                rough[p + 1] = ToByte(Math.Clamp(puddleMask, 0.0f, 1.0f));
                rough[p + 2] = ToByte(Math.Clamp(grain, 0.0f, 1.0f));
                rough[p + 3] = 255;
            }
        }

        BuildNormalFromHeight(heights, size, strength: 1.80f, normal);

        PngWriter.SaveRgba(Path.Combine(dir, "road_albedo.png"), size, size, albedo);
        PngWriter.SaveRgba(Path.Combine(dir, "road_normal.png"), size, size, normal);
        PngWriter.SaveRgba(Path.Combine(dir, "road_roughness.png"), size, size, rough);
    }

    /// <summary>
    /// Cinema-grade cohesive metropolitan skyscraper facade:
    /// Groups illuminated windows into realistic horizontal office suites (not random rainbow confetti!),
    /// using a mature cool-white / ice-blue + warm golden-amber contrast palette.
    /// </summary>
    private static void GenerateBuildingTextures(string dir, int size)
    {
        byte[] albedo = new byte[size * size * 4];
        byte[] normal = new byte[size * size * 4];
        byte[] rough = new byte[size * size * 4];
        float[] heights = new float[size * size];

        const int cols = 16;
        const int rows = 32;

        for (int y = 0; y < size; y++)
        {
            float v = y / (float)size;
            int row = Math.Min(rows - 1, (int)(v * rows));
            float fy = (v * rows) - row;

            // Group offices horizontally per floor (some floors dark, some suites warmly/coolly lit)
            float floorActive = Hash2(row, 19, 821);
            bool isMechanicalFloor = (row % 9 == 4);

            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size;
                int col = Math.Min(cols - 1, (int)(u * cols));
                float fx = (u * cols) - col;

                int idx = y * size + x;
                int p = idx * 4;

                bool inWindow = !isMechanicalFloor && fx > 0.11f && fx < 0.89f && fy > 0.24f && fy < 0.78f;

                // Deep architectural obsidian-slate cladding with crisp horizontal spandrel bands
                float spandrelShade = isMechanicalFloor ? 0.72f : 1.0f;
                float r = 0.032f * spandrelShade;
                float g = 0.038f * spandrelShade;
                float b = 0.056f * spandrelShade;
                float roughness = 0.56f;
                float h = 0.74f;

                if (inWindow)
                {
                    int suiteId = col / 4; // 4-window wide office suites!
                    float suiteSeed = Hash2(suiteId + row * 7, row, 523);
                    float cellVar = Hash2(col, row, 733);
                    roughness = 0.14f;
                    h = 0.22f;

                    // Soft vertical interior ceiling-to-floor falloff inside each office bay
                    float bayGrad = 0.68f + 0.32f * (1f - fy);
                    float blindAccent = 0.92f + 0.08f * MathF.Sin(fy * MathF.PI * 4f);

                    bool suiteLit = (floorActive > 0.52f && suiteSeed > 0.62f && cellVar > 0.16f)
                                    || (floorActive > 0.82f && cellVar > 0.32f);

                    if (suiteLit)
                    {
                        // Cohesive suite color: entire office suite shares one realistic light temperature!
                        float suiteTone = Hash2(suiteId * 13 + 3, row * 5 + 1, 409);
                        float br = bayGrad * blindAccent * (0.76f + 0.24f * cellVar);

                        if (suiteTone < 0.54f)
                        {
                            // Crisp cool-white / pale ice-blue modern corporate office
                            r = 0.74f * br; g = 0.85f * br; b = 1.00f * br;
                        }
                        else if (suiteTone < 0.86f)
                        {
                            // Warm golden-amber cinematic interior glow (classic blue/orange movie contrast!)
                            r = 1.00f * br; g = 0.76f * br; b = 0.42f * br;
                        }
                        else
                        {
                            // Subtle architectural soft-cyan tech floor
                            r = 0.28f * br; g = 0.82f * br; b = 0.98f * br;
                        }
                        roughness = 0.09f;
                    }
                    else
                    {
                        // Clean dark midnight reflective glass
                        r = 0.018f;
                        g = 0.025f;
                        b = 0.044f;
                    }
                }

                albedo[p + 0] = ToByte(r);
                albedo[p + 1] = ToByte(g);
                albedo[p + 2] = ToByte(b);
                albedo[p + 3] = 255;

                byte rb = ToByte(roughness);
                rough[p + 0] = rb;
                rough[p + 1] = rb;
                rough[p + 2] = rb;
                rough[p + 3] = 255;

                heights[idx] = h;
            }
        }

        BuildNormalFromHeight(heights, size, strength: 1.9f, normal);

        PngWriter.SaveRgba(Path.Combine(dir, "building_albedo.png"), size, size, albedo);
        PngWriter.SaveRgba(Path.Combine(dir, "building_normal.png"), size, size, normal);
        PngWriter.SaveRgba(Path.Combine(dir, "building_roughness.png"), size, size, rough);
    }

    /// <summary>
    /// Matte dark charcoal concrete with realistic vertical precast expansion joints for highway Jersey barriers.
    /// Eliminates any flat plastic/lavender look!
    /// </summary>
    private static void GenerateBarrierTextures(string dir, int size)
    {
        byte[] albedo = new byte[size * size * 4];
        byte[] normal = new byte[size * size * 4];
        byte[] rough = new byte[size * size * 4];
        float[] heights = new float[size * size];

        for (int y = 0; y < size; y++)
        {
            float v = y / (float)size;
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size;
                int idx = y * size + x;
                int p = idx * 4;

                float concrete = FbmTile(u * 24f, v * 12f, 24, 3, 607);
                float grit = Hash2(x, y, 313) * 0.14f;

                // Vertical precast concrete barrier joints every 0.25 U (~2.5m along highway)
                float jointPhase = (u * 4.0f) % 1.0f;
                float jointDist = MathF.Min(jointPhase, 1.0f - jointPhase);
                float jointGroove = 1.0f - SmoothStep(0.008f, 0.022f, jointDist);

                // Subtle grime darkening near road base (low v)
                float grime = SmoothStep(0.0f, 0.35f, v);

                float lum = (0.068f + concrete * 0.032f + grit * 0.015f) * (0.72f + 0.28f * grime) * (1.0f - jointGroove * 0.55f);
                albedo[p + 0] = ToByte(lum * 0.96f);
                albedo[p + 1] = ToByte(lum * 0.98f);
                albedo[p + 2] = ToByte(lum * 1.05f);
                albedo[p + 3] = 255;

                byte rb = ToByte(Math.Clamp(0.76f + (1f - concrete) * 0.14f, 0.65f, 0.94f));
                rough[p + 0] = rb;
                rough[p + 1] = rb;
                rough[p + 2] = rb;
                rough[p + 3] = 255;

                heights[idx] = concrete * 0.45f + grit * 0.2f - jointGroove * 0.85f;
            }
        }

        BuildNormalFromHeight(heights, size, strength: 2.1f, normal);

        PngWriter.SaveRgba(Path.Combine(dir, "barrier_albedo.png"), size, size, albedo);
        PngWriter.SaveRgba(Path.Combine(dir, "barrier_normal.png"), size, size, normal);
        PngWriter.SaveRgba(Path.Combine(dir, "barrier_roughness.png"), size, size, rough);
    }

    /// <summary>
    /// Subtle automotive pearl-obsidian metallic flake normal & micro-roughness map (used on CarBodyBlack in High quality!).
    /// </summary>
    private static void GenerateCarPaintTextures(string dir, int size)
    {
        byte[] albedo = new byte[size * size * 4];
        byte[] normal = new byte[size * size * 4];
        byte[] rough = new byte[size * size * 4];
        float[] heights = new float[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int idx = y * size + x;
                int p = idx * 4;

                // Fine micro-metallic paint flake sparkle
                float flake = Hash2(x, y, 887);
                float clearSmooth = 0.95f + 0.05f * flake;

                albedo[p + 0] = ToByte(clearSmooth * 0.96f);
                albedo[p + 1] = ToByte(clearSmooth * 0.98f);
                albedo[p + 2] = ToByte(clearSmooth * 1.00f);
                albedo[p + 3] = 255;

                // Very sleek glossy clearcoat roughness (0.11..0.18)
                byte rb = ToByte(0.11f + flake * 0.07f);
                rough[p + 0] = rb;
                rough[p + 1] = rb;
                rough[p + 2] = rb;
                rough[p + 3] = 255;

                heights[idx] = flake * 0.35f;
            }
        }

        BuildNormalFromHeight(heights, size, strength: 0.32f, normal);

        PngWriter.SaveRgba(Path.Combine(dir, "car_paint_albedo.png"), size, size, albedo);
        PngWriter.SaveRgba(Path.Combine(dir, "car_paint_normal.png"), size, size, normal);
        PngWriter.SaveRgba(Path.Combine(dir, "car_paint_roughness.png"), size, size, rough);
    }

    private static void BuildNormalFromHeight(float[] heights, int size, float strength, byte[] normalOut)
    {
        for (int y = 0; y < size; y++)
        {
            int ym = (y - 1 + size) % size;
            int yp = (y + 1) % size;
            for (int x = 0; x < size; x++)
            {
                int xm = (x - 1 + size) % size;
                int xp = (x + 1) % size;

                float dx = (heights[y * size + xp] - heights[y * size + xm]) * strength;
                float dy = (heights[yp * size + x] - heights[ym * size + x]) * strength;
                Vector3 n = Vector3.Normalize(new Vector3(-dx, -dy, 1.0f));
                int p = (y * size + x) * 4;
                normalOut[p + 0] = ToByte(n.X * 0.5f + 0.5f);
                normalOut[p + 1] = ToByte(n.Y * 0.5f + 0.5f);
                normalOut[p + 2] = ToByte(n.Z * 0.5f + 0.5f);
                normalOut[p + 3] = 255;
            }
        }
    }

    private static float Stripe(float u, float center, float halfWidth)
    {
        float d = MathF.Abs(u - center);
        return 1f - SmoothStep(halfWidth * 0.65f, halfWidth * 1.10f, d);
    }

    private static float FbmTile(float x, float y, int period, int octaves, int seed)
    {
        float sum = 0f;
        float amp = 0.5f;
        float norm = 0f;
        int p = period;
        for (int i = 0; i < octaves; i++)
        {
            sum += ValueNoiseTile(x, y, p, seed + i * 37) * amp;
            norm += amp;
            x *= 2f;
            y *= 2f;
            p *= 2;
            amp *= 0.5f;
        }
        return sum / MathF.Max(norm, 1e-4f);
    }

    private static float ValueNoiseTile(float x, float y, int period, int seed)
    {
        int x0 = ((int)MathF.Floor(x) % period + period) % period;
        int y0 = ((int)MathF.Floor(y) % period + period) % period;
        int x1 = (x0 + 1) % period;
        int y1 = (y0 + 1) % period;

        float tx = x - MathF.Floor(x);
        float ty = y - MathF.Floor(y);
        tx = tx * tx * (3f - 2f * tx);
        ty = ty * ty * (3f - 2f * ty);

        float c00 = Hash2(x0, y0, seed);
        float c10 = Hash2(x1, y0, seed);
        float c01 = Hash2(x0, y1, seed);
        float c11 = Hash2(x1, y1, seed);

        return Lerp(Lerp(c00, c10, tx), Lerp(c01, c11, tx), ty);
    }

    private static float Hash2(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0x00FFFFFFu) / (float)0x01000000u;
        }
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float SmoothStep(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}
