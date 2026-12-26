using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

public class PaperMatcherTests
{
    private static readonly PaperSizeInfo A4 = new("A4", 210, 297);
    private static readonly PaperSizeInfo A3 = new("A3", 297, 420);
    private static readonly PaperSizeInfo Letter = new("Letter", 215.9, 279.4);
    private static readonly PaperSizeInfo[] Papers = [Letter, A4, A3];

    [Fact]
    public void Exact_a4_upright()
    {
        var m = PaperMatcher.Match(new PageSize(210, 297), Papers)!;
        Assert.Equal("A4", m.Paper.Name);
        Assert.False(m.Landscape);
        Assert.True(m.Exact);
    }

    [Fact]
    public void Wide_a4_page_uses_a4_sideways()
    {
        var m = PaperMatcher.Match(new PageSize(297, 210), Papers)!;
        Assert.Equal("A4", m.Paper.Name);
        Assert.True(m.Landscape);
    }

    [Fact]
    public void Near_size_within_3_mm_matches_but_is_not_exact()
    {
        var m = PaperMatcher.Match(new PageSize(212.5, 299.5), Papers)!;
        Assert.Equal("A4", m.Paper.Name);
        Assert.False(m.Exact);
        Assert.Null(PaperMatcher.Match(new PageSize(214, 301), [A4])); // 4 mm off
    }

    [Fact]
    public void Exact_match_wins_over_a_near_match_listed_first()
    {
        var near = new PaperSizeInfo("Almost A4", 211.5, 298.5);
        Assert.Equal("A4", PaperMatcher.Match(new PageSize(210, 297), [near, A4])!.Paper.Name);
    }

    [Fact]
    public void On_a_tie_the_printers_order_wins()
    {
        var userDefined = new PaperSizeInfo("User-Defined", 210, 297);
        Assert.Equal("A4", PaperMatcher.Match(new PageSize(210, 297), [A4, userDefined])!.Paper.Name);
    }

    [Fact]
    public void Paper_listed_wide_is_matched_too()
    {
        var wideA3 = new PaperSizeInfo("A3 wide", 420, 297);
        Assert.Equal("A3 wide", PaperMatcher.Match(new PageSize(297, 420), [wideA3])!.Paper.Name);
    }

    [Fact]
    public void No_match_gives_null()
    {
        Assert.Null(PaperMatcher.Match(new PageSize(150, 200), Papers));
        Assert.Null(PaperMatcher.Match(new PageSize(297, 420), [A4, Letter]));
    }
}

public class PagePlacementTests
{
    // A4 at 600 DPI: 4961 x 7016 pixels.
    private static DeviceSheet A4At600(double margin = 0, double marginLeft = -1) => new(
        4961, 7016, marginLeft < 0 ? margin : marginLeft, margin,
        4961 - (marginLeft < 0 ? margin : marginLeft) - margin, 7016 - 2 * margin, 600, 600);

    [Fact]
    public void Actual_size_without_margins_fills_the_sheet()
    {
        var p = PagePlacement.Place(new PageSize(210, 297), A4At600(), ScalingMode.ActualSize);
        Assert.Equal((0, 0, 4961, 7016), (p.X, p.Y, p.Width, p.Height));
        Assert.False(p.Scaled);
        Assert.False(p.Rotate);
    }

    [Fact]
    public void Fit_shrinks_only_when_margins_would_cut_the_page()
    {
        // 4 mm hardware margins (about 94 px) all round.
        var sheet = A4At600(margin: 94);
        var p = PagePlacement.Place(new PageSize(210, 297), sheet, ScalingMode.FitToPrintableArea);
        Assert.True(p.Scaled);
        Assert.InRange(p.Scale, 0.96, 0.975);
        Assert.True(p.X >= 0 && p.Y >= 0);
        Assert.True(p.X + p.Width <= sheet.PrintableWidth + 1 && p.Y + p.Height <= sheet.PrintableHeight + 1);
    }

    [Fact]
    public void Fit_never_enlarges_a_small_page()
    {
        var p = PagePlacement.Place(new PageSize(148, 210), A4At600(margin: 94), ScalingMode.FitToPrintableArea);
        Assert.Equal(1.0, p.Scale);
        Assert.False(p.Scaled);
        // Centred on the sheet: sheet centre (2480, 3508) is (2386, 3414) from the printable corner.
        Assert.Equal(2386, p.X + p.Width / 2, 1.0);
        Assert.Equal(3414, p.Y + p.Height / 2, 1.0);
    }

    [Fact]
    public void Actual_size_keeps_100_percent_even_with_margins()
    {
        var p = PagePlacement.Place(new PageSize(210, 297), A4At600(margin: 94), ScalingMode.ActualSize);
        Assert.Equal(1.0, p.Scale);
        Assert.Equal(-94, p.X);
        Assert.Equal(4961, p.Width);
    }

