using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing.Printing;
using System.Printing;
using FolderToPaper.Core;

namespace FolderToPaper.Printing;

/// <summary>
/// Asks Windows and the printer drivers. Works for any brand because nothing here is brand-specific.
/// Every driver call is wrapped: a bad driver gives "Unknown" and a log line, never a crash.
/// </summary>
public sealed class WindowsPrinterCatalog : IPrinterCatalog
{
    private readonly FileLogger? _log;
    private readonly TimeSpan _timeout;
    private readonly ConcurrentDictionary<string, PrinterCapabilities> _cache = new(StringComparer.OrdinalIgnoreCase);

    public WindowsPrinterCatalog(FileLogger? log = null, TimeSpan? capabilitiesTimeout = null)
    {
        _log = log;
        _timeout = capabilitiesTimeout ?? TimeSpan.FromSeconds(20);
    }

    public IReadOnlyList<PrinterInfo> GetPrinters()
    {
        try
        {
            var defaultName = GetDefaultPrinterName();
            return NativeMethods.EnumeratePrinters()
                .Select(p => new PrinterInfo(
                    p.Name,
                    string.Equals(p.Name, defaultName, StringComparison.OrdinalIgnoreCase),
                    PrinterClassifier.IsVirtual(p.Name, p.Driver, p.Port),
                    PrinterClassifier.StatusFrom(p.Status, p.Attributes)))
                .OrderByDescending(p => p.IsDefault)
                .ThenBy(p => p.IsVirtual)
                .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception ex)
        {
            _log?.Error("Could not list printers.", ex);
            return [];
        }
    }

    public string? GetDefaultPrinterName()
    {
        try
        {
            return NativeMethods.GetDefaultPrinterName();
        }
        catch (Exception ex)
        {
            _log?.Error("Could not read the default printer.", ex);
            return null;
        }
    }

    public PrinterStatus GetStatus(string name)
    {
        try
        {
            var info = NativeMethods.GetPrinterInfo(name);
            if (info is null)
            {
                _log?.Warn($"Could not open printer '{name}' to read its status.");
                return PrinterStatus.Unknown;
            }
            return PrinterClassifier.StatusFrom(info.Status, info.Attributes);
        }
        catch (Exception ex)
        {
            _log?.Error($"Could not read status of printer '{name}'.", ex);
            return PrinterStatus.Unknown;
        }
    }

    public async Task<PrinterCapabilities> GetCapabilitiesAsync(string name, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(name, out var cached))
            return cached;

