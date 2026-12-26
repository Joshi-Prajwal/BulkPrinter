using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FolderToPaper.Tools;

/// <summary>
/// Test pictures with known content (developer and test use only). Every picture is drawn from a pattern we compute
/// ourselves, so the expected look of the printed page is known exactly: <see cref="Expected"/> gives the upright grey
/// picture each file should print as. The pattern is not symmetric, so a picture printed turned or mirrored scores low.
/// </summary>
public static class PictureFixtures
{
    public const string Jpg = "photo.jpg";
    public const string Png = "drawing.png";
    public const string Bmp = "scan.bmp";
    public const string Gif = "animation.gif";
    public const string Tiff3 = "fax-3-frames.tif";
    public const string Tall = "tall.png";
    public const string Wide = "wide.jpg";
    public const string Exif = "phone-rotated.jpg";
    public const string Transparent = "logo-transparent.png";
    public const string Small = "small-icon.png";

    // Bad files.
    public const string Empty = "empty.jpg";
    public const string Truncated = "truncated.jpg";
    public const string TruncatedPng = "truncated.png";
    public const string Corrupt = "corrupt.png";
    public const string PdfNamedJpg = "really-a-pdf.jpg";
    public const string TextNamedPng = "really-text.png";
    public const string HugePng = "huge-claims.png";
    public const string HugeBmp = "huge-claims.bmp";

    /// <summary>Good pictures: file name, expected pages, expected pattern seeds per page, upright size in pixels.</summary>
    public static readonly (string Name, int[] Seeds, int W, int H)[] Good =
    [
        (Jpg, [1], 1600, 1200),
        (Png, [2], 1000, 1400),
        (Bmp, [3], 800, 1100),
        (Gif, [4], 600, 450),
        (Tiff3, [5, 6, 7], 850, 1100),
        (Tall, [8], 500, 2000),
        (Wide, [9], 2400, 600),
        (Exif, [10], 1200, 1600),
        (Transparent, [11], 900, 900),
        (Small, [12], 120, 90),
    ];