    [Fact]
    public void Uneven_margins_still_centre_on_the_sheet_and_stay_printable()
    {
        var sheet = A4At600(margin: 50, marginLeft: 300);
        var p = PagePlacement.Place(new PageSize(210, 297), sheet, ScalingMode.FitToPrintableArea);
        var centreFromCorner = sheet.PhysicalWidth / 2 - sheet.OffsetX;
        Assert.Equal(centreFromCorner, p.X + p.Width / 2.0, 1.0);
        Assert.True(p.X >= 0);
    }

    [Fact]
    public void Wide_page_on_upright_sheet_is_turned_not_shrunk()
    {
        var p = PagePlacement.Place(new PageSize(297, 210), A4At600(), ScalingMode.FitToPrintableArea);
        Assert.True(p.Rotate);
        Assert.Equal(1.0, p.Scale);
        Assert.Equal((4961, 7016), (p.Width, p.Height));
    }

    [Fact]
    public void Wide_page_on_wide_sheet_is_not_turned()
    {
        var landscape = new DeviceSheet(7016, 4961, 0, 0, 7016, 4961, 600, 600);
        var p = PagePlacement.Place(new PageSize(297, 210), landscape, ScalingMode.ActualSize);
        Assert.False(p.Rotate);
        Assert.Equal((7016, 4961), (p.Width, p.Height));
    }
}

public class PrintPlannerTests
{
    private static readonly PaperSizeInfo A4 = new("A4", 210, 297);
    private static readonly PaperSizeInfo A3 = new("A3", 297, 420);
    private static readonly PaperSizeInfo Letter = new("Letter", 215.9, 279.4);
    private static readonly PageSize PA4 = new(210, 297);
    private static readonly PageSize PA3 = new(297, 420);

    private static readonly PrinterCapabilities ColourDuplex =
        new(true, [DuplexMode.LongEdge, DuplexMode.ShortEdge], true, [A4, A3, Letter], [], 999, false);
    private static readonly PrinterCapabilities MonoSimplexA4 = new(true, [], false, [A4, Letter], [], 999, false);
    private static readonly PrinterCapabilities OneCopyPdf = new(true, [], true, [A4, A3, Letter], [], 1, true);

