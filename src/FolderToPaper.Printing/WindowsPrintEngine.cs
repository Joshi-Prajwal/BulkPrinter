using System.Diagnostics;
using System.Drawing.Printing;
using System.IO;
using System.Runtime;
using System.Runtime.InteropServices;
using FolderToPaper.Core;
using FolderToPaper.Pdf;

namespace FolderToPaper.Printing;

/// <summary>
/// Prints one file as one Windows print job (or one job per paper run, see <see cref="SplitPaperRuns"/>).
/// PrintDocument + StandardPrintController (no dialog, no progress window). The file is a printable source
/// (<see cref="IPrintSource"/>): a PDF, whose pages PDFium draws straight onto the printer's device context (or as a
/// 300 DPI bitmap in compatibility mode), or a picture, drawn as a bitmap of at most about 300 DPI. Office files arrive
/// here already turned into a PDF by the job runner. One print path and one set of options for all of them.
/// Runs on its own background thread. Every exception becomes a result; none escapes.
///
/// Outcome rules: NotSent only if no job was started with the spooler. Sent only when the job was
/// closed (EndDoc) without error. Anything that goes wrong after the job started is Unknown.
/// </summary>
public sealed class WindowsPrintEngine : IPrintEngine
{
    private readonly IPrinterCatalog _catalog;
    private readonly FileLogger? _log;

    public WindowsPrintEngine(IPrinterCatalog catalog, FileLogger? log = null)
    {
        _catalog = catalog;
        _log = log;
    }

    /// <summary>One job per run of pages on the same paper (for drivers that ignore paper changes inside a job).</summary>
    public bool SplitPaperRuns { get; init; }

    /// <summary>
    /// Black and white: PDFium draws in grey as well as telling the driver (default true), so the result is grey
    /// even when a driver ignores the colour setting. False is only for testing what the driver alone does.
    /// </summary>
    public bool GrayscaleInRenderer { get; init; } = true;

