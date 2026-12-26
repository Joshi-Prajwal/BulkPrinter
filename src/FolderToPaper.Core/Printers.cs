namespace FolderToPaper.Core;

public enum PrinterStatus { Ready, Offline, Error, Unknown }

public enum DuplexMode { None, LongEdge, ShortEdge }

public enum ColourMode { Colour, BlackAndWhite }

public enum Orientation { Auto, Portrait, Landscape }

/// <summary>A paper size as the printer driver reports it, in millimetres.</summary>
public sealed record PaperSizeInfo(string Name, double WidthMm, double HeightMm);

/// <summary>One installed printer as shown in a list. Cheap to read (no driver call).</summary>
public sealed record PrinterInfo(string Name, bool IsDefault, bool IsVirtual, PrinterStatus Status);

/// <summary>What a printer can do, as its Windows driver reports it.</summary>
public sealed record PrinterCapabilities(
    bool IsKnown,
    IReadOnlyList<DuplexMode> DuplexModes,
    bool SupportsColour,
    IReadOnlyList<PaperSizeInfo> PaperSizes,
    IReadOnlyList<string> Trays,
    int MaxCopies,
    bool IsVirtual)
{
    public bool CanDuplex => DuplexModes.Count > 0;

    /// <summary>Used when the driver could not be read (error or timeout).</summary>
    public static PrinterCapabilities Unknown(bool isVirtual = false) =>
        new(false, [], false, [], [], 1, isVirtual);
}

/// <summary>The options for one run. FixedPaperName null means "Match each file".</summary>
public sealed record PrintOptions(
    string? PrinterName = null,
    int Copies = 1,
    DuplexMode Duplex = DuplexMode.None,
    ColourMode Colour = ColourMode.Colour,
    string? FixedPaperName = null,
    Orientation Orientation = Orientation.Auto);
