using System.Diagnostics;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Printing;

namespace FolderToPaper.Tools;

/// <summary>
/// Prints to Microsoft Print to PDF as a file and checks the output with our own PDF code:
/// page count, page size in mm, and a picture comparison of every page. Developer and test use only.
/// </summary>
public static class PrintCheck
{
    public const double SizeToleranceMm = 2;

    public sealed record PageCheck(int Page, PageSize Expected, PageSize Actual, double Similarity, bool SizeOk);

    public sealed record CheckResult(
        string Name, PrintFileResult Print, int ExpectedPages, int OutputPages, IReadOnlyList<PageCheck> Pages,
        long OutputBytes, TimeSpan UntilFileReady, string? Problem)
    {
        public double MinSimilarity => Pages.Count == 0 ? 0 : Pages.Min(p => p.Similarity);
        public bool Pass => Problem is null && Print.Outcome == PrintOutcome.Sent && ExpectedPages == OutputPages
                            && Pages.All(p => p.SizeOk) && MinSimilarity >= PassSimilarity;
    }

    /// <summary>
    /// Measured on 2026-11-12: correct pages 0.898 to 1.000; the next page's number in its place at most 0.792;
    /// a blank page 0.000. Pages that look almost the same (small text only) cannot be told apart by this score;
    /// the order check (<see cref="BestMatches"/>) on the numbered fixture covers order.
    /// </summary>
    public const double PassSimilarity = 0.85;

    /// <summary>For each output page, the source page it looks most like. Correct order: [0, 1, 2, ...].</summary>
    public static int[] BestMatches(PdfFile source, PdfFile output)
    {
        var best = new int[output.PageCount];
        for (var o = 0; o < output.PageCount; o++)
        {
            var top = double.MinValue;
            for (var s = 0; s < source.PageCount; s++)
            {
                var score = Similarity(source, s, output, o);
                if (score > top) { top = score; best[o] = s; }
            }
        }
        return best;
    }

    public static string RequirePrintToPdf() =>
        WindowsPrinterCatalog.FindPrintToPdf()
        ?? throw new InvalidOperationException("Microsoft Print to PDF is not installed on this PC.");

    /// <summary>
    /// Prints source to a PDF file and compares. expectedSheets: the paper each output page should have
    /// (in the page's orientation); sourcePageFor: which source page each output page should show (-1 = blank).
    /// </summary>
    public static async Task<CheckResult> RoundTripAsync(WindowsPrintEngine engine, PrintRequest request,
        IReadOnlyList<PageSize> expectedSheets, IReadOnlyList<int> sourcePageFor, string name, CancellationToken ct = default)
    {
        var output = request.OutputFile ?? throw new ArgumentException("OutputFile is required.");
        var timer = Stopwatch.StartNew();
        var print = await engine.PrintFileAsync(request, null, ct);
        if (print.Outcome != PrintOutcome.Sent)
            return new CheckResult(name, print, expectedSheets.Count, 0, [], 0, timer.Elapsed, $"not sent: {print.ErrorCode}");

        // The spooler writes the file after the job is handed over; wait until it is complete.
        if (!await WaitForFileAsync(output, TimeSpan.FromSeconds(60)))
            return new CheckResult(name, print, expectedSheets.Count, 0, [], 0, timer.Elapsed, "output file did not appear");
        var ready = timer.Elapsed;
        var bytes = new FileInfo(output).Length;

        using var src = PdfFile.Open(request.FilePath, out _);
        using var outPdf = PdfFile.Open(output, out var problem);
        if (src is null || outPdf is null)
            return new CheckResult(name, print, expectedSheets.Count, 0, [], bytes, ready, $"cannot open output: {problem}");

        var checks = new List<PageCheck>();
        for (var i = 0; i < Math.Min(outPdf.PageCount, expectedSheets.Count); i++)
        {
            var expected = expectedSheets[i];
            var actual = outPdf.PageSizes[i];
            var sizeOk = Math.Abs(actual.WidthMm - expected.WidthMm) <= SizeToleranceMm
                         && Math.Abs(actual.HeightMm - expected.HeightMm) <= SizeToleranceMm;
            var similarity = sourcePageFor[i] < 0
                ? BlankScore(outPdf, i)
                : Similarity(src, sourcePageFor[i], outPdf, i);
            checks.Add(new PageCheck(i + 1, expected, actual, similarity, sizeOk));
        }
        return new CheckResult(name, print, expectedSheets.Count, outPdf.PageCount, checks, bytes, ready, null);
    }

