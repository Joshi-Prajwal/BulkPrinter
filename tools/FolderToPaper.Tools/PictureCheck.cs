using System.Diagnostics;
using System.Drawing.Printing;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Printing;

namespace FolderToPaper.Tools;

/// <summary>
/// Picture round trip: print a test picture to Microsoft Print to PDF as a file, then check the output with our own PDF
/// code. Same controls as the step 03 PDF check (<see cref="PrintCheck"/>): page count, page size against the paper, and a
/// picture score against where the picture should be, plus the score of a blank page and of the wrong picture,
/// which must be low.
/// </summary>
public static class PictureCheck
{
    public sealed record PageResult(int Page, PageSize Expected, PageSize Actual, bool SizeOk, double Similarity, double Blank, double Wrong);

    public sealed record Result(string Name, PrintFileResult Print, int ExpectedPages, int OutputPages, IReadOnlyList<PageResult> Pages, string? Problem)
    {
        public bool Pass => Problem is null && Print.Outcome == PrintOutcome.Sent && ExpectedPages == OutputPages
                            && Pages.All(p => p.SizeOk && p.Similarity >= PrintCheck.PassSimilarity && p.Blank < 0.3 && p.Wrong < PrintCheck.PassSimilarity);
    }

    /// <summary>The printer's default paper, upright, in mm (pictures print on it with "Match each file").</summary>
    public static PageSize DefaultPaper(string printer)
    {
        var p = new PrinterSettings { PrinterName = printer }.DefaultPageSettings.PaperSize;
        var (w, h) = (p.Width * 0.254, p.Height * 0.254);
        return w <= h ? new PageSize(Math.Round(w, 1), Math.Round(h, 1)) : new PageSize(Math.Round(h, 1), Math.Round(w, 1));
    }

    public static async Task<Result> RoundTripAsync(WindowsPrintEngine engine, PrintRequest request,
        (string Name, int[] Seeds, int W, int H) picture, bool transparent = false)
    {
        var output = request.OutputFile!;
        var print = await engine.PrintFileAsync(request, null, CancellationToken.None);
        if (print.Outcome != PrintOutcome.Sent)
            return new Result(picture.Name, print, picture.Seeds.Length, 0, [], $"not sent: {print.ErrorCode}");
        if (!await PrintCheck.WaitForFileAsync(output, TimeSpan.FromSeconds(60)))
            return new Result(picture.Name, print, picture.Seeds.Length, 0, [], "output file did not appear");
        using var pdf = PdfFile.Open(output, out var problem);
        if (pdf is null)
            return new Result(picture.Name, print, picture.Seeds.Length, 0, [], $"cannot open output: {problem}");

        var paper = DefaultPaper(request.PrinterName);
        var landscape = picture.W > picture.H;
        var sheet = landscape ? new PageSize(paper.HeightMm, paper.WidthMm) : paper;
        var pages = new List<PageResult>();
        for (var i = 0; i < Math.Min(pdf.PageCount, picture.Seeds.Length); i++)
        {
            var actual = pdf.PageSizes[i];
            var sizeOk = Math.Abs(actual.WidthMm - sheet.WidthMm) <= PrintCheck.SizeToleranceMm
                         && Math.Abs(actual.HeightMm - sheet.HeightMm) <= PrintCheck.SizeToleranceMm;
            var seed = picture.Seeds[i];
            var similarity = Similarity(pdf, i, PictureFixtures.Expected(seed, picture.W, picture.H, transparent), picture.W, picture.H);
            var wrong = Similarity(pdf, i, PictureFixtures.Expected(seed + 1, picture.W, picture.H, transparent), picture.W, picture.H);
            // Blank: how well an empty page would score against the expected picture (must be low).
            pages.Add(new PageResult(i + 1, sheet, actual, sizeOk, similarity, BlankAgainst(picture, i, transparent, sheet), wrong));
        }
        return new Result(picture.Name, print, picture.Seeds.Length, pdf.PageCount, pages, null);
    }

    /// <summary>
    /// Expected: the upright grey picture fitted inside the page (enlarged or shrunk) and centred, as "Fit to page" prints
    /// it on Microsoft Print to PDF (which has no hardware margins). Score as in <see cref="PrintCheck.Score"/>.
    /// </summary>
    public static double Similarity(PdfFile output, int page, byte[] expectedGrey, int w, int h, double dpi = 60)
    {
        const int super = 3;
        var size = output.PageSizes[page];
        int D(double mm) => Math.Max(1, (int)Math.Round(mm / 25.4 * dpi));
        var (ow, oh) = (D(size.WidthMm), D(size.HeightMm));
        var big = output.RenderGray(page, ow * super, oh * super);
        if (big is null) return 0;
        var actual = Down(big, ow, oh, super);
        return PrintCheck.Score(Place(expectedGrey, w, h, ow, oh), actual);
    }

