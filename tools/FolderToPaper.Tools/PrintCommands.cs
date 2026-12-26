using System.Diagnostics;
using System.Drawing.Printing;
using System.Globalization;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Printing;

namespace FolderToPaper.Tools;

/// <summary>Developer commands for the print engine. They print only to Microsoft Print to PDF as a file,
/// unless print-one gets --confirm-real.</summary>
public static class PrintCommands
{
    private static readonly FileLogger Log = new(Path.Combine(ToolPaths.DataFolder(), "tools.log"));

    // ---------- print-one ----------
    public static async Task<int> PrintOne(string[] args)
    {
        string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (args.Length < 2 || Arg("--printer") is not { } printer)
        {
            Console.WriteLine("Usage: print-one <file> --printer \"<name>\" [--copies N] [--duplex none|long|short] [--mono] " +
                              "[--paper match|<name>] [--scale actual|fit] [--render direct|bitmap] [--out <pdf>] [--confirm-real]");
            return 1;
        }
        var file = args[1];
        var output = Arg("--out");
        var isPdfPrinter = WindowsPrinterCatalog.IsPrintToPdf(printer);
        if (!args.Contains("--confirm-real") && !(isPdfPrinter && output is not null))
        {
            Console.WriteLine("Refused: without --confirm-real only Microsoft Print to PDF with --out <file> is allowed.");
            return 2;
        }
        if (isPdfPrinter && output is null)
        {
            Console.WriteLine("Refused: Microsoft Print to PDF needs --out <file> (otherwise Windows would ask where to save).");
            return 2;
        }

        var paper = Arg("--paper");
        var request = new PrintRequest(Path.GetFullPath(file), printer)
        {
            Copies = int.TryParse(Arg("--copies"), out var c) ? c : 1,
            Duplex = Arg("--duplex") switch { "long" => DuplexMode.LongEdge, "short" => DuplexMode.ShortEdge, _ => DuplexMode.None },
            Colour = args.Contains("--mono") ? ColourMode.BlackAndWhite : ColourMode.Colour,
            PaperMode = paper is null or "match" ? PaperMode.MatchEachFile : PaperMode.Fixed,
            FixedPaperName = paper is null or "match" ? null : paper,
            Scaling = Arg("--scale") == "actual" ? ScalingMode.ActualSize : ScalingMode.FitToPrintableArea,
            Render = Arg("--render") == "bitmap" ? RenderMode.Bitmap300 : RenderMode.DirectToPrinter,
            OutputFile = output is null ? null : Path.GetFullPath(output),
        };
        var engine = new WindowsPrintEngine(new WindowsPrinterCatalog(Log), Log);
        var progress = new Progress<PrintProgress>(p => Console.WriteLine($"  sent page {p.PagesSent} of {p.TotalPages}"));
        var result = await engine.PrintFileAsync(request, progress, CancellationToken.None);
        Console.WriteLine($"Outcome: {result.Outcome}  Error: {result.ErrorCode}  Pages sent: {result.PagesSent}  " +
                          $"Scaled: {result.ScaledPages}  Paper changes: {result.PaperChanges}  Jobs: {result.Jobs}  " +
                          $"Time: {result.Elapsed.TotalMilliseconds:0} ms");
        if (result.Message is not null) Console.WriteLine($"Message: {result.Message}");
        foreach (var a in result.Adjustments) Console.WriteLine($"Changed: {a}");
        using (var me = Process.GetCurrentProcess())
            Console.WriteLine($"Memory: peak working set {me.PeakWorkingSet64 / 1048576.0:0} MB, private {me.PrivateMemorySize64 / 1048576.0:0} MB (whole tool process)");
        if (output is not null && result.Outcome == PrintOutcome.Sent)
            Console.WriteLine(await PrintCheck.WaitForFileAsync(request.OutputFile!, TimeSpan.FromSeconds(60))
                ? $"Output: {request.OutputFile} ({new FileInfo(request.OutputFile!).Length:N0} bytes)"
                : "Output file did not appear within 60 s.");
        return result.Outcome == PrintOutcome.Sent ? 0 : 3;
    }

