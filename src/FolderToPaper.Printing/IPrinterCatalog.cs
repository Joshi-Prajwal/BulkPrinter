using FolderToPaper.Core;

namespace FolderToPaper.Printing;

/// <summary>The printers installed in Windows. Implementations never throw for a bad driver.</summary>
public interface IPrinterCatalog
{
    IReadOnlyList<PrinterInfo> GetPrinters();

    string? GetDefaultPrinterName();

    PrinterStatus GetStatus(string name);

    /// <summary>
    /// Reads what the printer can do. Runs in the background with a timeout and is cached
    /// for the session. Returns <see cref="PrinterCapabilities.Unknown"/> on error or timeout.
    /// </summary>
    Task<PrinterCapabilities> GetCapabilitiesAsync(string name, CancellationToken ct = default);

    /// <summary>Forgets cached capabilities so the next read asks the drivers again.</summary>
    void Refresh();

    /// <summary>Asks Windows to print its own test page. Returns false if that could not be started.</summary>
    bool PrintTestPage(string name);

    /// <summary>Opens the Windows settings window for this printer. Returns false if it could not be opened.</summary>
    bool OpenPrinterSettings(string name);
}