    private static double BlankAgainst((string Name, int[] Seeds, int W, int H) picture, int page, bool transparent, PageSize sheet)
    {
        int D(double mm) => Math.Max(1, (int)Math.Round(mm / 25.4 * 60));
        var (ow, oh) = (D(sheet.WidthMm), D(sheet.HeightMm));
        var blank = new byte[ow * oh];
        Array.Fill(blank, (byte)255);
        return PrintCheck.Score(Place(PictureFixtures.Expected(picture.Seeds[page], picture.W, picture.H, transparent), picture.W, picture.H, ow, oh), blank);
    }

    private static byte[] Place(byte[] grey, int w, int h, int ow, int oh)
    {
        var scale = Math.Min(ow / (double)w, oh / (double)h);
        var (sw, sh) = (Math.Max(1, (int)Math.Round(w * scale)), Math.Max(1, (int)Math.Round(h * scale)));
        var page = new byte[ow * oh];
        Array.Fill(page, (byte)255);
        var (ox, oy) = ((ow - sw) / 2, (oh - sh) / 2);
        for (var y = 0; y < sh; y++)
        {
            var y0 = (int)(y / (double)sh * h);
            var y1 = Math.Max(y0 + 1, (int)((y + 1) / (double)sh * h));
            for (var x = 0; x < sw; x++)
            {
                var x0 = (int)(x / (double)sw * w);
                var x1 = Math.Max(x0 + 1, (int)((x + 1) / (double)sw * w));
                long sum = 0; var n = 0;
                for (var yy = y0; yy < Math.Min(y1, h); yy++)
                    for (var xx = x0; xx < Math.Min(x1, w); xx++) { sum += grey[yy * w + xx]; n++; }
                var tx = x + ox; var ty = y + oy;
                if (tx >= 0 && ty >= 0 && tx < ow && ty < oh)
                    page[ty * ow + tx] = (byte)(sum / Math.Max(1, n));
            }
        }
        return page;
    }

    private static byte[] Down(byte[] big, int w, int h, int f)
    {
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

    /// <summary>Prints every good test picture and returns one result each (tests and the picture-roundtrip command).</summary>
    public static async Task<List<Result>> RoundTripAllAsync(string folder, string outFolder)
    {
        var printer = PrintCheck.RequirePrintToPdf();
        var engine = new WindowsPrintEngine(new WindowsPrinterCatalog());
        Directory.CreateDirectory(outFolder);
        var results = new List<Result>();
        foreach (var picture in PictureFixtures.Good)
        {
            var request = new PrintRequest(Path.Combine(folder, picture.Name), printer)
            {
                OutputFile = Path.Combine(outFolder, Path.GetFileNameWithoutExtension(picture.Name) + ".pdf"),
            };
            results.Add(await RoundTripAsync(engine, request, picture, picture.Name == PictureFixtures.Transparent));
        }
        return results;
    }

    /// <summary>Prints the same folder of pictures one after another and samples the process memory (MB) after each.</summary>
    public static async Task<(List<double> MemoryMb, List<double> Seconds)> SoakAsync(IReadOnlyList<string> files, string outFolder)
    {
        var printer = PrintCheck.RequirePrintToPdf();
        var engine = new WindowsPrintEngine(new WindowsPrinterCatalog());
        Directory.CreateDirectory(outFolder);
        var memory = new List<double>();
        var seconds = new List<double>();
        using var self = Process.GetCurrentProcess();
        foreach (var file in files)
        {
            var output = Path.Combine(outFolder, Path.GetFileNameWithoutExtension(file) + ".pdf");
            var timer = Stopwatch.StartNew();
            var result = await engine.PrintFileAsync(new PrintRequest(file, printer) { OutputFile = output }, null, CancellationToken.None);
            if (result.Outcome != PrintOutcome.Sent)
                throw new InvalidOperationException($"{Path.GetFileName(file)}: {result.ErrorCode}");
            await PrintCheck.WaitForFileAsync(output, TimeSpan.FromSeconds(60));
            seconds.Add(timer.Elapsed.TotalSeconds);
            try { File.Delete(output); } catch (IOException) { }
            self.Refresh();
            memory.Add(self.PrivateMemorySize64 / 1048576.0);
        }
        return (memory, seconds);
    }
}
