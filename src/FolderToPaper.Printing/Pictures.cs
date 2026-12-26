using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FolderToPaper.Core;

namespace FolderToPaper.Printing;

/// <summary>A decoded picture page: 32-bit BGRx rows, top-down, transparent areas already on white.</summary>
internal sealed record PicturePixels(byte[] Bgrx, int Width, int Height)
{
    public int Stride => Width * 4;
}

/// <summary>
/// One picture file (JPG, PNG, BMP, GIF, TIFF), read with Windows Imaging (WIC, through WPF's imaging classes).
/// Opened read-only; only the header is read until a page is decoded. Each frame is one page (a GIF prints its first
/// frame only). EXIF orientation is applied. A frame over <see cref="MaxPixels"/> is refused before any decoding.
/// Not thread-safe: use it on the thread that opened it.
/// </summary>
public sealed class PictureFile : IDisposable
{
    /// <summary>About 250 megapixels (for example 20,000 x 12,500). Bigger pictures are refused before decoding.</summary>
    public const long MaxPixels = 250_000_000;

    private readonly FileStream _stream;
    private readonly BitmapDecoder _decoder;
    private readonly bool _isGif;

    private PictureFile(FileStream stream, BitmapDecoder decoder, bool isGif)
    {
        _stream = stream;
        _decoder = decoder;
        _isGif = isGif;
        PageCount = isGif ? 1 : decoder.Frames.Count;
    }

    public int PageCount { get; }