    private static PrintRequest Req(int copies = 1) => new("x.pdf", "P") { Copies = copies };

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000)]
    public void Invalid_copies_are_refused(int copies)
    {
        var plan = PrintPlanner.Create(Req(copies), [PA4], ColourDuplex, null);
        Assert.Equal(PrintErrorCode.InvalidOptions, plan.Error);
        Assert.NotNull(plan.Message);
    }

    [Fact]
    public void Missing_paper_fails_with_a_plain_message()
    {
        var plan = PrintPlanner.Create(Req(), [PA4, PA3], MonoSimplexA4, null);
        Assert.Equal(PrintErrorCode.PaperNotAvailable, plan.Error);
        Assert.Equal("This printer does not have A3 paper.", plan.Message);
    }

    [Fact]
    public void Missing_paper_can_fit_to_the_default_paper()
    {
        var plan = PrintPlanner.Create(Req() with { WhenPaperMissing = MissingPaperAction.FitToDefaultPaper },
            [PA4, PA3], MonoSimplexA4, A4);
        Assert.True(plan.IsOk);
        Assert.False(plan.Sheets[0].FitToDefaultPaper);
        Assert.True(plan.Sheets[1].FitToDefaultPaper);
        Assert.Equal("A4", plan.Sheets[1].Paper!.Name);
    }

    [Fact]
    public void Unknown_printer_abilities_are_not_guessed()
    {
        Assert.Equal(PrintErrorCode.PrinterUnavailable, PrintPlanner.Create(Req(), [PA4], PrinterCapabilities.Unknown(), A4).Error);
    }

    [Fact]
    public void Unsupported_duplex_and_colour_are_not_sent_and_are_reported()
    {
        var plan = PrintPlanner.Create(Req() with { Duplex = DuplexMode.LongEdge, Colour = ColourMode.Colour }, [PA4], MonoSimplexA4, null);
        Assert.True(plan.IsOk);
        Assert.Equal(DuplexMode.None, plan.Duplex);
        Assert.Equal(ColourMode.BlackAndWhite, plan.Colour);
        Assert.Equal(2, plan.Adjustments.Count);
        Assert.Contains(plan.Adjustments, a => a.Contains("one side"));
    }

    [Fact]
    public void Each_page_gets_its_own_paper_and_changes_are_counted()
    {
        var plan = PrintPlanner.Create(Req(), [PA4, PA3, PA3, new PageSize(297, 210), PA4], ColourDuplex, null);
        Assert.Equal(["A4", "A3", "A3", "A4", "A4"], plan.Sheets.Select(s => s.Paper!.Name));
        Assert.Equal([false, false, false, true, false], plan.Sheets.Select(s => s.Landscape));
        Assert.Equal(3, plan.PaperChanges); // A4->A3, A3->A4 sideways, sideways->upright
    }

    [Fact]
    public void Fixed_paper_is_used_for_every_page_or_fails_if_missing()
    {
        var plan = PrintPlanner.Create(Req() with { PaperMode = PaperMode.Fixed, FixedPaperName = "a3" }, [PA4, PA3], ColourDuplex, null);
        Assert.All(plan.Sheets, s => Assert.Equal("A3", s.Paper!.Name));
        Assert.Equal(PrintErrorCode.PaperNotAvailable,
            PrintPlanner.Create(Req() with { PaperMode = PaperMode.Fixed, FixedPaperName = "A3" }, [PA4], MonoSimplexA4, null).Error);
    }

    [Fact]
    public void Copies_use_the_driver_when_it_can_and_repeat_otherwise()
    {
        var driver = PrintPlanner.Create(Req(3), [PA4, PA4], ColourDuplex, null);
        Assert.Equal((3, 1, 2), (driver.DriverCopies, driver.RepeatCount, driver.Sheets.Count));

        var repeat = PrintPlanner.Create(Req(3), [PA4, PA4], OneCopyPdf, null);
        Assert.Equal((1, 3, 6), (repeat.DriverCopies, repeat.RepeatCount, repeat.Sheets.Count));
        Assert.Equal([0, 1, 0, 1, 0, 1], repeat.Sheets.Select(s => s.PageIndex)); // collated
    }

    [Fact]
    public void Repeated_copies_in_duplex_never_start_on_the_back_of_the_previous_copy()
    {
        var plan = PrintPlanner.Create(Req(2) with { Duplex = DuplexMode.LongEdge, CopiesMode = CopiesMode.Repeat },
            [PA4, PA4, PA4], ColourDuplex, null);
        Assert.Equal([0, 1, 2, -1, 0, 1, 2], plan.Sheets.Select(s => s.PageIndex));
        Assert.True(plan.Sheets[3].IsBlank);

        var even = PrintPlanner.Create(Req(2) with { Duplex = DuplexMode.LongEdge, CopiesMode = CopiesMode.Repeat },
            [PA4, PA4], ColourDuplex, null);
        Assert.Equal(4, even.Sheets.Count); // no blank needed
    }

    [Fact]
    public void Split_runs_groups_consecutive_pages_on_the_same_paper()
    {
        var plan = PrintPlanner.Create(Req(), [PA4, PA4, PA3, PA4], ColourDuplex, null);
        var runs = PrintPlanner.SplitRuns(plan.Sheets);
        Assert.Equal([2, 1, 1], runs.Select(r => r.Count));
        Assert.Equal([0, 1, 2, 3], runs.SelectMany(r => r).Select(s => s.PageIndex)); // order kept
    }
}

public class FakePrintEngineTests
{
    [Fact]
    public async Task Records_requests_and_plays_the_script_in_order()
    {
        var engine = new FakePrintEngine()
            .Then(PrintFileResult.NotSent(PrintErrorCode.PaperNotAvailable, "a.pdf"))
            .Then(new PrintFileResult { Outcome = PrintOutcome.Unknown, ErrorCode = PrintErrorCode.Unknown });
        var a = await engine.PrintFileAsync(new PrintRequest("a.pdf", "P"), null, default);
        var b = await engine.PrintFileAsync(new PrintRequest("b.pdf", "P"), null, default);
        var c = await engine.PrintFileAsync(new PrintRequest("c.pdf", "P"), null, default);
        Assert.Equal([PrintOutcome.NotSent, PrintOutcome.Unknown, PrintOutcome.Sent], new[] { a.Outcome, b.Outcome, c.Outcome });
        Assert.Equal(["a.pdf", "b.pdf", "c.pdf"], engine.Requests.Select(r => r.FilePath));
        Assert.Equal("This printer does not have the paper this file needs.", a.Message);
    }

    [Fact]
    public async Task Cancel_during_delay_gives_cancelled_not_sent()
    {
        var engine = new FakePrintEngine { Delay = TimeSpan.FromSeconds(10) };
        using var cts = new CancellationTokenSource(50);
        var r = await engine.PrintFileAsync(new PrintRequest("a.pdf", "P"), null, cts.Token);
        Assert.Equal(PrintOutcome.NotSent, r.Outcome);
        Assert.Equal(PrintErrorCode.Cancelled, r.ErrorCode);
    }
}
