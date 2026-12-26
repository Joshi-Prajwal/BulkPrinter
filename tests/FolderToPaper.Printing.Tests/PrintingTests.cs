using FolderToPaper.Core;

namespace FolderToPaper.Printing.Tests;

public class PrinterClassifierTests
{
    [Theory]
    [InlineData(0u, 0u, PrinterStatus.Ready)]
    [InlineData(0x400u /* printing */, 0u, PrinterStatus.Ready)]
    [InlineData(0x80u /* offline */, 0u, PrinterStatus.Offline)]
    [InlineData(0u, 0x400u /* work offline attribute */, PrinterStatus.Offline)]
    [InlineData(0x1000u /* not available */, 0u, PrinterStatus.Offline)]
    [InlineData(0x8u /* paper jam */, 0u, PrinterStatus.Error)]
    [InlineData(0x10u /* paper out */, 0u, PrinterStatus.Error)]
    [InlineData(0x400000u /* door open */, 0u, PrinterStatus.Error)]
    [InlineData(0x1u /* paused */, 0u, PrinterStatus.Error)]
    [InlineData(0x8u | 0x80u, 0u, PrinterStatus.Offline)]
    public void Status_from_spooler_flags(uint status, uint attributes, PrinterStatus expected)
    {
        Assert.Equal(expected, PrinterClassifier.StatusFrom(status, attributes));
    }

    [Theory]
    [InlineData("Microsoft Print to PDF", "Microsoft Print To PDF", "PORTPROMPT:", true)]
    [InlineData("Microsoft XPS Document Writer", "Microsoft XPS Document Writer v4", "PORTPROMPT:", true)]
    [InlineData("OneNote (Desktop)", "Send to Microsoft OneNote 16 Driver", "nul:", true)]
    [InlineData("Fax", "Microsoft Shared Fax Driver", "SHRFAX:", true)]
    [InlineData("Canon iR-ADV C5535", "Canon Generic Plus UFR II", "192.168.1.20", false)]
    [InlineData("KONICA MINOLTA bizhub C300i", "KONICA MINOLTA C300iSeriesPCL", "IP_10.0.0.5", false)]
    [InlineData(@"\\server\HP LaserJet", "HP Universal Printing PCL 6", "USB001", false)]
    [InlineData("Some printer", null, null, false)]
    public void Virtual_printers_are_recognised(string name, string? driver, string? port, bool expected)
    {
        Assert.Equal(expected, PrinterClassifier.IsVirtual(name, driver, port));
    }

    [Fact]
    public void A4_in_hundredths_of_an_inch_is_210_by_297_mm()
    {
        Assert.Equal(210.1, PrinterClassifier.HundredthsInchToMm(827));
        Assert.Equal(296.9, PrinterClassifier.HundredthsInchToMm(1169));
    }
}

public class FakePrinterCatalogTests
{
    [Fact]
    public async Task Has_the_four_test_printers()
    {
        var catalog = new FakePrinterCatalog();
        var printers = catalog.GetPrinters();
        Assert.Equal(4, printers.Count);
        Assert.Equal(FakePrinterCatalog.Canon, catalog.GetDefaultPrinterName());
        Assert.Equal(PrinterStatus.Offline, catalog.GetStatus(FakePrinterCatalog.NetworkOffline));
        Assert.True(printers.Single(p => p.Name == FakePrinterCatalog.Pdf).IsVirtual);
        Assert.Equal(PrinterStatus.Unknown, catalog.GetStatus("does not exist"));
        Assert.False((await catalog.GetCapabilitiesAsync("does not exist")).IsKnown);
    }

    [Fact]
    public void Option_rules_with_the_four_fake_printers()
    {
        var canon = OptionRules.For(FakePrinterCatalog.CapabilitiesOf(FakePrinterCatalog.Canon));
        Assert.True(canon.BothSides.Available);
        Assert.True(canon.Colour.Available);

        var konica = OptionRules.For(FakePrinterCatalog.CapabilitiesOf(FakePrinterCatalog.Konica));
        Assert.False(konica.Colour.Available);
        Assert.Equal("This printer prints in black and white only.", konica.Colour.Reason);
        Assert.False(konica.BothSides.Available);

        var network = OptionRules.For(FakePrinterCatalog.CapabilitiesOf(FakePrinterCatalog.NetworkOffline));
        Assert.Equal([DuplexMode.LongEdge], network.DuplexModes);

        var pdf = OptionRules.For(FakePrinterCatalog.CapabilitiesOf(FakePrinterCatalog.Pdf));
        Assert.False(pdf.BothSides.Available);
        Assert.True(pdf.Colour.Available);

        var saved = new PrintOptions(FakePrinterCatalog.Konica, Duplex: DuplexMode.LongEdge);
        var corrected = OptionRules.Correct(saved, FakePrinterCatalog.CapabilitiesOf(FakePrinterCatalog.Konica));
        Assert.Equal(DuplexMode.None, corrected.Duplex);
        Assert.Equal(ColourMode.BlackAndWhite, corrected.Colour);
    }

    [Fact]
    public void Test_page_and_settings_requests_are_recorded_not_sent()
    {
        var catalog = new FakePrinterCatalog();
        Assert.True(catalog.PrintTestPage(FakePrinterCatalog.Canon));
        Assert.False(catalog.OpenPrinterSettings("does not exist"));
        Assert.Equal([FakePrinterCatalog.Canon], catalog.TestPagesRequested);
    }
}

/// <summary>Runs against the real printers of the PC running the tests. Passes on a PC with no printers too.</summary>
public class WindowsPrinterCatalogTests
{
    [Fact]
    public async Task Reading_this_pc_never_throws()
    {
        var catalog = new WindowsPrinterCatalog(capabilitiesTimeout: TimeSpan.FromSeconds(30));
        var printers = catalog.GetPrinters();
        Assert.True(printers.Count(p => p.IsDefault) <= 1);
        foreach (var p in printers)
        {
            _ = catalog.GetStatus(p.Name);
            var caps = await catalog.GetCapabilitiesAsync(p.Name);
            Assert.NotNull(caps);
        }
    }

    [Fact]
    public async Task Unknown_printer_gives_unknown_not_an_exception()
    {
        var catalog = new WindowsPrinterCatalog();
        Assert.Equal(PrinterStatus.Unknown, catalog.GetStatus("FolderToPaper test: no such printer"));
        Assert.False((await catalog.GetCapabilitiesAsync("FolderToPaper test: no such printer")).IsKnown);
    }

    [Fact]
    public async Task Capabilities_are_cached_until_refresh()
    {
        var catalog = new WindowsPrinterCatalog();
        var first = catalog.GetPrinters().FirstOrDefault(p => !p.Name.StartsWith(@"\\", StringComparison.Ordinal));
        if (first is null)
            return; // no local printer on this PC
        var a = await catalog.GetCapabilitiesAsync(first.Name);
        var b = await catalog.GetCapabilitiesAsync(first.Name);
        if (a.IsKnown)
            Assert.Same(a, b);
        catalog.Refresh();
        var c = await catalog.GetCapabilitiesAsync(first.Name);
        if (a.IsKnown)
            Assert.NotSame(a, c);
    }
}