    // ---------- roundtrip ----------
    public static async Task<int> RoundTrip(string[] args)
    {
        var render = args.Contains("--bitmap") ? RenderMode.Bitmap300 : RenderMode.DirectToPrinter;
        var printer = WindowsPrinterCatalog.FindPrintToPdf();
        if (printer is null)
        {
            Console.WriteLine("SKIPPED: Microsoft Print to PDF is not installed on this PC.");
            return 4;
        }
        var work = Path.Combine(Path.GetTempPath(), "FolderToPaper", "roundtrip-" + Guid.NewGuid().ToString("N")[..8]);
        var fixtures = Path.Combine(work, "fixtures");
        FixtureMaker.MakeAll(fixtures);
        var catalog = new WindowsPrinterCatalog(Log);
        var caps = await catalog.GetCapabilitiesAsync(printer);
        var defaultPaper = DefaultPaper(printer);
        var engine = new WindowsPrintEngine(catalog, Log);
        Console.WriteLine($"Printer: {printer} (found by driver name)  Render: {render}  Default paper: {defaultPaper?.Name}");
        Console.WriteLine();

        string F(string name) => Path.Combine(fixtures, name);
        var cases = new (string File, MissingPaperAction Missing)[]
        {
            (FixtureMaker.Pages5, MissingPaperAction.Fail), (FixtureMaker.Pages20, MissingPaperAction.Fail),
            (FixtureMaker.Pages1, MissingPaperAction.Fail), (FixtureMaker.A4, MissingPaperAction.Fail),
            (FixtureMaker.A3, MissingPaperAction.Fail), (FixtureMaker.Letter, MissingPaperAction.Fail),
            (FixtureMaker.Landscape, MissingPaperAction.Fail), (FixtureMaker.MixedA4A3, MissingPaperAction.Fail),
            (FixtureMaker.Rotate90, MissingPaperAction.Fail), (FixtureMaker.CropBox, MissingPaperAction.FitToDefaultPaper),
            (FixtureMaker.Numbered20, MissingPaperAction.Fail),
        };

        Console.WriteLine($"| Fixture | Exp. pages | Out pages | Expected paper (mm) | Output paper (mm) | Min similarity | Scaled | Result |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|");
        var allPass = true;
        foreach (var (file, missing) in cases)
        {
            var info = await new PdfiumInspector().InspectAsync(F(file));
            var expected = PrintCheck.ExpectedSheets(info.PageSizes, caps.PaperSizes, defaultPaper);
            var request = new PrintRequest(F(file), printer)
            {
                Render = render, WhenPaperMissing = missing, OutputFile = Path.Combine(work, "out-" + file),
            };
            var r = await PrintCheck.RoundTripAsync(engine, request, expected, Enumerable.Range(0, expected.Count).ToList(), file);
            allPass &= r.Pass;
            Console.WriteLine($"| {file} | {r.ExpectedPages} | {r.OutputPages} | {Sizes(expected)} | {Sizes(r.Pages.Select(p => p.Actual))} | " +
                              $"{r.MinSimilarity:0.000} | {r.Print.ScaledPages} | {(r.Pass ? "PASS" : "FAIL " + r.Problem)} |");
        }

        // Controls: the picture check must clearly reject wrong pages and blank pages.
        using (var src = PdfFile.Open(F(FixtureMaker.Numbered20), out _))
        using (var outPdf = PdfFile.Open(Path.Combine(work, "out-" + FixtureMaker.Numbered20), out _))
        {
            if (src is not null && outPdf is not null)
            {
                double right = 1, wrong = 0;
                for (var i = 0; i < 20; i++)
                {
                    right = Math.Min(right, PrintCheck.Similarity(src, i, outPdf, i));
                    wrong = Math.Max(wrong, PrintCheck.Similarity(src, (i + 1) % 20, outPdf, i));
                }
                var srcPx = src.RenderGray(0, 248, 351)!;
                var blank = PrintCheck.Score(srcPx, Enumerable.Repeat((byte)255, srcPx.Length).ToArray());
                var best = PrintCheck.BestMatches(src, outPdf);
                var inOrder = best.Select((b, i) => b == i).Count(x => x);
                Console.WriteLine();
                Console.WriteLine($"Picture check controls (numbered-20): correct pages min {right:0.000}; " +
                                  $"wrong page (next page's number) max {wrong:0.000}; blank page {blank:0.000}. Pass threshold {PrintCheck.PassSimilarity}.");
                Console.WriteLine($"Order check (numbered-20): {inOrder} of 20 output pages look most like their own source page.");
                allPass &= inOrder == 20 && wrong < PrintCheck.PassSimilarity;
            }
        }

        await Findings(engine, catalog, printer, caps, defaultPaper, fixtures, work, render);
        TryDelete(work);
        Console.WriteLine();
        Console.WriteLine(allPass ? "ROUND TRIP: ALL PASS" : "ROUND TRIP: SOME FAILED");
        return allPass ? 0 : 5;
    }

