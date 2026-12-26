using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Tools;
using F = FolderToPaper.Tools.FixtureMaker;

namespace FolderToPaper.Printing.Tests;

public sealed class EngineFixtures : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FolderToPaper.Tests", "engine-" + Guid.NewGuid().ToString("N")[..8]);
    public EngineFixtures() => FixtureMaker.MakeAll(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => PrintCommands.TryDelete(Path);
}

/// <summary>
/// Error cases. Nothing here can print: the pretend printers do not exist in Windows, and every case
/// stops before a print job could start.
/// </summary>
public class PrintEngineErrorTests : IClassFixture<EngineFixtures>
{
    private readonly EngineFixtures _fx;
    private readonly WindowsPrintEngine _fakeEngine = new(new FakePrinterCatalog());

    public PrintEngineErrorTests(EngineFixtures fx) => _fx = fx;

    private Task<PrintFileResult> Print(string file, string printer, Func<PrintRequest, PrintRequest>? change = null, CancellationToken ct = default)
    {
        var request = new PrintRequest(_fx.File(file), printer);
        return _fakeEngine.PrintFileAsync(change?.Invoke(request) ?? request, null, ct).WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static void AssertNotSent(PrintFileResult r, PrintErrorCode code)
    {
        Assert.Equal(PrintOutcome.NotSent, r.Outcome);
        Assert.Equal(code, r.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(r.Message));
        Assert.DoesNotContain("Exception", r.Message);
        Assert.DoesNotContain(@":\", r.Message); // no file paths in messages
        Assert.Equal(0, r.PagesSent);
    }

    [Theory]
    [InlineData(F.Empty, PrintErrorCode.CannotOpenFile)]
    [InlineData(F.Damaged, PrintErrorCode.CannotOpenFile)]
    [InlineData(F.NotAPdf, PrintErrorCode.CannotOpenFile)]
    [InlineData(F.UserPassword, PrintErrorCode.NeedsPassword)]
    [InlineData("deleted-after-listing.pdf", PrintErrorCode.FileMissing)]
    public async Task Files_that_cannot_be_opened_are_not_sent(string file, PrintErrorCode code)
    {
        AssertNotSent(await Print(file, FakePrinterCatalog.Canon), code);
    }

    [Fact]
    public async Task File_deleted_after_listing_is_not_sent()
    {
        var copy = _fx.File("will-be-deleted.pdf");
        File.Copy(_fx.File(F.A4), copy);
        File.Delete(copy);
        AssertNotSent(await Print("will-be-deleted.pdf", FakePrinterCatalog.Canon), PrintErrorCode.FileMissing);
    }

    [Fact]
    public async Task File_locked_by_another_program_is_busy_and_not_sent()
    {
        var copy = _fx.File("locked.pdf");
        File.Copy(_fx.File(F.A4), copy, overwrite: true);
        using (new FileStream(copy, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            AssertNotSent(await Print("locked.pdf", FakePrinterCatalog.Canon), PrintErrorCode.FileBusy);
        // Once the other program lets go, the file opens again: the engine gets past the file to the Windows
        // printer check, which fails because the pretend printer is not installed.
        AssertNotSent(await Print("locked.pdf", FakePrinterCatalog.Canon), PrintErrorCode.PrinterNotFound);
    }

    [Fact]
    public async Task Printer_that_does_not_exist_is_not_found()
    {
        var real = new WindowsPrintEngine(new WindowsPrinterCatalog());
        var r = await real.PrintFileAsync(new PrintRequest(_fx.File(F.A4), "FolderToPaper test: no such printer"), null, default);
        AssertNotSent(r, PrintErrorCode.PrinterNotFound);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Empty_printer_name_never_falls_back_to_the_default_printer(string name)
    {
        var real = new WindowsPrintEngine(new WindowsPrinterCatalog());
        AssertNotSent(await real.PrintFileAsync(new PrintRequest(_fx.File(F.A4), name), null, default), PrintErrorCode.PrinterNotFound);
    }

    [Fact]
    public async Task Offline_printer_is_not_sent_to()
    {
        AssertNotSent(await Print(F.A4, FakePrinterCatalog.NetworkOffline), PrintErrorCode.PrinterUnavailable);
    }

    [Fact]
    public async Task Paper_the_printer_lacks_fails_with_a_plain_message()
    {
        var r = await Print(F.A3, FakePrinterCatalog.Konica);
        AssertNotSent(r, PrintErrorCode.PaperNotAvailable);
        Assert.Equal("This printer does not have A3 paper.", r.Message);
    }

    [Fact]
    public async Task Mixed_file_fails_if_any_page_needs_missing_paper()
    {
        AssertNotSent(await Print(F.MixedA4A3, FakePrinterCatalog.Konica), PrintErrorCode.PaperNotAvailable);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(1000)]
    public async Task Invalid_copies_are_refused(int copies)
    {
        AssertNotSent(await Print(F.A4, FakePrinterCatalog.Canon, r => r with { Copies = copies }), PrintErrorCode.InvalidOptions);
    }

    [Fact]
    public async Task Already_cancelled_is_not_sent()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        AssertNotSent(await Print(F.A4, FakePrinterCatalog.Canon, null, cts.Token), PrintErrorCode.Cancelled);
    }

    [Fact]
    public async Task Pretend_printer_that_windows_does_not_know_is_not_found_and_nothing_is_open_after()
    {
        var before = PdfFile.OpenDocuments;
        AssertNotSent(await Print(F.A4, FakePrinterCatalog.Canon), PrintErrorCode.PrinterNotFound);
        Assert.Equal(before, PdfFile.OpenDocuments);
    }
}

/// <summary>Opt-in: runs only with tools\run-tests.ps1 -Spooler (sets FOLDERTOPAPER_SPOOLER_TESTS=1).</summary>
public sealed class SpoolerFactAttribute : FactAttribute
{
    public SpoolerFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("FOLDERTOPAPER_SPOOLER_TESTS") != "1")
            Skip = "Spooler test: run tools\\run-tests.ps1 -Spooler to print to Microsoft Print to PDF (as a file).";
        else if (WindowsPrinterCatalog.FindPrintToPdf() is null)
            Skip = "Microsoft Print to PDF is not installed on this PC, so spooler tests cannot run.";
    }
}

/// <summary>
/// Real spooler tests. They print ONLY to Microsoft Print to PDF, found by its driver name, ALWAYS to a file
/// in the temp folder. They never use the default printer and never a physical printer.
/// </summary>
[Trait("Category", "Spooler")]
[Collection("spooler")]
public class SpoolerTests : IClassFixture<EngineFixtures>
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(120); // a "Save as" dialog would hang: fail instead
    private readonly EngineFixtures _fx;
    private readonly string _printer;
    private readonly WindowsPrintEngine _engine = new(new WindowsPrinterCatalog());

    public SpoolerTests(EngineFixtures fx)
    {
        _fx = fx;
        _printer = WindowsPrinterCatalog.FindPrintToPdf() ?? "";
    }

    private string Out(string name) => _fx.File("out-" + Guid.NewGuid().ToString("N")[..6] + "-" + name);

    private async Task<PrintCheck.CheckResult> RoundTrip(string file, RenderMode render = RenderMode.DirectToPrinter)
    {
        Assert.True(WindowsPrinterCatalog.IsPrintToPdf(_printer)); // safety: never anything else
        var info = await new PdfiumInspector().InspectAsync(_fx.File(file));
        var caps = await new WindowsPrinterCatalog().GetCapabilitiesAsync(_printer);
        var expected = PrintCheck.ExpectedSheets(info.PageSizes, caps.PaperSizes, null);
        var request = new PrintRequest(_fx.File(file), _printer) { Render = render, OutputFile = Out(file) };
        return await PrintCheck.RoundTripAsync(_engine, request, expected, Enumerable.Range(0, expected.Count).ToList(), file)
            .WaitAsync(Limit);
    }

    [SpoolerFact]
    public async Task Five_page_a4_prints_completely()
    {
        var r = await RoundTrip(F.Pages5);
        Assert.True(r.Pass, $"{r.Problem} pages {r.OutputPages} similarity {r.MinSimilarity:0.000}");
        Assert.NotNull(r.Print.SubmittedAtUtc);
        Assert.Equal("pages-5.pdf", r.Print.DocumentName);
    }

    [SpoolerFact]
    public async Task Mixed_a4_then_a3_keeps_each_paper_in_one_job()
    {
        var r = await RoundTrip(F.MixedA4A3);
        Assert.True(r.Pass, r.Problem);
        Assert.Equal(1, r.Print.Jobs);
        Assert.Equal(1, r.Print.PaperChanges);
        Assert.InRange(r.Pages[1].Actual.HeightMm, 418, 422);
    }

    [SpoolerFact]
    public async Task Landscape_and_rotated_pages_come_out_wide()
    {
        foreach (var file in new[] { F.Landscape, F.Rotate90 })
        {
            var r = await RoundTrip(file);
            Assert.True(r.Pass, $"{file}: {r.Problem}");
            Assert.True(r.Pages[0].Actual.WidthMm > r.Pages[0].Actual.HeightMm);
        }
    }

    [SpoolerFact]
    public async Task Bitmap_mode_prints_correctly_too()
    {
        var r = await RoundTrip(F.Numbered20, RenderMode.Bitmap300);
        Assert.True(r.Pass, $"{r.Problem} similarity {r.MinSimilarity:0.000}");
    }

    [SpoolerFact]
    public async Task Two_copies_give_two_collated_sets()
    {
        var output = Out("copies.pdf");
        var r = await _engine.PrintFileAsync(new PrintRequest(_fx.File(F.Numbered20), _printer) { Copies = 2, OutputFile = output }, null, default).WaitAsync(Limit);
        Assert.Equal(PrintOutcome.Sent, r.Outcome);
        Assert.True(await PrintCheck.WaitForFileAsync(output, TimeSpan.FromSeconds(60)));
        using var src = PdfFile.Open(_fx.File(F.Numbered20), out _)!;
        using var outPdf = PdfFile.Open(output, out _)!;
        Assert.Equal(40, outPdf.PageCount);
        Assert.Equal(Enumerable.Range(0, 20).Concat(Enumerable.Range(0, 20)), PrintCheck.BestMatches(src, outPdf));
    }

    [SpoolerFact]
    public async Task Black_and_white_output_is_grey()
    {
        var output = Out("mono.pdf");
        var r = await _engine.PrintFileAsync(new PrintRequest(_fx.File(F.Colour), _printer) { Colour = ColourMode.BlackAndWhite, OutputFile = output }, null, default).WaitAsync(Limit);
        Assert.Equal(PrintOutcome.Sent, r.Outcome);
        Assert.True(await PrintCheck.WaitForFileAsync(output, TimeSpan.FromSeconds(60)));
        using var pdf = PdfFile.Open(output, out _)!;
        Assert.True(PrintCheck.Colourfulness(pdf, 0) < 1);
    }

    [SpoolerFact]
    public async Task Cancel_in_the_middle_aborts_the_job_and_leaves_no_output()
    {
        var output = Out("cancel.pdf");
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p => { if (p.PagesSent == 5) cts.Cancel(); });
        var r = await _engine.PrintFileAsync(new PrintRequest(_fx.File(F.Numbered20), _printer) { OutputFile = output }, progress, cts.Token).WaitAsync(Limit);
        Assert.Equal(PrintErrorCode.Cancelled, r.ErrorCode);
        Assert.Equal(PrintOutcome.Unknown, r.Outcome); // pages were already handed to the spooler: never retried by itself
        Assert.InRange(r.PagesSent, 5, 6);
        Assert.Equal(PrintMessages.CheckPrinter, r.Message);
        await Task.Delay(3000);
        if (File.Exists(output))
        {
            var length = new FileInfo(output).Length;
            using var leftover = PdfFile.Open(output, out var problem);
            Assert.Fail($"half-written output left behind: {length} bytes, " +
                        (leftover is null ? $"not a readable PDF ({problem})" : $"readable PDF with {leftover.PageCount} pages"));
        }
        Assert.True(await QueueEmptyAsync(), "the aborted job should not stay in the queue");
    }

    [SpoolerFact]
    public async Task Queue_is_empty_after_printing()
    {
        var r = await RoundTrip(F.Pages1);
        Assert.True(r.Pass);
        Assert.True(await QueueEmptyAsync());
    }

    private async Task<bool> QueueEmptyAsync()
    {
        for (var i = 0; i < 60; i++)
        {
            if (WindowsPrinterCatalog.JobCount(_printer) == 0)
                return true;
            await Task.Delay(500);
        }
        return false;
    }

    /// <summary>Reports on the print thread itself (Progress&lt;T&gt; would post later), so cancel lands mid-file.</summary>
    private sealed class SyncProgress(Action<PrintProgress> action) : IProgress<PrintProgress>
    {
        public void Report(PrintProgress value) => action(value);
    }
}
