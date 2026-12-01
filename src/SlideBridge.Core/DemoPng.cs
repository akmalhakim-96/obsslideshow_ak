using System.IO.Compression;

namespace SlideBridge.Core;

/// <summary>Tiny dependency-free PNG writer: coloured slide with its number drawn in a blocky font.</summary>
internal static class DemoPng
{
    static readonly (byte r, byte g, byte b)[] Colors =
    {
        (31, 75, 216), (15, 157, 119), (226, 86, 59), (243, 167, 18),
        (40, 48, 72), (123, 47, 247), (0, 131, 176), (86, 171, 47),
    };

    // 3x5 digit glyphs, rows top to bottom, 3 bits each.
    static readonly int[][] Digits =
    {
        new[] {7,5,5,5,7}, new[] {2,6,2,2,7}, new[] {7,1,7,4,7}, new[] {7,1,7,1,7}, new[] {5,5,7,1,1},
        new[] {7,4,7,1,7}, new[] {7,4,7,5,7}, new[] {7,1,1,1,1}, new[] {7,5,7,5,7}, new[] {7,5,7,1,7},
    };

    /// <param name="colorIndex">picks the background colour (1-based); <paramref name="label"/> is the number drawn.</param>
    public static byte[] Slide(int colorIndex, int width, int height, int? label = null)
    {
        var (r, g, b) = Colors[(colorIndex - 1) % Colors.Length];
        var text = (label ?? colorIndex).ToString();
        int scale = Math.Max(1, height / 9);
        int textW = (text.Length * 4 - 1) * scale, textH = 5 * scale;
        int ox = (width - textW) / 2, oy = (height - textH) / 2;

        var raw = new byte[(width * 3 + 1) * height];
        for (int y = 0; y < height; y++)
        {
            int row = y * (width * 3 + 1);
            raw[row] = 0;
            for (int x = 0; x < width; x++)
            {
                bool on = false;
                int gx = x - ox, gy = y - oy;
                if (gx >= 0 && gy >= 0 && gx < textW && gy < textH)
                {
                    int ci = gx / (4 * scale), cx = (gx % (4 * scale)) / scale, cy = gy / scale;
                    if (cx < 3) on = ((Digits[text[ci] - '0'][cy] >> (2 - cx)) & 1) == 1;
                }
                int i = row + 1 + x * 3;
                raw[i] = on ? (byte)255 : r; raw[i + 1] = on ? (byte)255 : g; raw[i + 2] = on ? (byte)255 : b;
            }
        }

        using var ms = new MemoryStream();
        ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13];
        WriteBE(ihdr, 0, width); WriteBE(ihdr, 4, height);
        ihdr[8] = 8; ihdr[9] = 2; // 8-bit RGB
        Chunk(ms, "IHDR", ihdr);
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Fastest, leaveOpen: true)) zs.Write(raw);
            Chunk(ms, "IDAT", z.ToArray());
        }
        Chunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; WriteBE(len, 0, data.Length); s.Write(len);
        var td = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
        data.CopyTo(td, 4);
        s.Write(td);
        var crc = new byte[4]; WriteBE(crc, 0, (int)Crc32(td)); s.Write(crc);
    }

    static void WriteBE(byte[] b, int o, int v)
    {
        b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
    }

    static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    static uint Crc32(byte[] data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (var x in data) c = Table[(c ^ x) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