    public Task<PrintFileResult> PrintFileAsync(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct)
    {
        var done = new TaskCompletionSource<PrintFileResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            PrintFileResult result;
            try
            {
                result = Print(request, progress, ct);
            }
            catch (Exception ex)
            {
                // Print() already turns exceptions into results; this is the last safety net.
                _log?.Error("Unexpected error in the print engine.", ex);
                result = new PrintFileResult
                {
                    Outcome = PrintOutcome.Unknown, ErrorCode = PrintErrorCode.Unknown,
                    Message = PrintMessages.CheckPrinter, DocumentName = SafeName(request.FilePath),
                };
            }
            done.TrySetResult(result);
        })
        {
            IsBackground = true, // never keeps the app alive after the window closes
            Name = "FolderToPaper print",
        };
        thread.SetApartmentState(ApartmentState.STA); // some printer drivers expect STA
        thread.Start();
        return done.Task;
    }

    private PrintFileResult Print(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct)
    {
        if (FileKinds.Of(request.FilePath) != FileKind.Picture)
            return PrintSource(request, progress, ct, picture: false);
        try
        {
            return PrintSource(request, progress, ct, picture: true);
        }
        finally
        {
            // A picture's pixels are large arrays: give the memory back after each file so a long run stays flat.
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect();
        }
    }

    private PrintFileResult PrintSource(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct, bool picture)
    {
        var timer = Stopwatch.StartNew();
        var name = request.DocumentName ?? SafeName(request.FilePath);

        if (ct.IsCancellationRequested)
            return PrintFileResult.NotSent(PrintErrorCode.Cancelled, name);
        if (request.Copies < 1 || request.Copies > 999)
            return PrintFileResult.NotSent(PrintErrorCode.InvalidOptions, name);

        // Never fall back to the default printer: an empty or unknown name is an error.
        var printer = string.IsNullOrWhiteSpace(request.PrinterName) ? null
            : _catalog.GetPrinters().FirstOrDefault(p => string.Equals(p.Name, request.PrinterName, StringComparison.OrdinalIgnoreCase));
        if (printer is null)
            return PrintFileResult.NotSent(PrintErrorCode.PrinterNotFound, name);
        var status = _catalog.GetStatus(printer.Name);
        if (status is PrinterStatus.Offline or PrinterStatus.Error)
            return PrintFileResult.NotSent(PrintErrorCode.PrinterUnavailable, name);

        using var source = OpenSource(request.FilePath, picture, out var problem);
        if (source is null)
            return PrintFileResult.NotSent(problem switch
            {
                PdfProblem.NeedsPassword => PrintErrorCode.NeedsPassword,
                PdfProblem.Busy => PrintErrorCode.FileBusy,
                PdfProblem.NotFound => PrintErrorCode.FileMissing,
                PdfProblem.TooLarge when picture => PrintErrorCode.PictureTooLarge,
                _ => PrintErrorCode.CannotOpenFile,
            }, name);

        var caps = _catalog.GetCapabilitiesAsync(printer.Name, ct).GetAwaiter().GetResult();
        if (source is PictureSource pictureSource)
            return PrintPicture(request, pictureSource, printer.Name, caps, progress, ct, name, timer);

        // Plan first (pure rules): wrong options or missing paper fail here, before any driver is touched.
        var plan = PrintPlanner.Create(request, source.PageSizes, caps, defaultPaper: null);
        if (!plan.IsOk && !(plan.Error == PrintErrorCode.PaperNotAvailable && request.WhenPaperMissing == MissingPaperAction.FitToDefaultPaper))
            return PrintFileResult.NotSent(plan.Error, name) with { Message = plan.Message };

        PrinterSettings settings;
        try
        {
            settings = new PrinterSettings { PrinterName = printer.Name };
            if (!settings.IsValid)
                return PrintFileResult.NotSent(PrintErrorCode.PrinterNotFound, name);
        }
        catch (Exception ex)
        {
            _log?.Error($"Could not open settings of printer '{printer.Name}'.", ex);
            return PrintFileResult.NotSent(PrintErrorCode.PrinterUnavailable, name);
        }

        if (!plan.IsOk)
        {
            // "Fit to the default paper" needs the driver's default paper.
            var defaultPaper = Try(() => ToInfo(settings.DefaultPageSettings.PaperSize));
            plan = PrintPlanner.Create(request, source.PageSizes, caps, defaultPaper);
            if (!plan.IsOk)
                return PrintFileResult.NotSent(plan.Error, name) with { Message = plan.Message };
        }
        return PrintPlanned(settings, source, request, plan, progress, ct, name, printer.Name, timer);
    }

    /// <summary>
    /// Pictures: every page on one paper, the printer's current default paper ("Match each file") or the chosen paper,
    /// each page turned to the picture's shape. The first page is decoded before the job starts, so a damaged picture
    /// fails with nothing sent.
    /// </summary>
    private PrintFileResult PrintPicture(PrintRequest request, PictureSource source, string printerName, PrinterCapabilities caps,
        IProgress<PrintProgress>? progress, CancellationToken ct, string name, Stopwatch timer)
    {
        PrinterSettings settings;
        try
        {
            settings = new PrinterSettings { PrinterName = printerName };
            if (!settings.IsValid)
                return PrintFileResult.NotSent(PrintErrorCode.PrinterNotFound, name);
        }
        catch (Exception ex)
        {
            _log?.Error($"Could not open settings of printer '{printerName}'.", ex);
            return PrintFileResult.NotSent(PrintErrorCode.PrinterUnavailable, name);
        }

        var paper = request.PaperMode == PaperMode.Fixed ? request.FixedPaperName
            : Try(() => settings.DefaultPageSettings.PaperSize.PaperName.Trim());
        if (string.IsNullOrWhiteSpace(paper))
            return PrintFileResult.NotSent(PrintErrorCode.PaperNotAvailable, name);
        var plan = PrintPlanner.Create(request with { PaperMode = PaperMode.Fixed, FixedPaperName = paper, WhenPaperMissing = MissingPaperAction.Fail },
            source.PageSizes, caps, defaultPaper: null);
        if (!plan.IsOk)
            return PrintFileResult.NotSent(plan.Error, name) with { Message = plan.Message };

        var mono = plan.Colour == ColourMode.BlackAndWhite;
        var first = source.Prepare(plan.Sheets[0], request.Scaling, mono);
        if (first != PrintErrorCode.None)
            return PrintFileResult.NotSent(first, name);
        return PrintPlanned(settings, source, request, plan, progress, ct, name, printerName, timer);
    }

    private PrintFileResult PrintPlanned(PrinterSettings settings, IPrintSource source, PrintRequest request, PrintPlan plan,
        IProgress<PrintProgress>? progress, CancellationToken ct, string name, string printerName, Stopwatch timer)
    {
        var jobs = SplitPaperRuns ? PrintPlanner.SplitRuns(plan.Sheets) : [plan.Sheets.ToList()];
        var state = new JobState(source, request, plan, progress, ct, plan.Sheets.Count);
        var jobsDone = 0;
        foreach (var job in jobs)
        {
            var outcome = RunJob(settings, job, state, name);
            if (outcome != PrintOutcome.Sent)
            {
                // A later job failing after earlier ones were sent: some pages may be out already.
                var anythingOut = state.AnyJobStarted && (jobsDone > 0 || outcome == PrintOutcome.Unknown);
                RemoveAbortedOutput(request.OutputFile, printerName);
                var code = state.Cancelled ? PrintErrorCode.Cancelled
                    : state.RenderFailed ? PrintErrorCode.RenderFailed
                    : state.Error ?? PrintErrorCode.Unknown;
                return Result(state, anythingOut ? PrintOutcome.Unknown : PrintOutcome.NotSent, code, name, timer, jobsDone,
                    anythingOut ? PrintMessages.CheckPrinter : PrintMessages.For(code));
            }
            jobsDone++;
        }
        return Result(state, PrintOutcome.Sent, PrintErrorCode.None, name, timer, jobsDone, null);
    }

    private sealed class JobState(IPrintSource source, PrintRequest request, PrintPlan plan, IProgress<PrintProgress>? progress,
        CancellationToken ct, int totalSheets)
    {
        public IPrintSource Source { get; } = source;
        public PrintRequest Request { get; } = request;
        public PrintPlan Plan { get; } = plan;
        public IProgress<PrintProgress>? Progress { get; } = progress;
        public CancellationToken Ct { get; } = ct;
        public int TotalSheets { get; } = totalSheets;
        public int SheetsSent;
        public int Scaled;
        public bool Cancelled;
        public bool RenderFailed;
        public bool AnyJobStarted;
        public PrintErrorCode? Error;
        public DateTime? SubmittedAtUtc;
        public TimeSpan RenderTime;
    }

    /// <summary>Prints one job. Returns NotSent if the spooler job never started, Unknown if it broke after starting.</summary>
    private PrintOutcome RunJob(PrinterSettings baseSettings, List<PlannedSheet> sheets, JobState s, string name)
    {
        var started = false;
        var next = 0;
        using var document = new PrintDocument
        {
            DocumentName = name, // shown in the Windows print queue; step 07 matches by name and time
            PrintController = new StandardPrintController(),
        };

        var paperByName = new Dictionary<string, PaperSize>(StringComparer.OrdinalIgnoreCase);
        foreach (PaperSize p in baseSettings.PaperSizes)
            paperByName.TryAdd(p.PaperName.Trim(), p);

        var settings = document.PrinterSettings;
        settings.PrinterName = baseSettings.PrinterName;
        settings.Copies = (short)s.Plan.DriverCopies;
        settings.Collate = s.Plan.Collate;
        settings.Duplex = s.Plan.Duplex switch
        {
            DuplexMode.LongEdge => Duplex.Vertical,    // DMDUP_VERTICAL: long-edge binding
            DuplexMode.ShortEdge => Duplex.Horizontal, // DMDUP_HORIZONTAL: short-edge binding
            _ => Duplex.Simplex,
        };
        if (s.Request.OutputFile is { } output)
        {
            // Test mode: the job goes through the spooler to Microsoft Print to PDF and is written to this file.
            // A full path in PrintFileName becomes DOCINFO.lpszOutput, so the driver shows no "Save as" dialog.
            settings.PrintToFile = true;
            settings.PrintFileName = Path.GetFullPath(output);
            DeleteOutput(output);
        }

        void ApplyPage(PageSettings page, PlannedSheet sheet)
        {
            if (sheet.Paper is not null && paperByName.TryGetValue(sheet.Paper.Name, out var paper))
                page.PaperSize = paper;
            page.Landscape = sheet.Landscape;
            page.Color = s.Plan.Colour == ColourMode.Colour;
        }

        ApplyPage(document.DefaultPageSettings, sheets[0]);

        document.QueryPageSettings += (_, e) =>
        {
            if (!started)
            {
                // QueryPageSettings runs after StartDoc: from here on the spooler has a job.
                started = true;
                s.AnyJobStarted = true;
                s.SubmittedAtUtc ??= DateTime.UtcNow;
            }
            ApplyPage(e.PageSettings, sheets[next]);
        };

        document.PrintPage += (_, e) =>
        {
            if (s.Ct.IsCancellationRequested)
            {
                s.Cancelled = true;
                e.Cancel = true; // AbortDoc: the spooler drops the job
                return;
            }
            var sheet = sheets[next];
            if (!sheet.IsBlank && !DrawPage(e, sheet, s))
            {
                s.RenderFailed = true;
                e.Cancel = true;
                return;
            }
            next++;
            s.SheetsSent++;
            s.Progress?.Report(new PrintProgress(s.SheetsSent, s.TotalSheets));
            e.HasMorePages = next < sheets.Count;
        };

        try
        {
            document.Print();
        }
        catch (Exception ex)
        {
            _log?.Error($"Printing '{name}' failed {(started ? "after" : "before")} the job started.", ex);
            s.Error = started ? PrintErrorCode.Unknown : ex is InvalidPrinterException ? PrintErrorCode.PrinterNotFound : PrintErrorCode.PrinterUnavailable;
            return started ? PrintOutcome.Unknown : PrintOutcome.NotSent;
        }

        if (s.Cancelled || s.RenderFailed)
        {
            // The job was aborted. Pages already handed to the spooler may have printed on a real printer.
            return s.SheetsSent > 0 || started ? PrintOutcome.Unknown : PrintOutcome.NotSent;
        }
        if (!started)
        {
            s.Error = PrintErrorCode.Unknown;
            return PrintOutcome.NotSent;
        }
        return PrintOutcome.Sent;
    }

    private bool DrawPage(PrintPageEventArgs e, PlannedSheet sheet, JobState s)
    {
        var hdc = e.Graphics!.GetHdc();
        var render = Stopwatch.StartNew();
        try
        {
            var device = Gdi.ReadSheet(hdc);
            var mono = GrayscaleInRenderer && s.Plan.Colour == ColourMode.BlackAndWhite;
            var ok = s.Source.Draw(hdc, device, sheet, s.Request, mono, out var scaled);
            if (scaled)
                s.Scaled++; // counted, never silent
            return ok;
        }
        catch (Exception ex)
        {
            _log?.Error($"Drawing page {sheet.PageIndex + 1} failed.", ex);
            return false;
        }
        finally
        {
            s.RenderTime += render.Elapsed;
            e.Graphics.ReleaseHdc(hdc);
        }
    }

    private static PrintFileResult Result(JobState s, PrintOutcome outcome, PrintErrorCode code, string name, Stopwatch timer,
        int jobs, string? message) => new()
        {
            Outcome = outcome,
            ErrorCode = code,
            Message = message,
            PagesSent = s.SheetsSent,
            ScaledPages = s.Scaled,
            PaperChanges = s.Plan.PaperChanges,
            Jobs = jobs,
            DocumentName = name,
            SubmittedAtUtc = s.SubmittedAtUtc,
            Elapsed = timer.Elapsed,
            RenderTime = s.RenderTime,
            Adjustments = s.Plan.Adjustments,
        };

    private static PaperSizeInfo ToInfo(PaperSize p) => new(p.PaperName.Trim(),
        PrinterClassifier.HundredthsInchToMm(p.Width), PrinterClassifier.HundredthsInchToMm(p.Height));

    private T? Try<T>(Func<T> f) where T : class
    {
        try { return f(); }
        catch (Exception ex) { _log?.Warn("Driver did not report a value.", ex); return null; }
    }

    /// <summary>
    /// Test mode only. After AbortDoc, Microsoft Print to PDF still creates the target file (0 bytes) while the spooler
    /// removes the job, which can be after our first delete (seen in the spooler test on 2026-11-12). So wait until the
    /// printer's queue is empty (at most 10 s), then delete again.
    /// </summary>
    private void RemoveAbortedOutput(string? output, string printerName)
    {
        if (output is null)
            return;
        DeleteOutput(output);
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(10) && WindowsPrinterCatalog.JobCount(printerName) > 0)
            Thread.Sleep(200);
        Thread.Sleep(300); // the driver closes the file just after the job leaves the queue
        DeleteOutput(output);
    }

    private void DeleteOutput(string? output)
    {
        if (output is null)
            return;
        try
        {
            if (File.Exists(output))
                File.Delete(output);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Warn("Could not remove a half-written print-to-file output.", ex);
        }
    }

    private static string SafeName(string path)
    {
        try { return Path.GetFileName(path); }
        catch (ArgumentException) { return "document.pdf"; }
    }

    private IPrintSource? OpenSource(string path, bool picture, out PdfProblem problem)
    {
        if (picture)
        {
            var file = PictureFile.Open(path, out problem, _log);
            return file is null ? null : new PictureSource(file, _log);
        }
        var pdf = PdfFile.Open(path, out problem, _log);
        return pdf is null ? null : new PdfSource(pdf);
    }
}

