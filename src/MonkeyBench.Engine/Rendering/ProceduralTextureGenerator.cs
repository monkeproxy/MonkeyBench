using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace MonkeyBench.Engine.Rendering;

public sealed class PbrMaterialTextures : IDisposable
{
    public ID3D11Texture2D AlbedoTex { get; }
    public ID3D11ShaderResourceView AlbedoSrv { get; }
    public ID3D11Texture2D NormalTex { get; }
    public ID3D11ShaderResourceView NormalSrv { get; }
    public ID3D11Texture2D RoughnessTex { get; }
    public ID3D11ShaderResourceView RoughnessSrv { get; }

    public PbrMaterialTextures(
        ID3D11Texture2D albedoTex, ID3D11ShaderResourceView albedoSrv,
        ID3D11Texture2D normalTex, ID3D11ShaderResourceView normalSrv,
        ID3D11Texture2D roughnessTex, ID3D11ShaderResourceView roughnessSrv)
    {
        AlbedoTex = albedoTex;
        AlbedoSrv = albedoSrv;
        NormalTex = normalTex;
        NormalSrv = normalSrv;
        RoughnessTex = roughnessTex;
        RoughnessSrv = roughnessSrv;
    }

    public void Dispose()
    {
        RoughnessSrv.Dispose();
        RoughnessTex.Dispose();
        NormalSrv.Dispose();
        NormalTex.Dispose();
        AlbedoSrv.Dispose();
        AlbedoTex.Dispose();
    }
}

public enum ProceduralMaterialStyle
{
    AlpineNature,
    FoliageBark,
    WaterRipples,
    TacticalMetal,
    RunicStone
}

public static unsafe class ProceduralTextureGenerator
{
    public static PbrMaterialTextures CreateMaterial(
        ID3D11Device device,
        ID3D11DeviceContext context,
        int size,
        ProceduralMaterialStyle style,
        int seed)
    {
        size = Math.Clamp(size, 256, 2048);
        float[] height = new float[size * size];
        byte[] albedo = new byte[size * size * 4];
        byte[] rough = new byte[size * size * 4];
        byte[] normal = new byte[size * size * 4];

        Parallel.For(0, size, y =>
        {
            float v = y / (float)size;
            int row = y * size;
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size;
                float h = SampleProceduralHeight(u, v, style, seed);
                height[row + x] = h;

                ComputeAlbedoAndRoughness(u, v, h, style, out float r, out float g, out float b, out float ro);

                int p = (row + x) * 4;
                albedo[p + 0] = ToByte(r);
                albedo[p + 1] = ToByte(g);
                albedo[p + 2] = ToByte(b);
                albedo[p + 3] = 255;

                byte rb = ToByte(ro);
                rough[p + 0] = rb;
                rough[p + 1] = rb;
                rough[p + 2] = rb;
                rough[p + 3] = 255;
            }
        });

        float normalStrength = style switch
        {
            ProceduralMaterialStyle.WaterRipples => 3.2f,
            ProceduralMaterialStyle.TacticalMetal => 4.2f,
            ProceduralMaterialStyle.RunicStone => 4.8f,
            _ => 3.6f
        };

        // Tileable Sobel normal map generation
        Parallel.For(0, size, y =>
        {
            int ym = (y - 1 + size) % size;
            int yp = (y + 1) % size;
            int row = y * size;
            for (int x = 0; x < size; x++)
            {
                int xm = (x - 1 + size) % size;
                int xp = (x + 1) % size;

                float hL = height[row + xm];
                float hR = height[row + xp];
                float hD = height[ym * size + x];
                float hU = height[yp * size + x];

                float dx = (hL - hR) * normalStrength;
                float dy = (hD - hU) * normalStrength;
                float dz = 1.0f;
                float invLen = 1.0f / MathF.Sqrt(dx * dx + dy * dy + dz * dz);

                int p = (row + x) * 4;
                normal[p + 0] = ToByte(dx * invLen * 0.5f + 0.5f);
                normal[p + 1] = ToByte(dy * invLen * 0.5f + 0.5f);
                normal[p + 2] = ToByte(dz * invLen * 0.5f + 0.5f);
                normal[p + 3] = 255;
            }
        });

        (ID3D11Texture2D aTex, ID3D11ShaderResourceView aSrv) = CreateMipmappedTexture(device, context, size, albedo);
        (ID3D11Texture2D nTex, ID3D11ShaderResourceView nSrv) = CreateMipmappedTexture(device, context, size, normal);
        (ID3D11Texture2D rTex, ID3D11ShaderResourceView rSrv) = CreateMipmappedTexture(device, context, size, rough);

