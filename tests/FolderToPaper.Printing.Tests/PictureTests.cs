using System.Diagnostics;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Tools;
using P = FolderToPaper.Tools.PictureFixtures;

namespace FolderToPaper.Printing.Tests;

public sealed class PictureFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FolderToPaper.Tests", "pictures-" + Guid.NewGuid().ToString("N")[..8]);
    public PictureFolder() => RunSta(() => P.MakeAll(Path));
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => PrintCommands.TryDelete(Path);

    /// <summary>WPF imaging objects belong to their thread; run on a fresh STA thread like the engine does.</summary>
    public static T RunSta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return result;
    }

    public static void RunSta(Action work) => RunSta(() => { work(); return 0; });
}

/// <summary>Reading pictures (no printer): pages, the size limit, damaged files, orientation and decode limits.</summary>
public class PictureFileTests : IClassFixture<PictureFolder>
{
    private readonly PictureFolder _fx;
    public PictureFileTests(PictureFolder fx) => _fx = fx;

    [Theory]
    [InlineData(P.Jpg, 1)]
    [InlineData(P.Png, 1)]
    [InlineData(P.Bmp, 1)]
    [InlineData(P.Gif, 1)] // two frames: only the first prints
    [InlineData(P.Tiff3, 3)]
    [InlineData(P.Exif, 1)]
    [InlineData(P.Transparent, 1)]
    public async Task Good_pictures_list_one_page_per_frame(string name, int pages)
    {
        var info = await new PictureInspector().InspectAsync(_fx.File(name));
        Assert.Equal(PdfProblem.None, info.Problem);
        Assert.Equal(pages, info.PageCount);
    }

    [Theory]
    [InlineData(P.Empty, PdfProblem.EmptyFile)]
    [InlineData(P.PdfNamedJpg, PdfProblem.Damaged)]
    [InlineData(P.TextNamedPng, PdfProblem.Damaged)]
    [InlineData(P.HugePng, PdfProblem.TooLarge)]
    [InlineData(P.Truncated, PdfProblem.Damaged)]
    [InlineData(P.TruncatedPng, PdfProblem.Damaged)]
    [InlineData("not-there.jpg", PdfProblem.NotFound)]
    public async Task Bad_pictures_are_refused_when_listed(string name, PdfProblem problem)
    {
        var info = await new PictureInspector().InspectAsync(_fx.File(name));
        Assert.Equal(problem, info.Problem);
    }

    [Fact]
    public async Task A_bmp_claiming_1600_megapixels_is_refused_before_decoding()
    {
        // Windows Imaging rejects this header as damaged; step 10 reads the claimed size first, so it says "too large".
        var info = await new PictureInspector().InspectAsync(_fx.File(P.HugeBmp));
        Assert.Equal(PdfProblem.TooLarge, info.Problem);
    }

    [Fact]
    public async Task A_tiny_file_claiming_900_megapixels_is_refused_fast_without_decoding()
    {
        using var self = Process.GetCurrentProcess();
        var before = self.PrivateMemorySize64;
        var timer = Stopwatch.StartNew();
        var info = await new PictureInspector().InspectAsync(_fx.File(P.HugePng));
        Assert.Equal(PdfProblem.TooLarge, info.Problem);
        Assert.True(timer.ElapsedMilliseconds < 2000, $"took {timer.ElapsedMilliseconds} ms");
        self.Refresh();
        Assert.True(self.PrivateMemorySize64 - before < 200L * 1024 * 1024, "memory grew as if decoded");
        Assert.True(new FileInfo(_fx.File(P.HugePng)).Length < 200);
    }

    [Fact]
    public async Task Many_files_listed_at_once_all_come_back()
    {
        var inspector = new PictureInspector();
        var names = Enumerable.Repeat(P.Good.Select(g => g.Name), 5).SelectMany(n => n).ToList();
        var infos = await Task.WhenAll(names.Select(n => inspector.InspectAsync(_fx.File(n))));
        Assert.All(infos, i => Assert.Equal(PdfProblem.None, i.Problem));
    }