    private static async Task Findings(WindowsPrintEngine engine, WindowsPrinterCatalog catalog, string printer,
        PrinterCapabilities caps, PaperSizeInfo? defaultPaper, string fixtures, string work, RenderMode render)
    {
        Console.WriteLine();
        Console.WriteLine("Driver behaviour findings (Microsoft Print to PDF):");
        Console.WriteLine($"- Driver reports: max copies {caps.MaxCopies}, both sides {(caps.CanDuplex ? "yes" : "no")}, colour {(caps.SupportsColour ? "yes" : "no")}, {caps.PaperSizes.Count} paper sizes.");
        var pages5 = Path.Combine(fixtures, FixtureMaker.Pages5);

        var numbered = Path.Combine(fixtures, FixtureMaker.Numbered20);
        using var numberedPdf = PdfFile.Open(numbered, out _);
        foreach (var copies in new[] { 2, 3 })
        {
            foreach (var mode in new[] { CopiesMode.Driver, CopiesMode.Repeat })
            {
                var outFile = Path.Combine(work, $"copies-{copies}-{mode}.pdf");
                var res = await engine.PrintFileAsync(new PrintRequest(numbered, printer)
                { Copies = copies, CopiesMode = mode, Render = render, OutputFile = outFile }, null, default);
                await PrintCheck.WaitForFileAsync(outFile, TimeSpan.FromSeconds(60));
                using var outPdf = PdfFile.Open(outFile, out _);
                var best = outPdf is null || numberedPdf is null ? [] : PrintCheck.BestMatches(numberedPdf, outPdf);
                var collated = Enumerable.Range(0, copies).SelectMany(_ => Enumerable.Range(0, 20)).ToArray();
                var uncollated = Enumerable.Range(0, 20).SelectMany(p => Enumerable.Repeat(p, copies)).ToArray();
                var order = best.SequenceEqual(collated) ? "collated (1-20, 1-20...)"
                    : best.SequenceEqual(uncollated) ? "NOT collated (1,1,2,2...)" : "other order";
                Console.WriteLine($"- Copies {copies}, mode {mode}: outcome {res.Outcome}, output has {outPdf?.PageCount} pages " +
                                  $"(one copy = 20), order: {order}.");
            }
        }

        var colourFile = Path.Combine(fixtures, FixtureMaker.Colour);
        foreach (var (label, mono, rendererGray) in new[] { ("colour", false, true), ("black and white, driver setting only", true, false), ("black and white (default: driver + grey rendering)", true, true) })
        {
            var e = new WindowsPrintEngine(catalog, Log) { GrayscaleInRenderer = rendererGray };
            var outFile = Path.Combine(work, $"colour-{mono}-{rendererGray}.pdf");
            var res = await e.PrintFileAsync(new PrintRequest(colourFile, printer)
            { Colour = mono ? ColourMode.BlackAndWhite : ColourMode.Colour, Render = render, OutputFile = outFile }, null, default);
            await PrintCheck.WaitForFileAsync(outFile, TimeSpan.FromSeconds(60));
            using var pdf = PdfFile.Open(outFile, out _);
            Console.WriteLine($"- Colour test page, {label}: outcome {res.Outcome}, colourfulness {(pdf is null ? double.NaN : PrintCheck.Colourfulness(pdf, 0)):0.0} (0 = grey).");
        }

        var duplex = await engine.PrintFileAsync(new PrintRequest(pages5, printer) { Duplex = DuplexMode.LongEdge, Render = render, OutputFile = Path.Combine(work, "duplex.pdf") }, null, default);
        Console.WriteLine($"- Both sides asked: outcome {duplex.Outcome}; changed: {string.Join("; ", duplex.Adjustments)}");

        var split = new WindowsPrintEngine(catalog, Log) { SplitPaperRuns = true };
        var mixedFile = Path.Combine(fixtures, FixtureMaker.MixedA4A3);
        var splitRes = await split.PrintFileAsync(new PrintRequest(mixedFile, printer) { Render = render, OutputFile = Path.Combine(work, "mixed-split.pdf") }, null, default);
        Console.WriteLine($"- Mixed A4 then A3 with SplitPaperRuns: outcome {splitRes.Outcome}, jobs {splitRes.Jobs} " +
                          "(print-to-file: each job overwrites the same output file, so only the last run remains).");
        _ = defaultPaper;
    }

