using FolderToPaper.Core;

namespace FolderToPaper.Printing;

/// <summary>Pure rules that turn raw Windows spooler values into our own words.</summary>
public static class PrinterClassifier
{
    // PRINTER_STATUS_* and PRINTER_ATTRIBUTE_* values from winspool.h
    private const uint StatusPaused = 0x1;
    private const uint StatusError = 0x2;
    private const uint StatusPaperJam = 0x8;
    private const uint StatusPaperOut = 0x10;
    private const uint StatusPaperProblem = 0x40;
    private const uint StatusOffline = 0x80;
    private const uint StatusOutputBinFull = 0x800;
    private const uint StatusNotAvailable = 0x1000;
    private const uint StatusNoToner = 0x40000;
    private const uint StatusUserIntervention = 0x100000;
    private const uint StatusOutOfMemory = 0x200000;
    private const uint StatusDoorOpen = 0x400000;
    private const uint StatusServerUnknown = 0x800000;
    private const uint AttributeWorkOffline = 0x400;

    private const uint OfflineMask = StatusOffline | StatusNotAvailable | StatusServerUnknown;
    private const uint ErrorMask = StatusPaused | StatusError | StatusPaperJam | StatusPaperOut | StatusPaperProblem
        | StatusOutputBinFull | StatusNoToner | StatusUserIntervention | StatusOutOfMemory | StatusDoorOpen;

    public static PrinterStatus StatusFrom(uint status, uint attributes)
    {
        if ((attributes & AttributeWorkOffline) != 0 || (status & OfflineMask) != 0)
            return PrinterStatus.Offline;
        if ((status & ErrorMask) != 0)
            return PrinterStatus.Error;
        return PrinterStatus.Ready;
    }

    private static readonly string[] VirtualPorts = ["PORTPROMPT:", "NUL:", "XPSPORT:", "SHRFAX:", "FILE:"];
    private static readonly string[] VirtualWords = ["PDF", "XPS", "OneNote", "Fax"];

    /// <summary>True for printers that make a file or send a fax instead of printing on paper.</summary>
    public static bool IsVirtual(string name, string? driver, string? port)
    {
        if (port is not null && VirtualPorts.Any(p => port.Trim().Equals(p, StringComparison.OrdinalIgnoreCase)))
            return true;
        return VirtualWords.Any(w =>
            name.Contains(w, StringComparison.OrdinalIgnoreCase)
            || (driver?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false));
    }

    /// <summary>Driver paper sizes are in hundredths of an inch.</summary>
    public static double HundredthsInchToMm(int value) => Math.Round(value * 0.254, 1);
}