    [Fact]
    public void Truncated_and_corrupt_pictures_cannot_be_decoded_and_never_hang()
    {
        foreach (var name in (string[])[P.Truncated, P.TruncatedPng, P.Corrupt])
        {
            var timer = Stopwatch.StartNew();
            var outcome = PictureFolder.RunSta(() =>
            {
                using var picture = PictureFile.Open(_fx.File(name), out var problem);
                if (picture is null) return "open: " + problem;
                try { picture.Decode(0, 800, 800, mono: false); return "decoded"; }
                catch (Exception) { return "decode failed"; }
            });
            Assert.True(outcome is "decode failed" || outcome.StartsWith("open: "), $"{name}: {outcome}");
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), $"{name} took {timer.Elapsed}");
        }
    }

    [Fact]
    public void Decoding_never_goes_above_the_asked_size_and_keeps_the_shape()
    {
        var (w, h, wide) = PictureFolder.RunSta(() =>
        {
            using var picture = PictureFile.Open(_fx.File(P.Jpg), out _)!;
            var small = picture.Decode(0, 400, 400, mono: false);
            var big = picture.Decode(0, 10_000, 10_000, mono: false); // never more than the picture has
            return (small.Width, small.Height, big.Width);
        });
        Assert.Equal(400, w);
        Assert.Equal(300, h);
        Assert.Equal(1600, wide);
    }

    [Fact]
    public void Exif_orientation_turns_the_phone_photo_upright_and_its_page_is_tall()
    {
        var (size, page, pixels) = PictureFolder.RunSta(() =>
        {
            using var picture = PictureFile.Open(_fx.File(P.Exif), out _)!;
            var decoded = picture.Decode(0, 1200, 1600, mono: true);
            return (picture.PixelSize(0), picture.PageSizeMm(0), decoded);
        });
        Assert.Equal((1200, 1600), size);
        Assert.True(page.HeightMm > page.WidthMm);
        // The dark bar of seed 10 (even: left side) is near the top-left of the upright picture.
        Assert.True(Grey(pixels, 300, 190) < 80, "the bar is not where the upright picture has it");
        Assert.True(Grey(pixels, 900, 190) > 200);
    }

    [Fact]
    public void Transparent_areas_print_on_white_and_half_see_through_blue_is_lighter()
    {
        var pixels = PictureFolder.RunSta(() =>
        {
            using var picture = PictureFile.Open(_fx.File(P.Transparent), out _)!;
            return picture.Decode(0, 900, 900, mono: false);
        });
        var at = (5 * 900 + 5) * 4;
        Assert.Equal([255, 255, 255], pixels.Bgrx[at..(at + 3)]); // fully transparent corner
        var blue = (400 * 900 + 800) * 4; // seed 11 (odd): blue block on the right
        Assert.InRange(pixels.Bgrx[blue + 2], 130, 150); // red: 30 at half alpha on white = about 142
        Assert.InRange(pixels.Bgrx[blue], 220, 232);     // blue: 200 at half alpha on white = about 227
    }

    [Fact]
    public void Black_and_white_gives_grey_pixels()
    {
        var pixels = PictureFolder.RunSta(() =>
        {
            using var picture = PictureFile.Open(_fx.File(P.Jpg), out _)!;
            return picture.Decode(0, 800, 600, mono: true);
        });
        for (var i = 0; i < pixels.Bgrx.Length; i += 4 * 97)
            Assert.True(pixels.Bgrx[i] == pixels.Bgrx[i + 1] && pixels.Bgrx[i + 1] == pixels.Bgrx[i + 2]);
    }

    /// <summary>The eight EXIF orientations on a 3 x 2 picture with a different value in every pixel.</summary>
    [Theory]
    [InlineData(1, 3, 2, new[] { 0, 1, 2, 3, 4, 5 })]
    [InlineData(2, 3, 2, new[] { 2, 1, 0, 5, 4, 3 })]
    [InlineData(3, 3, 2, new[] { 5, 4, 3, 2, 1, 0 })]
    [InlineData(4, 3, 2, new[] { 3, 4, 5, 0, 1, 2 })]
    [InlineData(5, 2, 3, new[] { 0, 3, 1, 4, 2, 5 })]
    [InlineData(6, 2, 3, new[] { 3, 0, 4, 1, 5, 2 })]
    [InlineData(7, 2, 3, new[] { 5, 2, 4, 1, 3, 0 })]
    [InlineData(8, 2, 3, new[] { 2, 5, 1, 4, 0, 3 })]
    public void Exif_orientations_follow_the_standard(int orientation, int w, int h, int[] expected)
    {
        // Stored: row 0 = 0 1 2, row 1 = 3 4 5 (value in the blue byte).
        var stored = new byte[3 * 2 * 4];
        for (var i = 0; i < 6; i++) stored[i * 4] = (byte)i;
        var shown = PictureFile.Orient(new PicturePixels(stored, 3, 2), orientation, rotate: false);
        Assert.Equal((w, h), (shown.Width, shown.Height));
        Assert.Equal(expected, Enumerable.Range(0, 6).Select(i => (int)shown.Bgrx[i * 4]));
    }

    [Fact]
    public void A_quarter_turn_is_clockwise_like_pdf_pages()
    {
        var stored = new byte[3 * 2 * 4];
        for (var i = 0; i < 6; i++) stored[i * 4] = (byte)i;
        var turned = PictureFile.Orient(new PicturePixels(stored, 3, 2), 1, rotate: true);
        Assert.Equal((2, 3), (turned.Width, turned.Height));
        Assert.Equal([3, 0, 4, 1, 5, 2], Enumerable.Range(0, 6).Select(i => (int)turned.Bgrx[i * 4])); // same as EXIF 6
    }

    [Fact]
    public async Task The_file_inspector_sends_each_kind_to_its_reader()
    {
        var office = _fx.File("letter.docx");
        File.WriteAllText(office, "x");
        var emptyOffice = _fx.File("empty.xlsx");
        File.WriteAllBytes(emptyOffice, []);
        var inspector = new FileInspector(new PdfiumInspector(), new PictureInspector());
        Assert.Equal(3, (await inspector.InspectAsync(_fx.File(P.Tiff3))).PageCount);
        var info = await inspector.InspectAsync(office);
        Assert.Equal((PdfProblem.None, 0), (info.Problem, info.PageCount));
        Assert.Equal(PdfProblem.EmptyFile, (await inspector.InspectAsync(emptyOffice)).Problem);
        Assert.Equal(PdfProblem.NotFound, (await inspector.InspectAsync(_fx.File("gone.pptx"))).Problem);
    }

    [Fact]
    public async Task The_engine_refuses_bad_pictures_before_any_job()
    {
        var engine = new WindowsPrintEngine(new FakePrinterCatalog());
        foreach (var (name, code) in new[] { (P.Empty, PrintErrorCode.CannotOpenFile), (P.PdfNamedJpg, PrintErrorCode.CannotOpenFile),
                     (P.HugePng, PrintErrorCode.PictureTooLarge), (P.Truncated, PrintErrorCode.CannotOpenFile),
                     (P.TruncatedPng, PrintErrorCode.CannotOpenFile), (P.TextNamedPng, PrintErrorCode.CannotOpenFile) })
        {
            var r = await engine.PrintFileAsync(new PrintRequest(_fx.File(name), FakePrinterCatalog.Canon), null, default).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(PrintOutcome.NotSent, r.Outcome);
            Assert.Equal(code, r.ErrorCode);
            Assert.DoesNotContain(":\\", r.Message);
        }
        Assert.Equal("This picture is too large to print.", PrintMessages.For(PrintErrorCode.PictureTooLarge));
    }

    private static int Grey(PicturePixels p, int x, int y) => p.Bgrx[(y * p.Width + x) * 4];
}

