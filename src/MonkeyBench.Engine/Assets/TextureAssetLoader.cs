using MonkeyBench.Engine.Rendering;
using StbImageSharp;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace MonkeyBench.Engine.Assets;

public static unsafe class TextureAssetLoader
{
    public static PbrMaterialTextures LoadPbrMaterial(
        ID3D11Device device,
        ID3D11DeviceContext context,
        string? albedoPath,
        string? normalPath,
        string? roughnessPath,
        int maxDimension)
    {
        (ID3D11Texture2D aTex, ID3D11ShaderResourceView aSrv) = LoadTextureOrSolid(
            device, context, albedoPath, maxDimension, fallbackR: 255, fallbackG: 255, fallbackB: 255);

        (ID3D11Texture2D nTex, ID3D11ShaderResourceView nSrv) = LoadTextureOrSolid(
            device, context, normalPath, maxDimension, fallbackR: 128, fallbackG: 128, fallbackB: 255);

        (ID3D11Texture2D rTex, ID3D11ShaderResourceView rSrv) = LoadTextureOrSolid(
            device, context, roughnessPath, maxDimension, fallbackR: 128, fallbackG: 128, fallbackB: 128);

        return new PbrMaterialTextures(aTex, aSrv, nTex, nSrv, rTex, rSrv);
    }

    public static PbrMaterialTextures LoadPbrMaterialFromMemory(
        ID3D11Device device,
        ID3D11DeviceContext context,
        ReadOnlySpan<byte> albedoBytes,
        ReadOnlySpan<byte> normalBytes,
        ReadOnlySpan<byte> metallicRoughnessBytes,
        float defaultRoughness,
        int maxDimension)
    {
        byte defaultRoughByte = (byte)Math.Clamp((int)MathF.Round(defaultRoughness * 255f), 8, 245);

        (ID3D11Texture2D aTex, ID3D11ShaderResourceView aSrv) = DecodeMemoryOrSolid(
            device, context, albedoBytes, maxDimension, 255, 255, 255, extractGreenToAll: false);

        (ID3D11Texture2D nTex, ID3D11ShaderResourceView nSrv) = DecodeMemoryOrSolid(
            device, context, normalBytes, maxDimension, 128, 128, 255, extractGreenToAll: false);

        // In glTF 2.0, roughness lives in the GREEN channel of MetallicRoughnessTexture
        (ID3D11Texture2D rTex, ID3D11ShaderResourceView rSrv) = DecodeMemoryOrSolid(
            device, context, metallicRoughnessBytes, maxDimension, defaultRoughByte, defaultRoughByte, defaultRoughByte, extractGreenToAll: true);

        return new PbrMaterialTextures(aTex, aSrv, nTex, nSrv, rTex, rSrv);
    }

    public static PbrMaterialTextures CreateSolidMaterial(
        ID3D11Device device,
        ID3D11DeviceContext context,
        byte albedoR, byte albedoG, byte albedoB,
        byte roughnessByte = 128)
    {
        (ID3D11Texture2D aTex, ID3D11ShaderResourceView aSrv) = CreateMipmappedTexture(
            device, context, 1, 1, [albedoR, albedoG, albedoB, 255]);
        (ID3D11Texture2D nTex, ID3D11ShaderResourceView nSrv) = CreateMipmappedTexture(
            device, context, 1, 1, [128, 128, 255, 255]);
        (ID3D11Texture2D rTex, ID3D11ShaderResourceView rSrv) = CreateMipmappedTexture(
            device, context, 1, 1, [roughnessByte, roughnessByte, roughnessByte, 255]);

        return new PbrMaterialTextures(aTex, aSrv, nTex, nSrv, rTex, rSrv);
    }

    private static (ID3D11Texture2D, ID3D11ShaderResourceView) LoadTextureOrSolid(
        ID3D11Device device,
        ID3D11DeviceContext context,
        string? path,
        int maxDimension,
        byte fallbackR,
        byte fallbackG,
        byte fallbackB)
    {
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            byte[] fileBytes = File.ReadAllBytes(path);
            return DecodeMemoryOrSolid(device, context, fileBytes, maxDimension, fallbackR, fallbackG, fallbackB, extractGreenToAll: false);
        }