        var started = Stopwatch.StartNew();
        try
        {
            // The driver call runs on a pool thread. If it hangs we stop waiting; the thread is a
            // background thread, so it never keeps the app alive after the window closes.
            var caps = await Task.Run(() => ReadCapabilities(name), CancellationToken.None).WaitAsync(_timeout, ct);
            _log?.Info($"Read capabilities of '{name}' in {started.ElapsedMilliseconds} ms.");
            if (caps.IsKnown)
                _cache[name] = caps;
            return caps;
        }
        catch (TimeoutException)
        {
            _log?.Warn($"Reading capabilities of '{name}' took longer than {_timeout.TotalSeconds:0} s; gave up.");
            return PrinterCapabilities.Unknown();
        }
    }

    public void Refresh() => _cache.Clear();

    /// <summary>The driver name is the same in every Windows language; the printer name is not.</summary>
    public const string PrintToPdfDriver = "Microsoft Print To PDF";

    /// <summary>
    /// Name of the "Microsoft Print to PDF" printer on this PC, found by its driver, or null if it is not installed.
    /// Tests and dev commands print only to this printer, and only to a file.
    /// </summary>
    public static string? FindPrintToPdf()
    {
        try
        {
            return NativeMethods.EnumeratePrinters()
                .FirstOrDefault(p => string.Equals(p.Driver, PrintToPdfDriver, StringComparison.OrdinalIgnoreCase)
                                     && !p.Name.StartsWith(@"\\", StringComparison.Ordinal))?.Name;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Jobs waiting in this printer's Windows queue, or -1 if it cannot be read.</summary>
    public static int JobCount(string printerName)
    {
        try
        {
            return NativeMethods.GetPrinterInfo(printerName) is { } info ? (int)info.Jobs : -1;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    /// <summary>True only for a local printer that uses the Microsoft Print To PDF driver.</summary>
    public static bool IsPrintToPdf(string printerName)
    {
        try
        {
            return NativeMethods.GetPrinterInfo(printerName) is { } info
                   && string.Equals(info.Driver, PrintToPdfDriver, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public bool PrintTestPage(string name) => RunPrintUi("/k", name);

    public bool OpenPrinterSettings(string name) => RunPrintUi("/p", name);

    private bool RunPrintUi(string action, string name)
    {
        try
        {
            // printui.dll is part of Windows; /k prints the Windows test page, /p opens printer properties.
            var start = new ProcessStartInfo("rundll32.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add("printui.dll,PrintUIEntry");
            start.ArgumentList.Add(action);
            start.ArgumentList.Add("/n");
            start.ArgumentList.Add(name);
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (Exception ex)
        {
            _log?.Error($"Could not start printui {action} for '{name}'.", ex);
            return false;
        }
    }

    private PrinterCapabilities ReadCapabilities(string name)
    {
        var raw = Safe(() => NativeMethods.GetPrinterInfo(name), null, name, "printer info");
        var isVirtual = PrinterClassifier.IsVirtual(name, raw?.Driver, raw?.Port);

        PrinterSettings settings;
        try
        {
            settings = new PrinterSettings { PrinterName = name };
            if (!settings.IsValid)
            {
                _log?.Warn($"Windows says printer '{name}' is not valid.");
                return PrinterCapabilities.Unknown(isVirtual);
            }
        }
        catch (Exception ex)
        {
            _log?.Error($"Could not open settings of printer '{name}'.", ex);
            return PrinterCapabilities.Unknown(isVirtual);
        }

        var canDuplex = Safe(() => settings.CanDuplex, false, name, "duplex");
        var colour = Safe(() => settings.SupportsColor, false, name, "colour");
        var maxCopies = Safe(() => settings.MaximumCopies, 1, name, "copies");
        var papers = Safe(() => settings.PaperSizes.Cast<PaperSize>()
            .Where(p => p.Width > 0 && p.Height > 0 && !string.IsNullOrWhiteSpace(p.PaperName))
            .Select(p => new PaperSizeInfo(
                p.PaperName.Trim(),
                PrinterClassifier.HundredthsInchToMm(p.Width),
                PrinterClassifier.HundredthsInchToMm(p.Height)))
            .ToList(), [], name, "paper sizes");
        var trays = Safe(() => settings.PaperSources.Cast<PaperSource>()
            .Select(s => s.SourceName.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList(), [], name, "trays");
        var duplexModes = canDuplex ? ReadDuplexEdges(name) : [];

        return new PrinterCapabilities(true, duplexModes, colour, papers, trays, Math.Max(1, maxCopies), isVirtual);
    }

    /// <summary>
    /// The old driver API only says "can duplex: yes/no". The print-ticket API (System.Printing) says
    /// which edges. If that fails we assume both edges, which every duplex driver accepts through DEVMODE.
    /// </summary>
    private List<DuplexMode> ReadDuplexEdges(string name)
    {
        List<DuplexMode> both = [DuplexMode.LongEdge, DuplexMode.ShortEdge];
        try
        {
            using var server = name.StartsWith(@"\\", StringComparison.Ordinal)
                ? new PrintServer(name[..name.IndexOf('\\', 2)])
                : new LocalPrintServer();
            var queueName = name.StartsWith(@"\\", StringComparison.Ordinal) ? name[(name.IndexOf('\\', 2) + 1)..] : name;
            using var queue = new PrintQueue(server, queueName);
            var reported = queue.GetPrintCapabilities().DuplexingCapability;
            var modes = new List<DuplexMode>();
            if (reported.Contains(Duplexing.TwoSidedLongEdge)) modes.Add(DuplexMode.LongEdge);
            if (reported.Contains(Duplexing.TwoSidedShortEdge)) modes.Add(DuplexMode.ShortEdge);
            return modes.Count > 0 ? modes : both;
        }
        catch (Exception ex)
        {
            _log?.Warn($"Could not read duplex edges of '{name}'; assuming both edges.", ex);
            return both;
        }
    }

    private T Safe<T>(Func<T> read, T fallback, string printer, string what)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            _log?.Warn($"Driver of '{printer}' failed to report {what}.", ex);
            return fallback;
        }
    }
}
