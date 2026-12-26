using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FolderToPaper.Core;
using FolderToPaper.Printing;

namespace FolderToPaper.App.ViewModels;

public sealed partial class PrintersViewModel : ObservableObject
{
    private readonly IPrinterCatalog _catalog;
    private readonly FileLogger _log;

    public PrintersViewModel(IPrinterCatalog catalog, FileLogger log)
    {
        _catalog = catalog;
        _log = log;
    }

    public ObservableCollection<PrinterRowViewModel> Printers { get; } = [];

    public bool HasLoaded { get; private set; }

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsLoading = true;
        IsEmpty = false;
        Printers.Clear();
        _catalog.Refresh();

        var list = await Task.Run(_catalog.GetPrinters);
        foreach (var printer in list)
            Printers.Add(new PrinterRowViewModel(printer, _catalog, _log));

        IsEmpty = Printers.Count == 0;
        IsLoading = false;
        HasLoaded = true;
        _log.Info($"Printers page shows {Printers.Count} printer(s).");

        // Status and capabilities can be slow for network printers: each row fills in by itself.
        await Task.WhenAll(Printers.Select(row => row.LoadDetailsAsync()));
    }
}

public sealed partial class PrinterRowViewModel : ObservableObject
{
    private readonly IPrinterCatalog _catalog;
    private readonly FileLogger _log;

    public PrinterRowViewModel(PrinterInfo info, IPrinterCatalog catalog, FileLogger log)
    {
        _catalog = catalog;
        _log = log;
        Name = info.Name;
        IsDefault = info.IsDefault;
        KindText = info.IsVirtual ? "Virtual printer (makes a file, no paper)" : "Real printer";
        Status = info.Status;
    }

    public string Name { get; }
    public bool IsDefault { get; }
    public string KindText { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusKind))]
    private PrinterStatus _status;

    public string StatusText => Status switch
    {
        PrinterStatus.Ready => "Ready",
        PrinterStatus.Offline => "Offline",
        PrinterStatus.Error => "Needs attention",
        _ => "Status unknown",
    };

    /// <summary>Used by the view to pick the status icon (Check, Warning, Failed, Help) and colour.</summary>
    public string StatusKind => Status.ToString();

    [ObservableProperty]
    private string _capabilitiesText = "Reading what this printer can do...";

    /// <summary>Result of the last button press. Stays until the next one; nothing disappears by itself.</summary>
    [ObservableProperty]
    private string? _message;

    public async Task LoadDetailsAsync()
    {
        try
        {
            Status = await Task.Run(() => _catalog.GetStatus(Name));
            var caps = await _catalog.GetCapabilitiesAsync(Name);
            CapabilitiesText = Describe(caps);
        }
        catch (Exception ex)
        {
            _log.Error($"Could not load details of '{Name}'.", ex);
            Status = PrinterStatus.Unknown;
            CapabilitiesText = OptionRules.UnknownReason;
        }
    }

    private static string Describe(PrinterCapabilities caps)
    {
        if (!caps.IsKnown)
            return OptionRules.UnknownReason;
        var options = OptionRules.For(caps);
        var sides = options.BothSides.Available ? "Can print on both sides." : options.BothSides.Reason;
        var colour = options.Colour.Available ? "Can print in colour." : options.Colour.Reason;
        var paper = caps.PaperSizes.Count == 1 ? "1 paper size." : $"{caps.PaperSizes.Count} paper sizes.";
        return $"{sides} {colour} {paper}";
    }

    [RelayCommand]
    private async Task PrintTestPageAsync()
    {
        if (_catalog is FakePrinterCatalog)
        {
            Message = "Test page not sent (demo mode).";
            return;
        }
        var ok = await Task.Run(() => _catalog.PrintTestPage(Name));
        Message = ok
            ? "Windows is sending its test page to this printer. Check the printer for the page."
            : "Windows could not start the test page. Check that the printer is on, then try again.";
    }

    [RelayCommand]
    private async Task OpenSettingsAsync()
    {
        var ok = await Task.Run(() => _catalog.OpenPrinterSettings(Name));
        Message = ok ? null : "Windows could not open the settings for this printer. Try again from Windows Settings > Printers.";
    }
}