    public static async Task<bool> WaitForFileAsync(string path, TimeSpan timeout)
    {
        var timer = Stopwatch.StartNew();
        long lastLength = -1;
        while (timer.Elapsed < timeout)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 0 && info.Length == lastLength)
                {
                    // Complete when the spooler no longer holds it open.
                    using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                    return true;
                }
                lastLength = info.Exists ? info.Length : -1;
            }
            catch (IOException) { }
            await Task.Delay(150);
        }
        return false;
    }

    /// <summary>
    /// Picture check at 30 DPI. The source page is drawn where the engine centres it on the output sheet
    /// (shrunk only if bigger). Score = 1 - (sum of grey differences / sum of ink in either picture):
    /// 1 = identical, about 0 = no shared ink. White areas do not count, so a blank page cannot score well.
    /// </summary>
    public static double Similarity(PdfFile source, int sourcePage, PdfFile output, int outputPage, double dpi = 60)
    {
        // Both pictures are drawn at 3x and averaged down, so thin lines and small text count the same
        // whether the output page is vector (direct mode) or a picture (bitmap mode).
        const int super = 3;
        var outSize = output.PageSizes[outputPage];
        int W(double mm) => Math.Max(1, (int)Math.Round(mm / 25.4 * dpi));
        var (ow, oh) = (W(outSize.WidthMm), W(outSize.HeightMm));
        var actual = Down(output.RenderGray(outputPage, ow * super, oh * super), ow, oh, super);

        var srcSize = source.PageSizes[sourcePage];
        var scale = Math.Min(1.0, Math.Min(outSize.WidthMm / srcSize.WidthMm, outSize.HeightMm / srcSize.HeightMm));
        var (sw, sh) = (W(srcSize.WidthMm * scale), W(srcSize.HeightMm * scale));
        var srcPixels = Down(source.RenderGray(sourcePage, sw * super, sh * super), sw, sh, super);
        if (actual is null || srcPixels is null)
            return 0;

        var expected = new byte[ow * oh];
        Array.Fill(expected, (byte)255);
        var (ox, oy) = ((ow - sw) / 2, (oh - sh) / 2);
        for (var y = 0; y < sh; y++)
            for (var x = 0; x < sw; x++)
            {
                var tx = x + ox; var ty = y + oy;
                if (tx >= 0 && ty >= 0 && tx < ow && ty < oh)
                    expected[ty * ow + tx] = srcPixels[y * sw + x];
            }
        return Score(expected, actual);
    }

    /// <summary>Box-average a (w*f) x (h*f) grey picture down to w x h.</summary>
    private static byte[]? Down(byte[]? big, int w, int h, int f)
    {
        if (big is null) return null;
        var small = new byte[w * h];
        var bw = w * f;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var sum = 0;
                for (var dy = 0; dy < f; dy++)
                    for (var dx = 0; dx < f; dx++)
                        sum += big[(y * f + dy) * bw + x * f + dx];
                small[y * w + x] = (byte)(sum / (f * f));
            }
        return small;
    }

    /// <summary>
    /// Text sharpness: the top 60 mm of a page (where the page text is) at 600 DPI, compared directly,
    /// so a 300 DPI picture's softer edges lose points against vector output.
    /// </summary>
    public static double Sharpness(PdfFile source, int page, PdfFile output, int outputPage)
    {
        const double dpi = 600;
        var s = source.PageSizes[page];
        var (w, h) = ((int)(s.WidthMm / 25.4 * dpi), (int)(s.HeightMm / 25.4 * dpi));
        var a = source.RenderGray(page, w, h);
        var b = output.RenderGray(outputPage, w, h);
        if (a is null || b is null) return 0;
        var rows = (int)(60 / 25.4 * dpi);
        return Score(a[..(rows * w)], b[..(rows * w)]);
    }

    /// <summary>For a page that should be blank: 1 if it has no ink at all.</summary>
    public static double BlankScore(PdfFile output, int page)
    {
        var s = output.PageSizes[page];
        var pixels = output.RenderGray(page, 60, (int)(60 * s.HeightMm / s.WidthMm));
        return pixels is null ? 0 : 1 - pixels.Count(p => p < 200) / (double)pixels.Length;
    }

    /// <summary>
    /// Ink difference score. Grey differences of 24 or less, and near-white pixels (232 and above), are ignored:
    /// that is compression noise from the driver, not content. 1 = same ink, 0 = no shared ink.
    /// </summary>
    public static double Score(byte[] a, byte[] b)
    {
        const int noise = 24, paper = 232;
        double diff = 0, ink = 0;
        for (var i = 0; i < a.Length; i++)
        {
            int x = a[i] >= paper ? 255 : a[i], y = b[i] >= paper ? 255 : b[i];
            var d = Math.Abs(x - y);
            if (d > noise) diff += d;
            ink += Math.Max(255 - x, 255 - y);
        }
        return ink == 0 ? 1 : 1 - diff / ink;
    }

    /// <summary>Average colourfulness of a page (0 = pure grey). Used to check black-and-white output.</summary>
    public static unsafe double Colourfulness(PdfFile pdf, int page)
    {
        double total = 0;
        var s = pdf.PageSizes[page];
        var (w, h) = (100, (int)(100 * s.HeightMm / s.WidthMm));
        pdf.RenderBitmap(page, w, h, 0, grayscale: false, printing: false, (buffer, stride) =>
        {
            for (var y = 0; y < h; y++)
            {
                var row = (byte*)buffer + (long)y * stride;
                for (var x = 0; x < w; x++)
                {
                    var p = row + x * 4;
                    total += Math.Max(p[0], Math.Max(p[1], p[2])) - Math.Min(p[0], Math.Min(p[1], p[2]));
                }
            }
        });
        return total / (w * h);
    }

    /// <summary>Expected output sheet for each source page: the matched paper in the page's orientation.</summary>
    public static List<PageSize> ExpectedSheets(IReadOnlyList<PageSize> pages, IReadOnlyList<PaperSizeInfo> papers, PaperSizeInfo? fallback)
    {
        var list = new List<PageSize>();
        foreach (var page in pages)
        {
            var paper = PaperMatcher.Match(page, papers)?.Paper ?? fallback!;
            var (pw, ph) = paper.WidthMm <= paper.HeightMm ? (paper.WidthMm, paper.HeightMm) : (paper.HeightMm, paper.WidthMm);
            list.Add(page.WidthMm > page.HeightMm + 0.1 ? new PageSize(ph, pw) : new PageSize(pw, ph));
        }
        return list;
    }
}
