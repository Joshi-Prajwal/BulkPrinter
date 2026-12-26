namespace FolderToPaper.Core;

/// <summary>A paper from the printer's list that fits a page, and whether it must be used sideways.</summary>
public sealed record PaperMatch(PaperSizeInfo Paper, bool Landscape, bool Exact, double ErrorMm);

public static class PaperMatcher
{
    public const double ToleranceMm = 3;
    public const double ExactMm = 0.6;

    /// <summary>
    /// Finds the printer paper for a page (sizes in mm), in either orientation, within about 3 mm.
    /// An exact match wins over a near one; on a tie the printer's own order wins. Null if none fits.
    /// </summary>
    public static PaperMatch? Match(PageSize page, IReadOnlyList<PaperSizeInfo> papers, double tolerance = ToleranceMm)
    {
        PaperMatch? best = null;
        var landscapePage = page.WidthMm > page.HeightMm + 0.1;
        foreach (var paper in papers)
        {
            if (paper.WidthMm <= 0 || paper.HeightMm <= 0)
                continue;
            // The sheet is used upright for an upright page and sideways for a wide page.
            var (sheetW, sheetH) = Upright(paper);
            var (w, h) = landscapePage ? (sheetH, sheetW) : (sheetW, sheetH);
            var error = Math.Max(Math.Abs(page.WidthMm - w), Math.Abs(page.HeightMm - h));
            if (error > tolerance)
                continue;
            if (best is null || error < best.ErrorMm - 0.01)
                best = new PaperMatch(paper, landscapePage, error <= ExactMm, error);
        }
        return best;
    }

    /// <summary>Paper given as wide (for example 420 x 297) is turned upright for matching.</summary>
    private static (double W, double H) Upright(PaperSizeInfo p) =>
        p.WidthMm <= p.HeightMm ? (p.WidthMm, p.HeightMm) : (p.HeightMm, p.WidthMm);
}

/// <summary>The printer sheet as the driver reports it, in device pixels (GetDeviceCaps).</summary>
public sealed record DeviceSheet(
    double PhysicalWidth, double PhysicalHeight,
    double OffsetX, double OffsetY,
    double PrintableWidth, double PrintableHeight,
    double DpiX, double DpiY);

/// <summary>Where to draw a page, in device pixels relative to the printable area's top-left corner.
/// Rotate: draw the page turned 90 degrees (the sheet's orientation differs from the page's).</summary>
public sealed record Placement(int X, int Y, int Width, int Height, double Scale, bool Rotate, bool Scaled);

public static class PagePlacement
{
    /// <summary>
    /// Centres the page on the sheet. ActualSize keeps 100% (parts outside the printable area are cut by the printer).
    /// FitToPrintableArea shrinks only when the centred page would be cut by the hardware margins; it never enlarges.
    /// <paramref name="enlarge"/> (pictures, "Fit to page" only): also enlarges a small page to fill the printable area.
    /// </summary>
    public static Placement Place(PageSize page, DeviceSheet sheet, ScalingMode mode, bool enlarge = false)
    {
        var pageW = page.WidthMm / 25.4 * sheet.DpiX;
        var pageH = page.HeightMm / 25.4 * sheet.DpiY;

        // If the driver gave a sheet in the other orientation, turn the page instead of shrinking it a lot.
        var rotate = (pageW > pageH * 1.001) != (sheet.PhysicalWidth > sheet.PhysicalHeight * 1.001)
                     && Math.Abs(pageW - pageH) > 1;
        if (rotate)
        {
            pageW = page.HeightMm / 25.4 * sheet.DpiX;
            pageH = page.WidthMm / 25.4 * sheet.DpiY;
        }

        // Centre of the sheet, measured from the printable area's corner.
        var centreX = sheet.PhysicalWidth / 2 - sheet.OffsetX;
        var centreY = sheet.PhysicalHeight / 2 - sheet.OffsetY;

        var scale = 1.0;
        if (mode == ScalingMode.FitToPrintableArea)
        {
            // Largest size that, centred on the sheet, stays inside the printable area.
            var maxW = 2 * Math.Min(centreX, sheet.PrintableWidth - centreX);
            var maxH = 2 * Math.Min(centreY, sheet.PrintableHeight - centreY);
            var fit = Math.Min(maxW / pageW, maxH / pageH);
            scale = enlarge ? fit : Math.Min(1.0, fit);
        }

        var w = pageW * scale;
        var h = pageH * scale;
        return new Placement(
            (int)Math.Round(centreX - w / 2), (int)Math.Round(centreY - h / 2),
            (int)Math.Round(w), (int)Math.Round(h),
            scale, rotate, Scaled: scale < 0.999);
    }
}

