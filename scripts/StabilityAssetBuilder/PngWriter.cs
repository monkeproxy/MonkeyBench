using System.Buffers.Binary;
using System.IO.Compression;

namespace StabilityAssetBuilder;

internal static class PngWriter
{
    public static void SaveRgba(string path, int width, int height, byte[] rgba)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        using var ms = new MemoryStream();
        // PNG Signature
        ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        // IHDR
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(ms, "IHDR", ihdr);

        // Scanlines (filter type 1 = Sub for better compression)
        int stride = width * 4;
        byte[] raw = new byte[(stride + 1) * height];
        for (int y = 0; y < height; y++)
        {
            int dstRow = y * (stride + 1);
            int srcRow = y * stride;
            raw[dstRow] = 1; // Sub filter
            for (int x = 0; x < stride; x++)
            {
                byte cur = rgba[srcRow + x];
                byte left = x >= 4 ? rgba[srcRow + x - 4] : (byte)0;
                raw[dstRow + 1 + x] = (byte)(cur - left);
            }
        }

        byte[] compressed;
        using (var compMs = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compMs, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(raw, 0, raw.Length);
            }
            compressed = compMs.ToArray();
        }

        WriteChunk(ms, "IDAT", compressed);
        WriteChunk(ms, "IEND", []);

        File.WriteAllBytes(path, ms.ToArray());
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        s.Write(lenBytes);

        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        if (data.Length > 0)
        {
            s.Write(data);
        }

        uint crc = Crc32(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        s.Write(crcBytes);
    }

    private static uint Crc32(byte[] a, byte[] b)
    {
        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, a);
        crc = UpdateCrc(crc, b);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> buf)
    {
        for (int i = 0; i < buf.Length; i++)
        {
            crc ^= buf[i];
            for (int k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }
        return crc;
    }
}