        return CreateMipmappedTexture(device, context, 1, 1, [fallbackR, fallbackG, fallbackB, 255]);
    }

    private static (ID3D11Texture2D, ID3D11ShaderResourceView) DecodeMemoryOrSolid(
        ID3D11Device device,
        ID3D11DeviceContext context,
        ReadOnlySpan<byte> imageBytes,
        int maxDimension,
        byte fallbackR,
        byte fallbackG,
        byte fallbackB,
        bool extractGreenToAll)
    {
        if (!imageBytes.IsEmpty)
        {
            ImageResult img = ImageResult.FromMemory(imageBytes.ToArray(), ColorComponents.RedGreenBlueAlpha);
            byte[] data = img.Data;
            int width = img.Width;
            int height = img.Height;

            if (extractGreenToAll)
            {
                for (int i = 0; i < data.Length; i += 4)
                {
                    byte g = data[i + 1];
                    data[i + 0] = g;
                    data[i + 1] = g;
                    data[i + 2] = g;
                    data[i + 3] = 255;
                }
            }

            if (maxDimension > 0 && (width > maxDimension || height > maxDimension))
            {
                (data, width, height) = DownscaleBox(data, width, height, maxDimension);
            }

            return CreateMipmappedTexture(device, context, width, height, data);
        }

        return CreateMipmappedTexture(device, context, 1, 1, [fallbackR, fallbackG, fallbackB, 255]);
    }

    private static (byte[] data, int width, int height) DownscaleBox(byte[] src, int srcW, int srcH, int maxDim)
    {
        float ratio = MathF.Min(maxDim / (float)srcW, maxDim / (float)srcH);
        int dstW = Math.Max(1, (int)MathF.Round(srcW * ratio));
        int dstH = Math.Max(1, (int)MathF.Round(srcH * ratio));
        byte[] dst = new byte[dstW * dstH * 4];

        float scaleX = srcW / (float)dstW;
        float scaleY = srcH / (float)dstH;

        for (int y = 0; y < dstH; y++)
        {
            int sy0 = Math.Clamp((int)(y * scaleY), 0, srcH - 1);
            int sy1 = Math.Clamp((int)((y + 1) * scaleY), sy0 + 1, srcH);

            for (int x = 0; x < dstW; x++)
            {
                int sx0 = Math.Clamp((int)(x * scaleX), 0, srcW - 1);
                int sx1 = Math.Clamp((int)((x + 1) * scaleX), sx0 + 1, srcW);

                int sumR = 0, sumG = 0, sumB = 0, sumA = 0, count = 0;
                for (int sy = sy0; sy < sy1; sy++)
                {
                    int row = sy * srcW;
                    for (int sx = sx0; sx < sx1; sx++)
                    {
                        int sp = (row + sx) * 4;
                        sumR += src[sp + 0];
                        sumG += src[sp + 1];
                        sumB += src[sp + 2];
                        sumA += src[sp + 3];
                        count++;
                    }
                }

                int dp = (y * dstW + x) * 4;
                dst[dp + 0] = (byte)(sumR / count);
                dst[dp + 1] = (byte)(sumG / count);
                dst[dp + 2] = (byte)(sumB / count);
                dst[dp + 3] = (byte)(sumA / count);
            }
        }

        return (dst, dstW, dstH);
    }

    private static (ID3D11Texture2D, ID3D11ShaderResourceView) CreateMipmappedTexture(
        ID3D11Device device,
        ID3D11DeviceContext context,
        int width,
        int height,
        byte[] rgbaData)
    {
        bool generateMips = width > 1 || height > 1;
        var desc = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = generateMips ? 0u : 1u,
            ArraySize = 1,
            Format = Format.R8G8B8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = generateMips
                ? (BindFlags.ShaderResource | BindFlags.RenderTarget)
                : BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = generateMips ? ResourceOptionFlags.GenerateMips : ResourceOptionFlags.None
        };

        ID3D11Texture2D tex = device.CreateTexture2D(desc);
        fixed (byte* pData = rgbaData)
        {
            context.UpdateSubresource(tex, 0, null, (nint)pData, (uint)(width * 4), 0);
        }

        ID3D11ShaderResourceView srv = device.CreateShaderResourceView(tex, new ShaderResourceViewDescription
        {
            Format = Format.R8G8B8A8_UNorm,
            ViewDimension = ShaderResourceViewDimension.Texture2D,
            Texture2D = new Texture2DShaderResourceView
            {
                MostDetailedMip = 0,
                MipLevels = generateMips ? uint.MaxValue : 1u
            }
        });

        if (generateMips)
        {
            context.GenerateMips(srv);
        }

        return (tex, srv);
    }
}