    public static void MakeAll(string folder)
    {
        Directory.CreateDirectory(folder);
        Save(Path.Combine(folder, Jpg), new JpegBitmapEncoder { QualityLevel = 92 }, Frame(1, 1600, 1200));
        Save(Path.Combine(folder, Png), new PngBitmapEncoder(), Frame(2, 1000, 1400));
        Save(Path.Combine(folder, Bmp), new BmpBitmapEncoder(), Frame(3, 800, 1100));
        Save(Path.Combine(folder, Gif), new GifBitmapEncoder(), Frame(4, 600, 450), Frame(99, 600, 450)); // 2nd frame never prints
        Save(Path.Combine(folder, Tiff3), new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw },
            Frame(5, 850, 1100), Frame(6, 850, 1100), Frame(7, 850, 1100));
        Save(Path.Combine(folder, Tall), new PngBitmapEncoder(), Frame(8, 500, 2000));
        Save(Path.Combine(folder, Wide), new JpegBitmapEncoder { QualityLevel = 92 }, Frame(9, 2400, 600));
        SaveExifRotated(Path.Combine(folder, Exif), 10, 1200, 1600);
        Save(Path.Combine(folder, Transparent), new PngBitmapEncoder(), Frame(11, 900, 900, transparent: true));
        Save(Path.Combine(folder, Small), new PngBitmapEncoder(), Frame(12, 120, 90));
        MakeBad(folder);
    }

    public static void MakeBad(string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, Empty), []);
        var jpg = Encode(new JpegBitmapEncoder { QualityLevel = 90 }, Frame(20, 1200, 900));
        File.WriteAllBytes(Path.Combine(folder, Truncated), jpg[..(jpg.Length * 2 / 5)]);
        var png = Encode(new PngBitmapEncoder(), Frame(21, 1200, 900));
        File.WriteAllBytes(Path.Combine(folder, TruncatedPng), png[..(png.Length / 2)]);
        var corrupt = png.ToArray();
        var random = new Random(7);
        for (var i = 64; i < corrupt.Length; i++) corrupt[i] = (byte)random.Next(256); // header right, data noise
        File.WriteAllBytes(Path.Combine(folder, Corrupt), corrupt);
        File.WriteAllText(Path.Combine(folder, PdfNamedJpg), "%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");
        File.WriteAllText(Path.Combine(folder, TextNamedPng), "This is a text file with a picture name.");
        File.WriteAllBytes(Path.Combine(folder, HugePng), HugePngBytes(30_000, 30_000)); // 900 megapixels claimed, 100 bytes
        File.WriteAllBytes(Path.Combine(folder, HugeBmp), HugeBmpBytes(40_000, 40_000));
    }

    /// <summary>The upright picture for a seed, as grey (PDFium's grey: 0.299 R + 0.587 G + 0.114 B), on white.</summary>
    public static byte[] Expected(int seed, int w, int h, bool transparent = false)
    {
        var bgra = Pattern(seed, w, h, transparent);
        var grey = new byte[w * h];
        for (var i = 0; i < grey.Length; i++)
        {
            double a = bgra[i * 4 + 3] / 255.0;
            double b = bgra[i * 4] * a + 255 * (1 - a), g = bgra[i * 4 + 1] * a + 255 * (1 - a), r = bgra[i * 4 + 2] * a + 255 * (1 - a);
            grey[i] = (byte)Math.Round(0.299 * r + 0.587 * g + 0.114 * b);
        }
        return grey;
    }

    /// <summary>
    /// Straight BGRA. White background; a thick dark bar near the top whose side depends on the seed; a red block
    /// low on one side; a blue block on the other side; stripes whose count depends on the seed.
    /// </summary>
    public static byte[] Pattern(int seed, int w, int h, bool transparent = false)
    {
        var p = new byte[w * h * 4];
        var left = seed % 2 == 0;
        var stripes = 2 + seed % 5;
        for (var y = 0; y < h; y++)
        {
            var v = y / (double)h;
            for (var x = 0; x < w; x++)
            {
                var u = x / (double)w;
                byte r = 255, g = 255, b = 255, a = 255;
                if (transparent) a = 0;
                var bar = v is >= 0.06 and < 0.18 && (left ? u is >= 0.05 and < 0.62 : u is >= 0.38 and < 0.95);
                var red = v is >= 0.62 and < 0.9 && (left ? u is >= 0.62 and < 0.92 : u is >= 0.08 and < 0.38);
                var blue = v is >= 0.3 and < 0.52 && (left ? u is >= 0.1 and < 0.35 : u is >= 0.65 and < 0.9);
                var stripe = v is >= 0.3 and < 0.52 && u is >= 0.42 and < 0.58 && (int)((v - 0.3) / 0.22 * stripes * 2) % 2 == 0;
                if (bar) (r, g, b, a) = (20, 20, 20, 255);
                else if (red) (r, g, b, a) = (200, 30, 30, 255);
                else if (blue) (r, g, b, a) = (30, 60, 200, (byte)(transparent ? 128 : 255)); // half see-through in the PNG
                else if (stripe) (r, g, b, a) = (40, 40, 40, 255);
                var i = (y * w + x) * 4;
                p[i] = b; p[i + 1] = g; p[i + 2] = r; p[i + 3] = a;
            }
        }
        return p;
    }

    private static BitmapSource Frame(int seed, int w, int h, bool transparent = false)
    {
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, Pattern(seed, w, h, transparent), w * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static void Save(string path, BitmapEncoder encoder, params BitmapSource[] frames) => File.WriteAllBytes(path, Encode(encoder, frames));

    private static byte[] Encode(BitmapEncoder encoder, params BitmapSource[] frames)
    {
        foreach (var f in frames)
            encoder.Frames.Add(BitmapFrame.Create(f));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// A phone photo: stored turned a quarter anticlockwise, with EXIF orientation 6 ("turn 90 degrees clockwise to show").
    /// Printed right, it looks like the upright pattern.
    /// </summary>
    private static void SaveExifRotated(string path, int seed, int w, int h)
    {
        var upright = Pattern(seed, w, h);
        var stored = new byte[upright.Length]; // h wide, w high
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                // Anticlockwise: upright (x, y) goes to stored (y, w - 1 - x) in a picture h wide.
                var to = ((w - 1 - x) * h + y) * 4;
                Array.Copy(upright, (y * w + x) * 4, stored, to, 4);
            }
        var bitmap = BitmapSource.Create(h, w, 96, 96, PixelFormats.Bgra32, null, stored, h * 4);
        var meta = new BitmapMetadata("jpg");
        meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap, null, meta, null));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>A valid PNG header claiming a huge size, with almost no data (a "decompression bomb" shape).</summary>
    private static byte[] HugePngBytes(int w, int h)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        WriteBig(ihdr, 0, w); WriteBig(ihdr, 4, h);
        ihdr[8] = 8; ihdr[9] = 2; // 8-bit RGB
        Chunk(ms, "IHDR", ihdr);
        Chunk(ms, "IDAT", [0x78, 0x9C, 0x63, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01]);
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static byte[] HugeBmpBytes(int w, int h)
    {
        var b = new byte[54 + 16];
        b[0] = (byte)'B'; b[1] = (byte)'M';
        BitConverter.GetBytes(b.Length).CopyTo(b, 2);
        BitConverter.GetBytes(54).CopyTo(b, 10);
        BitConverter.GetBytes(40).CopyTo(b, 14);
        BitConverter.GetBytes(w).CopyTo(b, 18);
        BitConverter.GetBytes(h).CopyTo(b, 22);
        BitConverter.GetBytes((short)1).CopyTo(b, 26);
        BitConverter.GetBytes((short)24).CopyTo(b, 28);
        return b;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteBig(len, 0, data.Length);
        s.Write(len);
        var typed = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(typed);
        var crc = new byte[4];
        WriteBig(crc, 0, (int)Crc32(typed));
        s.Write(crc);
    }

    private static void WriteBig(byte[] b, int at, int v)
    {
        b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v;
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var d in data)
        {
            crc ^= d;
            for (var k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }

    /// <summary>Many photos for the memory test: 12-megapixel JPEGs (4000 x 3000), each with its own pattern.</summary>
    public static List<string> MakeMany(string folder, int count, int w = 4000, int h = 3000)
    {
        Directory.CreateDirectory(folder);
        var list = new List<string>();
        var first = Encode(new JpegBitmapEncoder { QualityLevel = 85 }, Frame(1, w, h));
        for (var i = 0; i < count; i++)
        {
            var path = Path.Combine(folder, $"photo-{i + 1:000}.jpg");
            File.WriteAllBytes(path, i % 10 == 0 ? Encode(new JpegBitmapEncoder { QualityLevel = 85 }, Frame(i, w, h)) : first);
            list.Add(path);
        }
        return list;
    }
}