    // ---------- render-compare ----------
    public static async Task<int> RenderCompare(string[] args)
    {
        var render = args.Contains("--bitmap") ? RenderMode.Bitmap300 : RenderMode.DirectToPrinter;
        var printer = WindowsPrinterCatalog.FindPrintToPdf();
        if (printer is null) { Console.WriteLine("SKIPPED: Microsoft Print to PDF is not installed."); return 4; }
        var work = Path.Combine(Path.GetTempPath(), "FolderToPaper", "render-" + Guid.NewGuid().ToString("N")[..8]);
        FixtureMaker.MakeAll(Path.Combine(work, "f"));
        var catalog = new WindowsPrinterCatalog(Log);
        var engine = new WindowsPrintEngine(catalog, Log);
        var proc = Process.GetCurrentProcess();

        foreach (var file in new[] { FixtureMaker.Pages1, FixtureMaker.Pages5, FixtureMaker.Pages20, FixtureMaker.Numbered20 })
        {
            var source = Path.Combine(work, "f", file);
            var output = Path.Combine(work, "out-" + file);
            var pages = (await new PdfiumInspector().InspectAsync(source)).PageCount;
            var r = await PrintCheck.RoundTripAsync(engine, new PrintRequest(source, printer) { Render = render, OutputFile = output },
                Enumerable.Repeat(new PageSize(210, 297), pages).ToList(), Enumerable.Range(0, pages).ToList(), file);

            // Sharpness: page text at 600 DPI, where a 300 DPI picture's soft edges lose points.
            double sharp = 1;
            using (var s = PdfFile.Open(source, out _))
            using (var o = PdfFile.Open(output, out _))
                if (s is not null && o is not null)
                    for (var i = 0; i < Math.Min(3, pages); i++)
                        sharp = Math.Min(sharp, PrintCheck.Sharpness(s, i, o, i));
            proc.Refresh();
            Console.WriteLine($"{render} | {file} | pages {pages} | engine {r.Print.Elapsed.TotalMilliseconds:0} ms " +
                              $"({r.Print.Elapsed.TotalMilliseconds / pages:0} ms/page, render {r.Print.RenderTime.TotalMilliseconds / pages:0.0} ms/page) | " +
                              $"until file ready {r.UntilFileReady.TotalMilliseconds:0} ms | output {r.OutputBytes / 1024.0:0} KB | " +
                              $"similarity {r.MinSimilarity:0.000}, sharpness 600dpi {sharp:0.000} | {(r.Pass ? "PASS" : "FAIL")}");
        }
        proc.Refresh();
        Console.WriteLine($"{render} | peak working set {proc.PeakWorkingSet64 / 1048576.0:0} MB | private now {proc.PrivateMemorySize64 / 1048576.0:0} MB");
        TryDelete(work);
        return 0;
    }