        return new PbrMaterialTextures(aTex, aSrv, nTex, nSrv, rTex, rSrv);
    }

    private static (ID3D11Texture2D, ID3D11ShaderResourceView) CreateMipmappedTexture(
        ID3D11Device device,
        ID3D11DeviceContext context,
        int size,
        byte[] rgbaData)
    {
        var desc = new Texture2DDescription
        {
            Width = (uint)size,
            Height = (uint)size,
            MipLevels = 0, // full mip chain for authentic VRAM footprint & 16x anisotropic filtering
            ArraySize = 1,
            Format = Format.R8G8B8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource | BindFlags.RenderTarget,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.GenerateMips
        };

        ID3D11Texture2D tex = device.CreateTexture2D(desc);
        fixed (byte* pData = rgbaData)
        {
            context.UpdateSubresource(tex, 0, null, (nint)pData, (uint)(size * 4), 0);
        }

        ID3D11ShaderResourceView srv = device.CreateShaderResourceView(tex, new ShaderResourceViewDescription
        {
            Format = Format.R8G8B8A8_UNorm,
            ViewDimension = ShaderResourceViewDimension.Texture2D,
            Texture2D = new Texture2DShaderResourceView { MostDetailedMip = 0, MipLevels = uint.MaxValue }
        });

        context.GenerateMips(srv);
        return (tex, srv);
    }

    private static float SampleProceduralHeight(float u, float v, ProceduralMaterialStyle style, int seed)
    {
        float f1 = TileableNoise(u, v, 8, seed);
        float f2 = TileableNoise(u, v, 16, seed + 17) * 0.5f;
        float f3 = TileableNoise(u, v, 32, seed + 53) * 0.25f;
        float f4 = TileableNoise(u, v, 64, seed + 97) * 0.125f;
        float fbm = (f1 + f2 + f3 + f4) / 1.875f;

        return style switch
        {
            ProceduralMaterialStyle.WaterRipples =>
                0.5f + 0.22f * MathF.Sin((u * 6f + fbm * 0.8f) * MathF.PI * 2f)
                     + 0.18f * MathF.Cos((v * 5f - u * 3f + f2) * MathF.PI * 2f)
                     + (fbm - 0.5f) * 0.35f,

            ProceduralMaterialStyle.TacticalMetal =>
                SampleBeveledPanels(u, v, 4f) * 0.65f + fbm * 0.25f + MathF.Sin(u * 128f * MathF.PI) * 0.04f,

            ProceduralMaterialStyle.RunicStone =>
                SampleBeveledPanels(u + f1 * 0.03f, v + f2 * 0.03f, 6f) * 0.52f + fbm * 0.48f,

            ProceduralMaterialStyle.FoliageBark =>
                0.35f * MathF.Sin((u * 18f + f1 * 0.6f) * MathF.PI * 2f) * 0.5f + fbm * 0.82f,

            _ => fbm // AlpineNature: organic rocky/grassy soil detail
        };
    }

    private static void ComputeAlbedoAndRoughness(
        float u, float v, float h, ProceduralMaterialStyle style,
        out float r, out float g, out float b, out float roughness)
    {
        switch (style)
        {
            case ProceduralMaterialStyle.TacticalMetal:
            {
                float seam = SampleBeveledPanels(u, v, 4f);
                float baseTone = 0.58f + h * 0.28f;
                r = baseTone * (0.88f + seam * 0.12f);
                g = baseTone * (0.92f + seam * 0.10f);
                b = baseTone * (1.00f + seam * 0.08f);
                roughness = seam < 0.25f ? 0.72f : (0.22f + (1f - h) * 0.26f);
                break;
            }

            case ProceduralMaterialStyle.RunicStone:
            {
                float tone = 0.52f + h * 0.42f;
                r = tone * 0.94f;
                g = tone * 0.92f;
                b = tone * 1.02f;
                roughness = 0.55f + (1f - h) * 0.35f;
                break;
            }

            case ProceduralMaterialStyle.WaterRipples:
            {
                r = 0.72f + h * 0.25f;
                g = 0.84f + h * 0.14f;
                b = 0.95f;
                roughness = 0.08f;
                break;
            }

            default:
            {
                float tone = 0.58f + h * 0.40f;
                r = tone;
                g = tone * 1.02f;
                b = tone * 0.96f;
                roughness = 0.62f + (1f - h) * 0.32f;
                break;
            }
        }
    }

    private static float SampleBeveledPanels(float u, float v, float count)
    {
        float fu = (u * count) % 1.0f;
        float fv = (v * count) % 1.0f;
        float du = MathF.Min(fu, 1.0f - fu);
        float dv = MathF.Min(fv, 1.0f - fv);
        float edge = MathF.Min(du, dv);
        return Math.Clamp(edge * 18.0f, 0.0f, 1.0f);
    }

    private static float TileableNoise(float u, float v, int period, int seed)
    {
        float x = u * period;
        float y = v * period;
        int x0 = (int)MathF.Floor(x);
        int y0 = (int)MathF.Floor(y);
        float fx = x - x0;
        float fy = y - y0;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);

        int ix0 = ((x0 % period) + period) % period;
        int ix1 = (ix0 + 1) % period;
        int iy0 = ((y0 % period) + period) % period;
        int iy1 = (iy0 + 1) % period;

        float n00 = Hash(ix0, iy0, seed);
        float n10 = Hash(ix1, iy0, seed);
        float n01 = Hash(ix0, iy1, seed);
        float n11 = Hash(ix1, iy1, seed);

        float nx0 = n00 + (n10 - n00) * fx;
        float nx1 = n01 + (n11 - n01) * fx;
        return nx0 + (nx1 - nx0) * fy;
    }

    private static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0x00FFFFFFu) / 16777215.0f;
        }
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)(v * 255.0f), 0, 255);
}