    /// <summary>
    /// Opens a picture. Null when it cannot be used: <paramref name="problem"/> says why (Damaged also covers a file whose
    /// content is not one of the supported picture types, whatever its name says; TooLarge: over 250 megapixels).
    /// </summary>
    public static PictureFile? Open(string path, out PdfProblem problem, FileLogger? log = null)
    {
        FileStream? stream = null;
        try
        {
            path = SafePath.ForOpen(path); // "CON.jpg" on Windows 10: the file, not the device
            var info = new FileInfo(SafePath.ForOpen(path));
            if (!info.Exists) { problem = PdfProblem.NotFound; return null; }
            if (info.Length == 0) { problem = PdfProblem.EmptyFile; return null; }
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024);
            // The size a BMP or PNG header claims, read by us first: Windows Imaging rejects some huge ones as damaged,
            // and the user should hear "too large" for those too.
            if (PictureIntegrity.ClaimedPixels(stream) > MaxPixels)
            {
                stream.Dispose();
                problem = PdfProblem.TooLarge;
                return null;
            }
            // No cache and no colour profile work: only the header is read now.
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None);
            var format = decoder.CodecInfo?.ContainerFormat ?? Guid.Empty;
            if (!Supported.Contains(format) || decoder.Frames.Count == 0)
            {
                stream.Dispose();
                problem = PdfProblem.Damaged; // for example a HEIC or WebP named .jpg, or a PDF named .png
                return null;
            }
            // Windows Imaging "decodes" a cut-off JPEG without an error (the rest comes out grey), so check the end is there.
            if (!PictureIntegrity.LooksComplete(stream, format))
            {
                stream.Dispose();
                problem = PdfProblem.Damaged;
                return null;
            }
            var picture = new PictureFile(stream, decoder, format == GifFormat);
            if (picture.TooLarge(0))
            {
                picture.Dispose();
                problem = PdfProblem.TooLarge;
                return null;
            }
            problem = PdfProblem.None;
            return picture;
        }
        catch (IOException ex) when (IsLocked(ex))
        {
            stream?.Dispose();
            problem = PdfProblem.Busy;
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            stream?.Dispose();
            problem = PdfProblem.NoAccess;
            return null;
        }
        catch (Exception ex)
        {
            // WIC throws NotSupportedException, FileFormatException, ArgumentException, COMException... for bad files.
            log?.Warn("A picture could not be opened.", ex);
            stream?.Dispose();
            problem = PdfProblem.Damaged;
            return null;
        }
    }

    /// <summary>True when the frame claims more than about 250 megapixels (only the header is read).</summary>
    public bool TooLarge(int page)
    {
        var f = _decoder.Frames[page];
        return (long)f.PixelWidth * f.PixelHeight > MaxPixels;
    }

    /// <summary>The page as it will print (after EXIF orientation), in mm at the picture's DPI (96 when it has none).</summary>
    public PageSize PageSizeMm(int page)
    {
        var f = _decoder.Frames[page];
        var (dx, dy) = (Dpi(f.DpiX), Dpi(f.DpiY));
        var (w, h) = (f.PixelWidth / dx * 25.4, f.PixelHeight / dy * 25.4);
        return SwapsSides(Orientation(f)) ? new PageSize(h, w) : new PageSize(w, h);
    }

    /// <summary>Pixel size as shown (after EXIF orientation).</summary>
    public (int Width, int Height) PixelSize(int page)
    {
        var f = _decoder.Frames[page];
        return SwapsSides(Orientation(f)) ? (f.PixelHeight, f.PixelWidth) : (f.PixelWidth, f.PixelHeight);
    }

    /// <summary>
    /// Decodes one page at most <paramref name="maxWidth"/> x <paramref name="maxHeight"/> pixels (as shown, keeping its
    /// shape; never more than the picture has). Transparent areas become white; mono gives grey. rotate: turn it a
    /// quarter clockwise (the sheet came in the other orientation). Throws for a damaged picture.
    /// </summary>
    internal PicturePixels Decode(int page, int maxWidth, int maxHeight, bool mono, bool rotate = false)
    {
        if (TooLarge(page))
            throw new InvalidDataException("The picture is too large.");
        var frame = _decoder.Frames[page];
        var orientation = Orientation(frame);
        var (shownW, shownH) = PixelSize(page);
        var scale = Math.Min(1.0, Math.Min(maxWidth / (double)shownW, maxHeight / (double)shownH));

        BitmapSource source = frame;
        if (source.Format != PixelFormats.Pbgra32)
            source = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        if (scale < 0.999)
        {
            // Pulls the picture through in strips (WIC scaler), so the full-size picture is never held in memory.
            var sx = Math.Max(1, (int)Math.Round(frame.PixelWidth * scale)) / (double)frame.PixelWidth;
            var sy = Math.Max(1, (int)Math.Round(frame.PixelHeight * scale)) / (double)frame.PixelHeight;
            source = new TransformedBitmap(source, new ScaleTransform(sx, sy));
        }

        var (w, h) = (source.PixelWidth, source.PixelHeight);
        var pixels = new byte[(long)w * h * 4];
        source.CopyPixels(pixels, w * 4, 0);
        OnWhite(pixels, mono);
        return Orient(new PicturePixels(pixels, w, h), orientation, rotate);
    }

    public void Dispose() => _stream.Dispose();

    // ----------------------------------------------------------------- helpers

    internal static readonly Guid JpegFormat = new("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
    internal static readonly Guid PngFormat = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");
    internal static readonly Guid BmpFormat = new("0af1d87e-fcfe-4188-bdeb-a7906471cbe3");
    private static readonly Guid GifFormat = new("1f8a5601-7d4d-4cbd-9c82-1bc8d4eeb9a5");

    private static readonly HashSet<Guid> Supported =
    [
        JpegFormat, PngFormat, BmpFormat, GifFormat,
        new("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3"), // TIFF
    ];

    private static double Dpi(double dpi) => double.IsFinite(dpi) && dpi >= 10 && dpi <= 10_000 ? dpi : 96;

    private static bool SwapsSides(int orientation) => orientation is >= 5 and <= 8;

    /// <summary>EXIF orientation 1-8 (1 = as stored). Pictures without it, or with a value we cannot read, are 1.</summary>
    private int Orientation(BitmapFrame frame)
    {
        if (_isGif) return 1;
        try
        {
            if (frame.Metadata is not BitmapMetadata meta) return 1;
            foreach (var query in (string[])["/app1/ifd/{ushort=274}", "/ifd/{ushort=274}"])
            {
                if (meta.ContainsQuery(query) && meta.GetQuery(query) is ushort value && value is >= 1 and <= 8)
                    return value;
            }
        }
        catch (Exception)
        {
            // Unreadable metadata: print it as stored.
        }
        return 1;
    }

    /// <summary>Premultiplied BGRA on white: colour + (255 - alpha). Then grey if mono. Alpha byte left at 255.</summary>
    private static void OnWhite(byte[] p, bool mono)
    {
        for (var i = 0; i < p.Length; i += 4)
        {
            var white = 255 - p[i + 3];
            int b = p[i] + white, g = p[i + 1] + white, r = p[i + 2] + white;
            if (mono)
                b = g = r = (r * 299 + g * 587 + b * 114 + 500) / 1000;
            p[i] = (byte)Math.Min(255, b);
            p[i + 1] = (byte)Math.Min(255, g);
            p[i + 2] = (byte)Math.Min(255, r);
            p[i + 3] = 255;
        }
    }

    /// <summary>
    /// Turns stored pixels so they show as the EXIF orientation says, then a quarter clockwise more when asked.
    /// For each pixel of the result, finds the stored pixel it comes from.
    /// </summary>
    internal static PicturePixels Orient(PicturePixels src, int orientation, bool rotate)
    {
        if (orientation == 1 && !rotate)
            return src;
        var (w, h) = (src.Width, src.Height);
        var swap = SwapsSides(orientation);
        var (ow, oh) = swap ? (h, w) : (w, h);           // shown size
        var (fw, fh) = rotate ? (oh, ow) : (ow, oh);       // final size
        var dst = new byte[(long)fw * fh * 4];
        var s = src.Bgrx;
        for (var y = 0; y < fh; y++)
        {
            for (var x = 0; x < fw; x++)
            {
                // Final -> shown (undo the quarter turn clockwise).
                var (sxShown, syShown) = rotate ? (y, oh - 1 - x) : (x, y);
                // Shown -> stored (EXIF 1-8).
                var (sx, sy) = orientation switch
                {
                    2 => (w - 1 - sxShown, syShown),
                    3 => (w - 1 - sxShown, h - 1 - syShown),
                    4 => (sxShown, h - 1 - syShown),
                    5 => (syShown, sxShown),
                    6 => (syShown, h - 1 - sxShown),
                    7 => (w - 1 - syShown, h - 1 - sxShown),
                    8 => (w - 1 - syShown, sxShown),
                    _ => (sxShown, syShown),
                };
                var from = ((long)sy * w + sx) * 4;
                var to = ((long)y * fw + x) * 4;
                dst[to] = s[from];
                dst[to + 1] = s[from + 1];
                dst[to + 2] = s[from + 2];
                dst[to + 3] = 255;
            }
        }
        return new PicturePixels(dst, fw, fh);
    }

    private static bool IsLocked(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33; // sharing or lock violation
}

/// <summary>
/// Checks that a picture file is not cut off, without decoding it: a JPEG must have its end marker after the start of the
/// picture data, a PNG must have its chunks up to the end chunk, an uncompressed BMP must be long enough for its rows.
/// (Windows Imaging would decode the cut-off ones without an error and print grey where the rest should be.)
/// </summary>
internal static class PictureIntegrity
{
    /// <summary>Width x height from a BMP or PNG header (0 when it is neither or the header is short). Leaves the position at 0.</summary>
    public static long ClaimedPixels(Stream s)
    {
        try
        {
            var h = new byte[26];
            s.Position = 0;
            var n = s.ReadAtLeast(h, h.Length, throwOnEndOfStream: false);
            if (n >= 26 && h[0] == (byte)'B' && h[1] == (byte)'M')
                return Math.Abs((long)BitConverter.ToInt32(h, 18)) * Math.Abs((long)BitConverter.ToInt32(h, 22));
            if (n >= 24 && h[0] == 0x89 && h[1] == (byte)'P' && h[2] == (byte)'N' && h[3] == (byte)'G')
            {
                long Big(int at) => ((long)h[at] << 24) | ((long)h[at + 1] << 16) | ((long)h[at + 2] << 8) | h[at + 3];
                return Big(16) * Big(20);
            }
            return 0;
        }
        catch (IOException)
        {
            return 0;
        }
        finally
        {
            s.Position = 0;
        }
    }

    public static bool LooksComplete(Stream stream, Guid format)
    {
        try
        {
            if (format == PictureFile.JpegFormat) return Jpeg(stream);
            if (format == PictureFile.PngFormat) return Png(stream);
            if (format == PictureFile.BmpFormat) return Bmp(stream);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        finally
        {
            stream.Position = 0;
        }
    }

    private static bool Jpeg(Stream s)
    {
        // Walk the marker segments to the first SOS (start of scan); skipping APP segments also skips an EXIF thumbnail,
        // which has an end marker of its own.
        s.Position = 0;
        if (s.ReadByte() != 0xFF || s.ReadByte() != 0xD8) return false;
        long scan = -1;
        while (scan < 0)
        {
            int b;
            do { b = s.ReadByte(); } while (b == 0xFF);
            if (b < 0) return false;
            if (b is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) continue; // markers without a length
            var hi = s.ReadByte();
            var lo = s.ReadByte();
            if (lo < 0) return false;
            var length = (hi << 8) | lo;
            if (length < 2) return false;
            if (b == 0xDA) scan = s.Position + length - 2;
            s.Position += length - 2;
            if (s.Position > s.Length) return false;
        }
        // An end marker (FF D9) must come after it. Search back from the end (data after the end marker is allowed).
        var buffer = new byte[64 * 1024];
        var end = s.Length;
        while (end > scan)
        {
            var start = Math.Max(scan, end - buffer.Length);
            var count = (int)(end - start);
            s.Position = start;
            var n = s.ReadAtLeast(buffer.AsSpan(0, count), count, throwOnEndOfStream: false);
            for (var i = n - 2; i >= 0; i--)
                if (buffer[i] == 0xFF && buffer[i + 1] == 0xD9)
                    return true;
            if (start == scan) break;
            end = start + 1; // one byte of overlap, for a marker split between two reads
        }
        return false;
    }

    private static bool Png(Stream s)
    {
        s.Position = 8;
        var head = new byte[8];
        while (true)
        {
            if (s.ReadAtLeast(head, 8, throwOnEndOfStream: false) < 8) return false;
            var length = (long)(((uint)head[0] << 24) | ((uint)head[1] << 16) | ((uint)head[2] << 8) | head[3]);
            if (head[4] == (byte)'I' && head[5] == (byte)'E' && head[6] == (byte)'N' && head[7] == (byte)'D') return true;
            s.Position += length + 4; // data and CRC
            if (s.Position > s.Length) return false;
        }
    }

    private static bool Bmp(Stream s)
    {
        var h = new byte[54];
        s.Position = 0;
        if (s.ReadAtLeast(h, 54, throwOnEndOfStream: false) < 54) return false;
        var offset = BitConverter.ToUInt32(h, 10);
        var headerSize = BitConverter.ToInt32(h, 14);
        if (headerSize < 40) return true; // old OS/2 header: left to the decoder
        long width = BitConverter.ToInt32(h, 18);
        var height = Math.Abs((long)BitConverter.ToInt32(h, 22));
        var bits = BitConverter.ToUInt16(h, 28);
        var compression = BitConverter.ToUInt32(h, 30);
        if (compression is not (0 or 3)) return true; // compressed rows have no fixed size
        var stride = (width * bits + 31) / 32 * 4;
        return offset + stride * height <= s.Length;
    }
}

/// <summary>
/// Reads picture headers for the list (frames, size limit, damaged). WPF imaging objects belong to the thread that made
/// them, so all of it runs on one background thread of its own, one file at a time, with a time limit per file.
/// Never throws.
/// </summary>
public sealed class PictureInspector
{
    private readonly FileLogger? _log;
    private readonly TimeSpan _timeLimit;
    private Worker _worker = new();
    private readonly object _gate = new();

    public PictureInspector(FileLogger? log = null, TimeSpan? timeLimit = null)
    {
        _log = log;
        _timeLimit = timeLimit ?? TimeSpan.FromSeconds(10);
    }

    public async Task<PdfInfo> InspectAsync(string path, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested)
            return PdfInfo.Failed(PdfProblem.Cancelled);
        Worker worker;
        lock (_gate) worker = _worker;
        var work = worker.Run(() =>
        {
            using var picture = PictureFile.Open(path, out var problem, _log);
            return picture is null ? PdfInfo.Failed(problem) : new PdfInfo(picture.PageCount, [], PdfProblem.None);
        });
        try
        {
            return await work.WaitAsync(_timeLimit, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // A stuck decoder must not hold up the other files: the next file gets a new thread.
            _log?.Warn($"Reading a picture took longer than {_timeLimit.TotalSeconds:0} s; gave up on it.");
            lock (_gate)
            {
                if (ReferenceEquals(_worker, worker))
                {
                    _worker = new Worker();
                    worker.Abandon();
                }
            }
            return PdfInfo.Failed(PdfProblem.TimedOut);
        }
        catch (OperationCanceledException)
        {
            return PdfInfo.Failed(PdfProblem.Cancelled);
        }
        catch (Exception ex)
        {
            _log?.Error("Unexpected error while reading a picture.", ex);
            return PdfInfo.Failed(PdfProblem.Damaged);
        }
    }

    /// <summary>One background STA thread that runs queued work in order; it waits on a queue (no polling).</summary>
    private sealed class Worker
    {
        private readonly BlockingCollection<Action> _queue = [];

        public Worker()
        {
            var thread = new Thread(() =>
            {
                foreach (var action in _queue.GetConsumingEnumerable())
                    action();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            })
            {
                IsBackground = true,
                Name = "FolderToPaper pictures",
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        public Task<T> Run<T>(Func<T> work)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                _queue.Add(() =>
                {
                    try { done.TrySetResult(work()); }
                    catch (Exception ex) { done.TrySetException(ex); }
                });
            }
            catch (InvalidOperationException)
            {
                done.TrySetException(new ObjectDisposedException(nameof(Worker)));
            }
            return done.Task;
        }

        public void Abandon() => _queue.CompleteAdding();
    }
}

/// <summary>
/// The inspector the app uses for every listed file: PDFs with PDFium, pictures with <see cref="PictureInspector"/>,
/// Office files only checked to exist and not be empty (their pages are known after Office prepared them).
/// </summary>
public sealed class FileInspector(FolderToPaper.Pdf.IPdfInspector pdf, PictureInspector pictures) : FolderToPaper.Pdf.IPdfInspector
{
    public Task<PdfInfo> InspectAsync(string path, CancellationToken ct = default) => FileKinds.Of(path) switch
    {
        FileKind.Picture => pictures.InspectAsync(path, ct),
        FileKind.Office => Task.FromResult(InspectOffice(path)),
        _ => pdf.InspectAsync(path, ct),
    };

    private static PdfInfo InspectOffice(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return PdfInfo.Failed(PdfProblem.NotFound);
            if (info.Length == 0) return PdfInfo.Failed(PdfProblem.EmptyFile);
            return new PdfInfo(0, [], PdfProblem.None); // pages: "?" until printing
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return PdfInfo.Failed(PdfProblem.NoAccess);
        }
    }
}