/// <summary>One sheet side to print: a page of the file, or a blank side (to keep copies apart in duplex).</summary>
public sealed record PlannedSheet(int PageIndex, PageSize Size, PaperSizeInfo? Paper, bool Landscape, bool FitToDefaultPaper)
{
    public bool IsBlank => PageIndex < 0;
}

public sealed record PrintPlan
{
    public IReadOnlyList<PlannedSheet> Sheets { get; init; } = [];
    public int DriverCopies { get; init; } = 1;
    public int RepeatCount { get; init; } = 1;
    public bool Collate { get; init; } = true;
    public DuplexMode Duplex { get; init; }
    public ColourMode Colour { get; init; }
    public int PaperChanges { get; init; }
    public IReadOnlyList<string> Adjustments { get; init; } = [];
    public PrintErrorCode Error { get; init; }
    public string? Message { get; init; }
    public bool IsOk => Error == PrintErrorCode.None;
}

/// <summary>Pure rules that turn a request + the file's pages + the printer's abilities into what we send.</summary>
public static class PrintPlanner
{
    public static PrintPlan Create(PrintRequest request, IReadOnlyList<PageSize> pages, PrinterCapabilities caps,
        PaperSizeInfo? defaultPaper)
    {
        if (request.Copies < 1 || request.Copies > 999)
            return Fail(PrintErrorCode.InvalidOptions);
        if (pages.Count == 0)
            return Fail(PrintErrorCode.CannotOpenFile);
        // Without the driver's paper list we cannot match paper; do not guess.
        if (!caps.IsKnown)
            return Fail(PrintErrorCode.PrinterUnavailable);

        // Use OptionRules so nothing the printer cannot do is sent to the driver.
        var asked = new PrintOptions(request.PrinterName, request.Copies, request.Duplex, request.Colour,
            request.PaperMode == PaperMode.Fixed ? request.FixedPaperName : null);
        var corrected = caps.IsKnown ? OptionRules.Correct(asked, caps) with { Copies = request.Copies } : asked;
        var adjustments = new List<string>();
        if (corrected.Duplex != asked.Duplex)
            adjustments.Add("Printed on one side: " + OptionRules.NoDuplexReason);
        if (corrected.Colour != asked.Colour)
            adjustments.Add("Printed in black and white: " + OptionRules.NoColourReason);

        // Copies: the driver if it says it can, else we repeat the pages ourselves.
        var driverCanCopy = caps.IsKnown && caps.MaxCopies >= request.Copies;
        var useDriver = request.CopiesMode switch
        {
            CopiesMode.Driver => true,
            CopiesMode.Repeat => false,
            _ => driverCanCopy || request.Copies == 1,
        };

        // Paper for each page.
        var papers = caps.PaperSizes;
        PaperSizeInfo? fixedPaper = null;
        if (request.PaperMode == PaperMode.Fixed)
        {
            fixedPaper = papers.FirstOrDefault(p => string.Equals(p.Name, request.FixedPaperName, StringComparison.OrdinalIgnoreCase));
            if (fixedPaper is null)
                return Fail(PrintErrorCode.PaperNotAvailable, request.FixedPaperName);
        }

        var sheets = new List<PlannedSheet>(pages.Count);
        for (var i = 0; i < pages.Count; i++)
        {
            var size = pages[i];
            var landscape = size.WidthMm > size.HeightMm + 0.1;
            if (fixedPaper is not null)
            {
                sheets.Add(new PlannedSheet(i, size, fixedPaper, landscape, false));
                continue;
            }
            var match = PaperMatcher.Match(size, papers);
            if (match is not null)
            {
                sheets.Add(new PlannedSheet(i, size, match.Paper, match.Landscape, false));
            }
            else if (request.WhenPaperMissing == MissingPaperAction.FitToDefaultPaper && defaultPaper is not null)
            {
                sheets.Add(new PlannedSheet(i, size, defaultPaper, landscape, FitToDefaultPaper: true));
            }
            else
            {
                return Fail(PrintErrorCode.PaperNotAvailable, PaperNames.Describe(size));
            }
        }

        var paperChanges = 0;
        for (var i = 1; i < sheets.Count; i++)
            if (!SamePaper(sheets[i - 1], sheets[i]))
                paperChanges++;

        var repeat = useDriver ? 1 : request.Copies;
        var all = new List<PlannedSheet>(sheets.Count * repeat);
        for (var copy = 0; copy < repeat; copy++)
        {
            all.AddRange(sheets);
            // In duplex, each copy must start on a new sheet, never on the back of the previous copy.
            if (copy < repeat - 1 && corrected.Duplex != DuplexMode.None && sheets.Count % 2 == 1)
                all.Add(sheets[^1] with { PageIndex = -1 });
        }

        return new PrintPlan
        {
            Sheets = all,
            DriverCopies = useDriver ? request.Copies : 1,
            RepeatCount = repeat,
            Collate = request.Collate,
            Duplex = corrected.Duplex,
            Colour = corrected.Colour,
            PaperChanges = paperChanges,
            Adjustments = adjustments,
        };
    }

