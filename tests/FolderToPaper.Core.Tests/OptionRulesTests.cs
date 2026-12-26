using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

// The four printers mirror FakePrinterCatalog (Core tests cannot reference the Printing project).
public class OptionRulesTests
{
    private static readonly PaperSizeInfo A4 = new("A4", 210, 297);
    private static readonly PaperSizeInfo A3 = new("A3", 297, 420);
    private static readonly PaperSizeInfo Letter = new("Letter", 215.9, 279.4);

    private static readonly PrinterCapabilities CanonColourDuplex =
        new(true, [DuplexMode.LongEdge, DuplexMode.ShortEdge], true, [A4, A3, Letter], ["Tray 1"], 999, false);
    private static readonly PrinterCapabilities KonicaBlackAndWhite =
        new(true, [], false, [A4, Letter], ["Tray 1"], 999, false);
    private static readonly PrinterCapabilities OfflineLongEdgeOnly =
        new(true, [DuplexMode.LongEdge], true, [A4, A3], [], 99, false);
    private static readonly PrinterCapabilities VirtualPdf =
        new(true, [], true, [A4, Letter], [], 1, true);

    [Fact]
    public void Colour_duplex_printer_allows_everything()
    {
        var o = OptionRules.For(CanonColourDuplex);
        Assert.True(o.BothSides.Available);
        Assert.True(o.Colour.Available);
        Assert.True(o.FixedPaper.Available);
        Assert.Equal([DuplexMode.LongEdge, DuplexMode.ShortEdge], o.DuplexModes);
        Assert.Equal(["A4", "A3", "Letter"], o.PaperNames);
        Assert.Equal(999, o.MaxCopies);
    }

    [Fact]
    public void Black_and_white_printer_hides_colour_with_reason()
    {
        var o = OptionRules.For(KonicaBlackAndWhite);
        Assert.False(o.Colour.Available);
        Assert.Equal("This printer prints in black and white only.", o.Colour.Reason);
    }

    [Fact]
    public void No_duplex_printer_disables_both_sides_with_reason()
    {
        var o = OptionRules.For(KonicaBlackAndWhite);
        Assert.False(o.BothSides.Available);
        Assert.Equal("This printer prints on one side only.", o.BothSides.Reason);
        Assert.Empty(o.DuplexModes);
    }

    [Fact]
    public void Saved_both_sides_on_printer_without_duplex_is_corrected_to_one_side()
    {
        var saved = new PrintOptions("Konica", Copies: 2, Duplex: DuplexMode.LongEdge, Colour: ColourMode.Colour);
        var fixedOptions = OptionRules.Correct(saved, KonicaBlackAndWhite);
        Assert.Equal(DuplexMode.None, fixedOptions.Duplex);
        Assert.Equal(ColourMode.BlackAndWhite, fixedOptions.Colour);
        Assert.Equal(2, fixedOptions.Copies);
    }

    [Fact]
    public void Saved_short_edge_on_long_edge_only_printer_is_corrected()
    {
        var saved = new PrintOptions(Duplex: DuplexMode.ShortEdge);
        Assert.Equal(DuplexMode.None, OptionRules.Correct(saved, OfflineLongEdgeOnly).Duplex);
        Assert.Equal(DuplexMode.LongEdge, OptionRules.Correct(saved with { Duplex = DuplexMode.LongEdge }, OfflineLongEdgeOnly).Duplex);
    }

    [Fact]
    public void Options_the_printer_can_do_are_kept()
    {
        var saved = new PrintOptions("Canon", 3, DuplexMode.ShortEdge, ColourMode.Colour, "A3", Orientation.Landscape);
        Assert.Equal(saved, OptionRules.Correct(saved, CanonColourDuplex));
    }

    [Fact]
    public void Copies_are_clamped_to_printer_maximum_and_at_least_one()
    {
        Assert.Equal(1, OptionRules.Correct(new PrintOptions(Copies: 5), VirtualPdf).Copies);
        Assert.Equal(1, OptionRules.Correct(new PrintOptions(Copies: 0), CanonColourDuplex).Copies);
        Assert.Equal(99, OptionRules.Correct(new PrintOptions(Copies: 500), OfflineLongEdgeOnly).Copies);
    }

    [Fact]
    public void Fixed_paper_the_printer_lacks_falls_back_to_match_each_file()
    {
        var saved = new PrintOptions(FixedPaperName: "A3");
        Assert.Null(OptionRules.Correct(saved, VirtualPdf).FixedPaperName);
        Assert.Equal("a3", OptionRules.Correct(saved with { FixedPaperName = "a3" }, CanonColourDuplex).FixedPaperName);
    }

    [Fact]
    public void Virtual_pdf_printer_has_colour_but_no_duplex()
    {
        var o = OptionRules.For(VirtualPdf);
        Assert.True(o.Colour.Available);
        Assert.False(o.BothSides.Available);
        Assert.Equal(1, o.MaxCopies);
    }

    [Fact]
    public void Unknown_capabilities_disable_options_but_keep_saved_choices()
    {
        var unknown = PrinterCapabilities.Unknown();
        var o = OptionRules.For(unknown);
        Assert.False(o.BothSides.Available);
        Assert.False(o.Colour.Available);
        Assert.Equal(OptionRules.UnknownReason, o.Colour.Reason);

        var saved = new PrintOptions("X", 4, DuplexMode.LongEdge, ColourMode.Colour, "A3");
        Assert.Equal(saved, OptionRules.Correct(saved, unknown));
    }
}