/// <summary>What the engine prints from: page sizes for the plan, and drawing one sheet onto the printer.</summary>
internal interface IPrintSource : IDisposable
{
    IReadOnlyList<PageSize> PageSizes { get; }

    /// <summary>Draws the sheet's page on the printer's device context. False when it could not be drawn.</summary>
    bool Draw(IntPtr hdc, DeviceSheet device, PlannedSheet sheet, PrintRequest request, bool mono, out bool scaled);
}

/// <summary>A PDF: PDFium draws each page (the step 03 code, unchanged).</summary>
internal sealed class PdfSource(PdfFile pdf) : IPrintSource
{
    public IReadOnlyList<PageSize> PageSizes => pdf.PageSizes;

    public bool Draw(IntPtr hdc, DeviceSheet device, PlannedSheet sheet, PrintRequest request, bool mono, out bool scaled)
    {
        var scaling = sheet.FitToDefaultPaper ? ScalingMode.FitToPrintableArea : request.Scaling;
        var place = PagePlacement.Place(sheet.Size, device, scaling);
        scaled = place.Scaled;
        var rotate = place.Rotate ? 1 : 0;

        if (request.Render == RenderMode.DirectToPrinter)
            return pdf.RenderToDevice(sheet.PageIndex, hdc, place.X, place.Y, place.Width, place.Height, rotate, mono);

        // Compatibility mode: a 300 DPI picture of the page, stretched to the same place.
        var bw = Math.Max(1, (int)Math.Round(place.Width / device.DpiX * 300));
        var bh = Math.Max(1, (int)Math.Round(place.Height / device.DpiY * 300));
        var drawn = false;
        var ok = pdf.RenderBitmap(sheet.PageIndex, bw, bh, rotate, mono, printing: true, (buffer, stride) =>
            drawn = Gdi.DrawBgrx(hdc, place.X, place.Y, place.Width, place.Height, buffer, stride, bw, bh));
        return ok && drawn;
    }