/// <summary>
/// Picture round trips: ONLY Microsoft Print to PDF, ONLY to files in the temp folder (same rules as the PDF spooler tests).
/// </summary>
[Trait("Category", "Spooler")]
[Collection("spooler")]
public class PictureSpoolerTests : IClassFixture<PictureFolder>
{
    private readonly PictureFolder _fx;
    private readonly string _printer;
    private readonly WindowsPrintEngine _engine = new(new WindowsPrinterCatalog());

    public PictureSpoolerTests(PictureFolder fx)
    {
        _fx = fx;
        _printer = WindowsPrinterCatalog.FindPrintToPdf() ?? "";
    }

    private PrintRequest Request(string name, Func<PrintRequest, PrintRequest>? change = null)
    {
        Assert.True(WindowsPrinterCatalog.IsPrintToPdf(_printer)); // safety: never anything else
        var r = new PrintRequest(_fx.File(name), _printer) { OutputFile = _fx.File("out-" + Guid.NewGuid().ToString("N")[..6] + ".pdf") };
        return change?.Invoke(r) ?? r;
    }

    [SpoolerFact]
    public async Task Every_test_picture_prints_with_the_right_pages_paper_and_placement()
    {
        var results = new List<PictureCheck.Result>();
        foreach (var picture in P.Good)
            results.Add(await PictureCheck.RoundTripAsync(_engine, Request(picture.Name), picture, picture.Name == P.Transparent)
                .WaitAsync(TimeSpan.FromSeconds(120)));
        foreach (var r in results)
            Assert.True(r.Pass, $"{r.Name}: pages {r.OutputPages}/{r.ExpectedPages} {r.Problem} " +
                                string.Join("; ", r.Pages.Select(p => $"{p.Actual.WidthMm:0}x{p.Actual.HeightMm:0} sim {p.Similarity:0.000} blank {p.Blank:0.000} wrong {p.Wrong:0.000}")));
    }