    /// <summary>Consecutive sheets on the same paper and orientation, for printers that ignore paper changes inside a job.</summary>
    public static List<List<PlannedSheet>> SplitRuns(IReadOnlyList<PlannedSheet> sheets)
    {
        var runs = new List<List<PlannedSheet>>();
        foreach (var sheet in sheets)
        {
            if (runs.Count == 0 || !SamePaper(runs[^1][^1], sheet))
                runs.Add([]);
            runs[^1].Add(sheet);
        }
        return runs;
    }

    private static bool SamePaper(PlannedSheet a, PlannedSheet b) =>
        a.Paper?.Name == b.Paper?.Name && a.Landscape == b.Landscape;

    private static PrintPlan Fail(PrintErrorCode code, string? paper = null) =>
        new() { Error = code, Message = PrintMessages.For(code, paper) };
}

/// <summary>
/// Scripted engine for tests (step 04): returns the queued results in order (or Sent), records every request,
/// and can wait before answering.
/// </summary>
public sealed class FakePrintEngine : IPrintEngine
{
    private readonly Queue<PrintFileResult> _script = new();
    private readonly object _gate = new();

    public List<PrintRequest> Requests { get; } = [];
    public TimeSpan Delay { get; set; }
    public int MaxConcurrent { get; private set; }
    private int _running;

    public FakePrintEngine Then(PrintFileResult result)
    {
        lock (_gate) _script.Enqueue(result);
        return this;
    }

    public async Task<PrintFileResult> PrintFileAsync(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct)
    {
        PrintFileResult? scripted;
        lock (_gate)
        {
            Requests.Add(request);
            _running++;
            MaxConcurrent = Math.Max(MaxConcurrent, _running);
            scripted = _script.Count > 0 ? _script.Dequeue() : null;
        }
        try
        {
            if (Delay > TimeSpan.Zero)
                await Task.Delay(Delay, ct);
            var result = scripted ?? new PrintFileResult
            {
                Outcome = PrintOutcome.Sent, PagesSent = 1, Jobs = 1,
                DocumentName = Path.GetFileName(request.FilePath), SubmittedAtUtc = DateTime.UtcNow,
            };
            progress?.Report(new PrintProgress(result.PagesSent, result.PagesSent));
            return result;
        }
        catch (OperationCanceledException)
        {
            return PrintFileResult.NotSent(PrintErrorCode.Cancelled, Path.GetFileName(request.FilePath));
        }
        finally
        {
            lock (_gate) _running--;
        }
    }
}