    public void Dispose() => pdf.Dispose();
}

/// <summary>
/// A picture: each frame is one page. "Fit to page" fits it inside the printable area and centres it, enlarging small
/// pictures too (PDF pages are only ever shrunk). "Actual size" uses the picture's DPI and shrinks only if it would be
/// cut off. Pixels are decoded at no more than about 300 DPI of the printed size, one page at a time.
/// </summary>
internal sealed class PictureSource(PictureFile file, FileLogger? log) : IPrintSource
{
    public const double MaxDpi = 300;

    private (int Page, bool Rotate, bool Mono)? _key;
    private PicturePixels? _pixels;

    public IReadOnlyList<PageSize> PageSizes { get; } = Enumerable.Range(0, file.PageCount).Select(file.PageSizeMm).ToList();

    /// <summary>
    /// Decodes the first page before the job starts, on a pretend sheet of the planned paper with no margins.
    /// None when it worked; otherwise why nothing was sent.
    /// </summary>
    public PrintErrorCode Prepare(PlannedSheet first, ScalingMode scaling, bool mono)
    {
        if (file.TooLarge(first.PageIndex))
            return PrintErrorCode.PictureTooLarge;
        var paper = first.Paper!;
        var (pw, ph) = paper.WidthMm <= paper.HeightMm ? (paper.WidthMm, paper.HeightMm) : (paper.HeightMm, paper.WidthMm);
        if (first.Landscape) (pw, ph) = (ph, pw);
        var w = pw / 25.4 * MaxDpi;
        var h = ph / 25.4 * MaxDpi;
        var sheet = new DeviceSheet(w, h, 0, 0, w, h, MaxDpi, MaxDpi);
        return Load(first.PageIndex, Place(first, sheet, scaling), sheet, mono) ? PrintErrorCode.None : PrintErrorCode.CannotOpenFile;
    }