    [SpoolerFact]
    public async Task Truncated_and_corrupt_pictures_are_not_sent_and_leave_no_output()
    {
        foreach (var name in (string[])[P.Truncated, P.TruncatedPng, P.Corrupt])
        {
            var request = Request(name);
            var r = await _engine.PrintFileAsync(request, null, default).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.Equal(PrintOutcome.NotSent, r.Outcome);
            Assert.Equal(PrintErrorCode.CannotOpenFile, r.ErrorCode);
            Assert.False(File.Exists(request.OutputFile));
        }
    }

    [SpoolerFact]
    public async Task A_fixed_paper_and_actual_size_are_used()
    {
        var caps = await new WindowsPrinterCatalog().GetCapabilitiesAsync(_printer);
        var a4 = caps.PaperSizes.First(p => PaperNames.Describe(new PageSize(p.WidthMm, p.HeightMm)) == "A4");
        var request = Request(P.Small, r => r with { PaperMode = PaperMode.Fixed, FixedPaperName = a4.Name, Scaling = ScalingMode.ActualSize });
        var result = await _engine.PrintFileAsync(request, null, default).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(PrintOutcome.Sent, result.Outcome);
        Assert.True(await PrintCheck.WaitForFileAsync(request.OutputFile!, TimeSpan.FromSeconds(60)));
        using var pdf = PdfFile.Open(request.OutputFile!, out _)!;
        var size = pdf.PageSizes[0];
        Assert.Equal("A4", PaperNames.Describe(size));
        Assert.True(size.WidthMm > size.HeightMm); // the 120 x 90 picture is wide: the sheet is turned
        // Actual size at 96 dpi: 120 px = 31.75 mm wide, so most of the page is white (Fit to page would fill it).
        var grey = pdf.RenderGray(0, 297, 210)!;
        Assert.True(grey.Count(g => g < 250) / (double)grey.Length < 0.05);
    }

    [SpoolerFact]
    public async Task Black_and_white_pictures_come_out_grey()
    {
        var request = Request(P.Jpg, r => r with { Colour = ColourMode.BlackAndWhite });
        Assert.Equal(PrintOutcome.Sent, (await _engine.PrintFileAsync(request, null, default).WaitAsync(TimeSpan.FromSeconds(60))).Outcome);
        Assert.True(await PrintCheck.WaitForFileAsync(request.OutputFile!, TimeSpan.FromSeconds(60)));
        using var pdf = PdfFile.Open(request.OutputFile!, out _)!;
        Assert.True(PrintCheck.Colourfulness(pdf, 0) < 2, $"colourfulness {PrintCheck.Colourfulness(pdf, 0):0.0}");
    }

    [SpoolerFact]
    public async Task Copies_of_a_three_frame_tiff_repeat_all_frames()
    {
        var request = Request(P.Tiff3, r => r with { Copies = 2, CopiesMode = CopiesMode.Repeat });
        var result = await _engine.PrintFileAsync(request, null, default).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(6, result.PagesSent);
        Assert.True(await PrintCheck.WaitForFileAsync(request.OutputFile!, TimeSpan.FromSeconds(60)));
        using var pdf = PdfFile.Open(request.OutputFile!, out _)!;
        Assert.Equal(6, pdf.PageCount);
    }

    /// <summary>100 12-megapixel photos in a row: memory must stay flat (the first 10 warm up).</summary>
    [SpoolerFact]
    public async Task Memory_stays_flat_over_100_pictures()
    {
        var folder = _fx.File("many");
        var files = PictureFolder.RunSta(() => P.MakeMany(folder, 100));
        var (memory, seconds) = await PictureCheck.SoakAsync(files, _fx.File("many-out"));
        var afterWarmUp = memory[9];
        Assert.True(memory.Max() - afterWarmUp < 150, $"memory grew from {afterWarmUp:0} MB to {memory.Max():0} MB");
        Assert.True(memory[^1] - afterWarmUp < 100, $"memory ended at {memory[^1]:0} MB after {afterWarmUp:0} MB");
        File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FolderToPaper.Tests", "picture-soak.txt"),
            $"first {memory[0]:0} MB, 10th {afterWarmUp:0} MB, highest {memory.Max():0} MB, last {memory[^1]:0} MB; " +
            $"seconds per picture average {seconds.Average():0.00}, slowest {seconds.Max():0.00}\n" + string.Join(",", memory.Select(m => m.ToString("0"))));
    }
}