    // ---------- soak ----------
    public static async Task<int> Soak(string[] args)
    {
        var total = args.Length > 1 && int.TryParse(args[1], out var n) ? n : 200;
        var printer = WindowsPrinterCatalog.FindPrintToPdf();
        if (printer is null) { Console.WriteLine("SKIPPED: Microsoft Print to PDF is not installed."); return 4; }
        var work = Path.Combine(Path.GetTempPath(), "FolderToPaper", "soak-" + Guid.NewGuid().ToString("N")[..8]);
        FixtureMaker.MakeAll(Path.Combine(work, "f"));
        var source = Path.Combine(work, "f", FixtureMaker.Pages20);
        var engine = new WindowsPrintEngine(new WindowsPrinterCatalog(Log), Log);
        var proc = Process.GetCurrentProcess();

        string Mem(int pages)
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            proc.Refresh();
            return $"after {pages,4} pages: private {proc.PrivateMemorySize64 / 1048576.0:0.0} MB, working set {proc.WorkingSet64 / 1048576.0:0.0} MB, managed {GC.GetTotalMemory(false) / 1048576.0:0.0} MB, open PDFs {PdfFile.OpenDocuments}";
        }

        // One warm-up file first, so the numbers measure growth, not first-time loading.
        var warm = Path.Combine(work, "warm.pdf");
        await engine.PrintFileAsync(new PrintRequest(source, printer) { OutputFile = warm }, null, default);
        await PrintCheck.WaitForFileAsync(warm, TimeSpan.FromSeconds(60));
        Console.WriteLine(Mem(0));
        var sent = 0;
        var failed = 0;
        while (sent < total)
        {
            var output = Path.Combine(work, "soak.pdf");
            var r = await engine.PrintFileAsync(new PrintRequest(source, printer) { OutputFile = output }, null, default);
            if (r.Outcome != PrintOutcome.Sent) failed++;
            await PrintCheck.WaitForFileAsync(output, TimeSpan.FromSeconds(60));
            File.Delete(output);
            sent += r.PagesSent;
            if (sent % 100 == 0) Console.WriteLine(Mem(sent));
        }
        Console.WriteLine($"Files not sent: {failed}");
        TryDelete(work);
        return failed == 0 ? 0 : 6;
    }

    // ---------- render-png ----------
    /// <summary>render-png <pdf> <page 1-based> <dpi> <out.png> [cropTopMm]: look at a page as a picture.</summary>
    public static unsafe int RenderPng(string[] args)
    {
        using var pdf = PdfFile.Open(args[1], out var problem);
        if (pdf is null) { Console.WriteLine($"Cannot open: {problem}"); return 1; }
        var page = int.Parse(args[2], CultureInfo.InvariantCulture) - 1;
        var dpi = double.Parse(args[3], CultureInfo.InvariantCulture);
        var cropMm = args.Length > 5 ? double.Parse(args[5], CultureInfo.InvariantCulture) : 0;
        var size = pdf.PageSizes[page];
        var (w, h) = ((int)(size.WidthMm / 25.4 * dpi), (int)(size.HeightMm / 25.4 * dpi));
        var keep = cropMm > 0 ? Math.Min(h, (int)(cropMm / 25.4 * dpi)) : h;
        using var bmp = new System.Drawing.Bitmap(w, keep, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        pdf.RenderBitmap(page, w, h, 0, false, false, (buffer, stride) =>
        {
            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, keep), System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
            for (var y = 0; y < keep; y++)
                Buffer.MemoryCopy((byte*)buffer + (long)y * stride, (byte*)data.Scan0 + (long)y * data.Stride, data.Stride, w * 4);
            bmp.UnlockBits(data);
        });
        bmp.Save(args[4], System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine($"Saved {args[4]} ({w} x {keep})");
        return 0;
    }

    public static PaperSizeInfo? DefaultPaper(string printer)
    {
        var p = new PrinterSettings { PrinterName = printer }.DefaultPageSettings.PaperSize;
        return new PaperSizeInfo(p.PaperName.Trim(), PrinterClassifier.HundredthsInchToMm(p.Width), PrinterClassifier.HundredthsInchToMm(p.Height));
    }

    private static string Sizes(IEnumerable<PageSize> sizes) =>
        string.Join(", ", sizes.Select(s => $"{s.WidthMm.ToString("0", CultureInfo.InvariantCulture)}x{s.HeightMm.ToString("0", CultureInfo.InvariantCulture)}")
            .GroupBy(x => x).Select(g => g.Count() > 1 ? $"{g.Count()}x {g.Key}" : g.Key));

    public static void TryDelete(string dir)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Note: could not remove {dir}: {ex.Message}");
        }
    }
}