    public bool Draw(IntPtr hdc, DeviceSheet device, PlannedSheet sheet, PrintRequest request, bool mono, out bool scaled)
    {
        scaled = false; // fitting a picture to the page is what was asked for, not a silent change
        var place = Place(sheet, device, request.Scaling);
        if (!Load(sheet.PageIndex, place, device, mono) || _pixels is not { } p)
            return false;
        return Gdi.DrawBgrx(hdc, place.X, place.Y, place.Width, place.Height, Pin(p, out var handle), p.Stride, p.Width, p.Height)
               & Free(handle);
    }

    private static Placement Place(PlannedSheet sheet, DeviceSheet device, ScalingMode scaling) =>
        PagePlacement.Place(sheet.Size, device, ScalingMode.FitToPrintableArea, enlarge: scaling == ScalingMode.FitToPrintableArea);

    /// <summary>Decodes the page unless the same page (same turn and colour) is already decoded (copies, or Prepare).</summary>
    private bool Load(int page, Placement place, DeviceSheet device, bool mono)
    {
        var key = (page, place.Rotate, mono);
        if (_key == key && _pixels is not null)
            return true;
        _pixels = null; // only one page in memory at a time
        _key = null;
        try
        {
            // At most about 300 DPI of the printed size (as shown, before the quarter turn).
            var (drawnW, drawnH) = place.Rotate ? (place.Height, place.Width) : (place.Width, place.Height);
            var maxW = Math.Max(1, (int)Math.Round(drawnW / device.DpiX * MaxDpi));
            var maxH = Math.Max(1, (int)Math.Round(drawnH / device.DpiY * MaxDpi));
            _pixels = file.Decode(page, maxW, maxH, mono, place.Rotate);
            _key = key;
            return true;
        }
        catch (Exception ex)
        {
            log?.Warn($"Picture page {page + 1} could not be decoded.", ex);
            return false;
        }
    }

