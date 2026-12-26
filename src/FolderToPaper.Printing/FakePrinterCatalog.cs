using FolderToPaper.Core;

namespace FolderToPaper.Printing;

/// <summary>
/// Four pretend printers for tests and for trying the screens without real printers
/// (set FOLDERTOPAPER_FAKE_PRINTERS=1). Nothing is ever sent anywhere.
/// </summary>
public sealed class FakePrinterCatalog : IPrinterCatalog
{
    public const string Canon = "Canon colour both sides (test)";
    public const string Konica = "Konica black and white (test)";
    public const string NetworkOffline = "Office network printer (test)";
    public const string Pdf = "Save as PDF (test)";

    private static readonly PaperSizeInfo A4 = new("A4", 210, 297);
    private static readonly PaperSizeInfo A3 = new("A3", 297, 420);
    private static readonly PaperSizeInfo A5 = new("A5", 148, 210);
    private static readonly PaperSizeInfo Letter = new("Letter", 215.9, 279.4);
    private static readonly PaperSizeInfo Legal = new("Legal", 215.9, 355.6);

    private readonly List<(PrinterInfo Info, PrinterCapabilities Caps)> _printers =
    [
        (new PrinterInfo(Canon, IsDefault: true, IsVirtual: false, PrinterStatus.Ready),
            new PrinterCapabilities(true, [DuplexMode.LongEdge, DuplexMode.ShortEdge], SupportsColour: true,
                [A4, A3, A5, Letter], ["Automatic", "Tray 1", "Tray 2", "Bypass tray"], 999, IsVirtual: false)),
        (new PrinterInfo(Konica, false, false, PrinterStatus.Ready),
            new PrinterCapabilities(true, [], SupportsColour: false,
                [A4, Letter, Legal], ["Automatic", "Tray 1"], 999, IsVirtual: false)),
        (new PrinterInfo(NetworkOffline, false, false, PrinterStatus.Offline),
            new PrinterCapabilities(true, [DuplexMode.LongEdge], SupportsColour: true,
                [A4, A3], ["Automatic"], 99, IsVirtual: false)),
        (new PrinterInfo(Pdf, false, IsVirtual: true, PrinterStatus.Ready),
            new PrinterCapabilities(true, [], SupportsColour: true,
                [A4, A3, A5, Letter, Legal], [], 1, IsVirtual: true)),
    ];

    public List<string> TestPagesRequested { get; } = [];
    public List<string> SettingsOpened { get; } = [];

    public IReadOnlyList<PrinterInfo> GetPrinters() => _printers.Select(p => p.Info).ToList();

    public string? GetDefaultPrinterName() => _printers.FirstOrDefault(p => p.Info.IsDefault).Info?.Name;

    public PrinterStatus GetStatus(string name) => Find(name)?.Info.Status ?? PrinterStatus.Unknown;

    public Task<PrinterCapabilities> GetCapabilitiesAsync(string name, CancellationToken ct = default) =>
        Task.FromResult(Find(name)?.Caps ?? PrinterCapabilities.Unknown());

    public void Refresh() { }

    public bool PrintTestPage(string name)
    {
        TestPagesRequested.Add(name);
        return Find(name) is not null;
    }

    public bool OpenPrinterSettings(string name)
    {
        SettingsOpened.Add(name);
        return Find(name) is not null;
    }

    public static PrinterCapabilities CapabilitiesOf(string name) =>
        new FakePrinterCatalog().Find(name)?.Caps ?? throw new ArgumentException($"No fake printer named {name}");

    private (PrinterInfo Info, PrinterCapabilities Caps)? Find(string name)
    {
        foreach (var p in _printers)
            if (string.Equals(p.Info.Name, name, StringComparison.OrdinalIgnoreCase))
                return p;
        return null;
    }
}