    private static IntPtr Pin(PicturePixels p, out GCHandle handle)
    {
        handle = GCHandle.Alloc(p.Bgrx, GCHandleType.Pinned);
        return handle.AddrOfPinnedObject();
    }

    private static bool Free(GCHandle handle)
    {
        handle.Free();
        return true;
    }

    public void Dispose()
    {
        _pixels = null;
        file.Dispose();
    }
}

/// <summary>GDI calls for the printer device context.</summary>
internal static class Gdi
{
    private const int HorzRes = 8, VertRes = 10, LogPixelsX = 88, LogPixelsY = 90;
    private const int PhysicalWidth = 110, PhysicalHeight = 111, PhysicalOffsetX = 112, PhysicalOffsetY = 113;
    private const uint SrcCopy = 0x00CC0020;
    private const int Halftone = 4;

    [DllImport("gdi32.dll")] private static extern int GetDeviceCaps(IntPtr hdc, int index);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr hdc, int x, int y, IntPtr previous);
    [DllImport("gdi32.dll")]
    private static extern int StretchDIBits(IntPtr hdc, int xDest, int yDest, int wDest, int hDest,
        int xSrc, int ySrc, int wSrc, int hSrc, IntPtr bits, ref BitmapInfoHeader info, uint usage, uint rop);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    /// <summary>Sheet size, hardware margins and resolution, all in device pixels.</summary>
    public static DeviceSheet ReadSheet(IntPtr hdc) => new(
        GetDeviceCaps(hdc, PhysicalWidth), GetDeviceCaps(hdc, PhysicalHeight),
        GetDeviceCaps(hdc, PhysicalOffsetX), GetDeviceCaps(hdc, PhysicalOffsetY),
        GetDeviceCaps(hdc, HorzRes), GetDeviceCaps(hdc, VertRes),
        GetDeviceCaps(hdc, LogPixelsX), GetDeviceCaps(hdc, LogPixelsY));

    /// <summary>Draws a 32-bit top-down BGRx bitmap stretched into the destination rectangle.</summary>
    public static bool DrawBgrx(IntPtr hdc, int x, int y, int w, int h, IntPtr bits, int stride, int bw, int bh)
    {
        var header = new BitmapInfoHeader
        {
            Size = Marshal.SizeOf<BitmapInfoHeader>(),
            Width = stride / 4,
            Height = -bh, // negative = top-down rows, as PDFium writes them
            Planes = 1,
            BitCount = 32,
        };
        SetStretchBltMode(hdc, Halftone);
        SetBrushOrgEx(hdc, 0, 0, IntPtr.Zero);
        return StretchDIBits(hdc, x, y, w, h, 0, 0, bw, bh, bits, ref header, 0, SrcCopy) != 0;
    }
}
