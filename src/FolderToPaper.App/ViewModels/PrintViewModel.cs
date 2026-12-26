using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FolderToPaper.App.Services;
using FolderToPaper.Core;
using FolderToPaper.Printing;

namespace FolderToPaper.App.ViewModels;

/// <summary>What step 3 needs from the outside world. Tests pass fakes.</summary>
public sealed class PrintServices
{
    public required IPrinterCatalog Catalog { get; init; }
    public required IPrintEngine Engine { get; init; }
    public required IPrinterQueueGate Gate { get; init; }
    public required IDialogs Dialogs { get; init; }
    public required FileLogger Log { get; init; }
    public IRunJournal? Journal { get; init; }
    public IRunHistory? History { get; init; }
    public IPowerRequest? Power { get; init; }
    public Func<string, CancellationToken, Task<PdfInfo>>? Inspect { get; init; }

    /// <summary>True for a printer that uses the Microsoft Print To PDF driver (found by driver, not by name).</summary>
    public Func<string, bool> IsPrintToPdf { get; init; } = WindowsPrinterCatalog.IsPrintToPdf;

    public string DefaultPdfFolder { get; init; } = PdfOutputNames.DefaultFolder();

    /// <summary>The logs folder, for "Open logs folder" on the Printers page. Null: the button is not shown.</summary>
    public string? LogsFolder { get; init; }

    /// <summary>Saved settings per printer (presets.json), already loaded.</summary>
    public required PresetStore Presets { get; init; }

    /// <summary>Files that ended Printed (printed-files.jsonl), for the "already printed" notice.</summary>
    public PrintedFilesIndex? PrintedFiles { get; init; }

    /// <summary>
    /// Where run reports go (the app passes AppPaths.ReportsFolder: Documents\FolderToPaper Reports, or under
    /// FOLDERTOPAPER_DATA_DIR). Required on purpose: tests must name a temp folder and can never write into Documents.
    /// </summary>
    public required string ReportsFolder { get; init; }

    public IShell Shell { get; init; } = new NoShell();

    /// <summary>Word, Excel and PowerPoint files are turned into a PDF with the user's Office first. Null: no Office.</summary>
    public IOfficeConverter? Office { get; init; }

    /// <summary>Where the temporary PDFs of Office files go (%TEMP%\FolderToPaper\convert).</summary>
    public string ConvertFolder { get; init; } = OfficeTemp.DefaultFolder;

    private sealed class NoShell : IShell
    {
        public void OpenReport(string reportPath) { }
        public void OpenFolder(string folder) { }
    }
    public Func<string, bool>? OutputExists { get; init; }
}

/// <summary>One printer in the drop-down: name, default mark and status in words.</summary>
public sealed record PrinterChoice(string Name, bool IsDefault, bool IsVirtual, PrinterStatus Status)
{
    public string StatusText => Status switch
    {
        PrinterStatus.Ready => "Ready",
        PrinterStatus.Offline => "Offline",
        PrinterStatus.Error => "Needs attention",
        _ => "Status unknown",
    };

    public string DisplayText => $"{Name}{(IsDefault ? " (default)" : "")}, {StatusText}";

    public override string ToString() => DisplayText;
}

public enum BannerKind { None, PrinterNotAvailable, CheckThePrinter, NeedsAttention, CancelledInWindows, OfficeOpen }

public enum TaskbarState { None, Normal, Paused, Error }

/// <summary>One entry of the Saved settings drop-down. Name null: "None" (no saved setting chosen).</summary>
public sealed partial class SavedChoice : ObservableObject
{
    public const string NoneText = "None";

    public SavedChoice(string? name, bool isDefault)
    {
        Name = name;
        IsDefault = isDefault;
    }

    public string? Name { get; }
    public bool IsDefault { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    private bool _isChanged;

    /// <summary>"Invoices", "Invoices (default)", "Invoices (changed)", "None".</summary>
    public string DisplayText => Name is null ? NoneText : Name + (IsDefault ? " (default)" : "") + (IsChanged ? " (changed)" : "");

    public override string ToString() => DisplayText;
}

/// <summary>A file that did not print, for the finished summary.</summary>
public sealed record ProblemFile(string Name, string Reason, bool NeedsChecking = false);

/// <summary>Step 3 of the main screen: print settings, the run panel, pause banners and the finished summary.</summary>
public sealed partial class PrintViewModel : ObservableObject
{
    public const string MatchEachFile = "Match each file";

    private readonly PrintServices _s;
    private readonly FilesViewModel _files;
    private readonly Func<AppSettings> _settings;
    private readonly Action<Func<AppSettings, AppSettings>> _update;
    private readonly Dispatcher _dispatcher;
    private PrinterCapabilities? _caps;
    private CancellationTokenSource? _capsLoad;
    private JobRunner? _runner;
    private RunPlan? _plan;
    private List<PrintJobItem> _carryOver = [];
    private bool _closeWhenFinished;
    private bool _loadingSettings;
    private RunProgress? _progress;

    public PrintViewModel(PrintServices services, FilesViewModel files, Func<AppSettings> settings,
        Action<Func<AppSettings, AppSettings>> update, Dispatcher dispatcher)
    {
        _s = services;
        _files = files;
        _settings = settings;
        _update = update;
        _dispatcher = dispatcher;
        _files.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FilesViewModel.IsBusy) or nameof(FilesViewModel.Items) or nameof(FilesViewModel.TotalsText))
                RefreshPrintButton();
        };
        _files.TotalsChanged += RefreshPrintButton;

        // Options come from the chosen printer (its default saved setting, else its last used options, else factory).
        var factory = PrintChoices.Factory;
        _copies = factory.Copies;
        _duplex = factory.Duplex;
        _colour = factory.Colour;
        _scaling = factory.Scaling;
        _pdfFolder = services.DefaultPdfFolder;
        _savedMessage = services.Presets.LoadWarning; // "Your saved settings file could not be read..." once
        services.Presets.Problem += message => _dispatcher.BeginInvoke(() => SavedMessage = message);
    }

    /// <summary>Raised when the window should flash once (paused or finished while not in front).</summary>
    public event Action? AttentionNeeded;

    /// <summary>Raised when the run ended after "Stop after this file and close".</summary>
    public event Action? CloseRequested;

    /// <summary>Raised when the list should show this file (Follow printing).</summary>
    public event Action<PrintJobItem>? CurrentItemChanged;

    // ----------------------------------------------------------------- printers

    public ObservableCollection<PrinterChoice> Printers { get; } = [];

    [ObservableProperty]
    private bool _isLoadingPrinters;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPdfPrinter), nameof(OtherVirtualWarning), nameof(PrinterStatusText), nameof(IsPrinterOffline))]
    private PrinterChoice? _selectedPrinter;

    public string? PrinterStatusText => SelectedPrinter is { Status: not PrinterStatus.Ready } p
        ? p.Status == PrinterStatus.Offline
            ? "This printer is offline. Check that it is on and connected."
            : p.Status == PrinterStatus.Error ? "This printer needs attention. Check it before printing." : null
        : null;

    public bool IsPrinterOffline => SelectedPrinter?.Status == PrinterStatus.Offline;

    public bool IsPdfPrinter => SelectedPrinter is { } p && _s.IsPrintToPdf(p.Name);

    public string? OtherVirtualWarning => SelectedPrinter is { IsVirtual: true } p && !IsPdfPrinter
        ? "This printer may ask where to save every file."
        : null;

    public async Task LoadPrintersAsync()
    {
        IsLoadingPrinters = true;
        IReadOnlyList<PrinterInfo> list;
        try
        {
            list = await Task.Run(_s.Catalog.GetPrinters);
        }
        catch (Exception ex)
        {
            _s.Log.Error("Could not list printers.", ex);
            list = [];
        }
        Printers.Clear();
        foreach (var p in list)
            Printers.Add(new PrinterChoice(p.Name, p.IsDefault, p.IsVirtual, p.Status));

        // The last printer used in FolderToPaper, else the Windows default. The confirmation always names it.
        var last = _settings().PrinterName;
        SelectedPrinter = Printers.FirstOrDefault(p => string.Equals(p.Name, last, StringComparison.OrdinalIgnoreCase))
                          ?? Printers.FirstOrDefault(p => p.IsDefault);
        IsLoadingPrinters = false;
        RefreshPrintButton();
    }

    partial void OnSelectedPrinterChanged(PrinterChoice? value)
    {
        if (value is not null && !_loadingSettings)
            _update(s => s with { PrinterName = value.Name });
        _ = LoadCapabilitiesAsync(value);
    }

    // ----------------------------------------------------------------- options

    [ObservableProperty]
    private bool _isLoadingCapabilities;

    public AvailableOptions? Options { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopiesText))]
    private int _copies;

    [ObservableProperty]
    private int _copiesMax = 99;

    [ObservableProperty]
    private string? _copiesNote;

    public string CopiesText
    {
        get => Copies.ToString(CultureInfo.CurrentCulture);
        set
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out var n))
                Copies = Math.Clamp(n, 1, CopiesMax);
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void MoreCopies() => Copies = Math.Min(CopiesMax, Copies + 1);

    [RelayCommand]
    private void FewerCopies() => Copies = Math.Max(1, Copies - 1);

    partial void OnCopiesChanged(int value) => OptionsChanged();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOneSide), nameof(IsLongEdge), nameof(IsShortEdge), nameof(SidesText))]
    private DuplexMode _duplex;

    public bool CanBothSides => Options?.BothSides.Available == true;
    public bool CanLongEdge => CanBothSides && Options!.DuplexModes.Contains(DuplexMode.LongEdge);
    public bool CanShortEdge => CanBothSides && Options!.DuplexModes.Contains(DuplexMode.ShortEdge);
    public string? SidesReason => Options is { BothSides.Available: false } o ? o.BothSides.Reason : null;

    public bool IsOneSide { get => Duplex == DuplexMode.None; set { if (value) Duplex = DuplexMode.None; } }
    public bool IsLongEdge { get => Duplex == DuplexMode.LongEdge; set { if (value) Duplex = DuplexMode.LongEdge; } }
    public bool IsShortEdge { get => Duplex == DuplexMode.ShortEdge; set { if (value) Duplex = DuplexMode.ShortEdge; } }

    public string SidesText => Duplex switch
    {
        DuplexMode.LongEdge => "both sides, flip on long edge",
        DuplexMode.ShortEdge => "both sides, flip on short edge",
        _ => "one side",
    };

    partial void OnDuplexChanged(DuplexMode value) => OptionsChanged();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsColour), nameof(IsBlackAndWhite), nameof(ColourText))]
    private ColourMode _colour;

    public bool CanColour => Options?.Colour.Available == true;
    public string? ColourReason => Options is { Colour.Available: false } o ? o.Colour.Reason : null;
    public bool IsColour { get => Colour == ColourMode.Colour; set { if (value) Colour = ColourMode.Colour; } }
    public bool IsBlackAndWhite { get => Colour == ColourMode.BlackAndWhite; set { if (value) Colour = ColourMode.BlackAndWhite; } }
    public string ColourText => Colour == ColourMode.Colour ? "colour" : "black and white";

    partial void OnColourChanged(ColourMode value) => OptionsChanged();

    public ObservableCollection<string> PaperChoices { get; } = [MatchEachFile];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedPaper))]
    private string? _fixedPaper;

    public bool CanFixedPaper => Options?.FixedPaper.Available == true;
    public string? PaperReason => Options is { FixedPaper.Available: false } o ? o.FixedPaper.Reason : null;

    public string SelectedPaper
    {
        get => FixedPaper ?? MatchEachFile;
        set => FixedPaper = value is null or MatchEachFile ? null : value;
    }

    partial void OnFixedPaperChanged(string? value) => OptionsChanged();

    [ObservableProperty]
    private bool _showMoreOptions;

    [RelayCommand]
    private void ToggleMoreOptions() => ShowMoreOptions = !ShowMoreOptions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFitToPage), nameof(IsActualSize))]
    private ScalingMode _scaling;

    public bool IsFitToPage { get => Scaling == ScalingMode.FitToPrintableArea; set { if (value) Scaling = ScalingMode.FitToPrintableArea; } }
    public bool IsActualSize { get => Scaling == ScalingMode.ActualSize; set { if (value) Scaling = ScalingMode.ActualSize; } }

    partial void OnScalingChanged(ScalingMode value) => OptionsChanged();

    [ObservableProperty]
    private bool _compatibilityMode;

    partial void OnCompatibilityModeChanged(bool value) => OptionsChanged();

    [ObservableProperty]
    private string _pdfFolder;

    partial void OnPdfFolderChanged(string value) => OptionsChanged();

    [RelayCommand]
    private void ChoosePdfFolder()
    {
        if (_s.Dialogs.ChooseFolder("Choose where to save the PDFs", Directory.Exists(PdfFolder) ? PdfFolder : null) is { } folder)
            PdfFolder = folder;
    }


    private async Task LoadCapabilitiesAsync(PrinterChoice? printer)
    {
        _capsLoad?.Cancel();
        _capsLoad = new CancellationTokenSource();
        var ct = _capsLoad.Token;
        _caps = null;
        Options = null;
        IsLoadingCapabilities = printer is not null;
        RaiseOptions();
        if (printer is null)
            return;

        PrinterCapabilities caps;
        try
        {
            caps = await _s.Catalog.GetCapabilitiesAsync(printer.Name, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            _s.Log.Error($"Could not read what '{printer.Name}' can do.", ex);
            caps = PrinterCapabilities.Unknown(printer.IsVirtual);
        }
        if (ct.IsCancellationRequested || !Equals(SelectedPrinter, printer))
            return;

        _caps = caps;
        Options = OptionRules.For(caps);
        _loadingSettings = true;
        CopiesMax = SavedSettingCheck.CopiesLimit(caps);
        CopiesNote = caps.MaxCopies > 1 ? null
            : "This printer cannot make copies by itself. FolderToPaper will send the pages again for each copy.";
        SyncInPlace(PaperChoices, [MatchEachFile, .. Options.PaperNames]);
        _loadingSettings = false;

        // B2: the printer's default saved setting, else its last used options, else factory defaults.
        // (After a crash: the interrupted run's own options instead.)
        var defaultName = _s.Presets.DefaultFor(printer.Name);
        if (_pendingRecovered is { } recovered)
        {
            _pendingRecovered = null;
            ReloadSavedList(printer.Name, recovered.Name);
            ApplyChoices(recovered.Choices, fromSaved: recovered.Name is not null);
        }
        else if (defaultName is not null && _s.Presets.Get(printer.Name, defaultName) is { } preset)
        {
            ReloadSavedList(printer.Name, preset.Name);
            ApplyChoices(preset.Choices, fromSaved: true);
        }
        else
        {
            ReloadSavedList(printer.Name, null);
            ApplyChoices(_s.Presets.LastUsed(printer.Name) ?? PrintChoices.Factory, fromSaved: false);
        }
        IsLoadingCapabilities = false;
        RaiseOptions();
    }

    // ----------------------------------------------------------------- saved settings (step 06)

    public ObservableCollection<SavedChoice> SavedSettings { get; } = [new SavedChoice(null, false)];

    [ObservableProperty]
    private SavedChoice? _selectedSaved;

    /// <summary>Plain words next to the saved settings: "Saved.", a store problem, or an import result. Stays until the next action.</summary>
    [ObservableProperty]
    private string? _savedMessage;

    /// <summary>What was changed because the printer cannot do it (B3), shown once next to the settings.</summary>
    public ObservableCollection<string> Adjustments { get; } = [];

    public bool HasSavedChoice => SelectedSaved?.Name is not null;

    /// <summary>The options as they were applied (after the printer check); "(changed)" compares against these.</summary>
    private PrintChoices _applied = PrintChoices.Factory;
    private bool _applying;
    private (string? Name, PrintChoices Choices)? _pendingRecovered;

    /// <summary>The options on screen now, as saved settings hold them.</summary>
    public PrintChoices CurrentChoices() => new()
    {
        Copies = Copies,
        Duplex = Duplex,
        Colour = Colour,
        FixedPaperName = FixedPaper,
        Scaling = Scaling,
        Render = CompatibilityMode ? RenderMode.Bitmap300 : RenderMode.DirectToPrinter,
        PdfOutputFolder = IsPdfPrinter ? PdfFolder : null,
    };

    /// <summary>Puts options on screen after checking them against the printer (B3), with a message for each change.</summary>
    private void ApplyChoices(PrintChoices wanted, bool fromSaved)
    {
        var check = _caps is null ? new SavedSettingCheck.Result(wanted, []) : SavedSettingCheck.Apply(wanted, _caps);
        _applying = true;
        try
        {
            Copies = check.Choices.Copies;
            Duplex = check.Choices.Duplex;
            Colour = check.Choices.Colour;
            FixedPaper = check.Choices.FixedPaperName;
            Scaling = check.Choices.Scaling;
            CompatibilityMode = check.Choices.Render == RenderMode.Bitmap300;
            PdfFolder = check.Choices.PdfOutputFolder ?? _s.DefaultPdfFolder;
        }
        finally
        {
            _applying = false;
        }
        _applied = CurrentChoices();
        Adjustments.Clear();
        // Last used options are corrected quietly only when nothing was saved by name; saved settings always say so.
        foreach (var m in check.Messages)
            Adjustments.Add(fromSaved ? m : m.Replace("These saved settings asked", "The last settings used asked", StringComparison.Ordinal));
        if (SelectedSaved is not null) SelectedSaved.IsChanged = false;
        OnPropertyChanged(nameof(HasAdjustments));
    }

    public bool HasAdjustments => Adjustments.Count > 0;

    private void OptionsChanged()
    {
        if (_applying || _loadingSettings || SelectedPrinter is not { } printer || IsLoadingCapabilities)
            return;
        var now = CurrentChoices();
        if (SelectedSaved is { Name: not null } chosen)
            chosen.IsChanged = !now.SameOptions(_applied); // B4: "(changed)" until Save; nothing is saved by itself
        _s.Presets.SetLastUsed(printer.Name, now);        // B2: remembered per printer
        SavedMessage = null;
    }

    private void ReloadSavedList(string printer, string? select)
    {
        _loadingSettings = true;
        try
        {
            var defaultName = _s.Presets.DefaultFor(printer);
            SavedSettings.Clear();
            SavedSettings.Add(new SavedChoice(null, false));
            foreach (var preset in _s.Presets.For(printer))
                SavedSettings.Add(new SavedChoice(preset.Name, string.Equals(preset.Name, defaultName, StringComparison.OrdinalIgnoreCase)));
            SelectedSaved = SavedSettings.FirstOrDefault(c => c.Name is not null && string.Equals(c.Name, select, StringComparison.OrdinalIgnoreCase))
                            ?? SavedSettings[0];
        }
        finally
        {
            _loadingSettings = false;
        }
        OnPropertyChanged(nameof(HasSavedChoice));
        OnPropertyChanged(nameof(DefaultButtonText));
    }

    partial void OnSelectedSavedChanged(SavedChoice? value)
    {
        OnPropertyChanged(nameof(HasSavedChoice));
        OnPropertyChanged(nameof(DefaultButtonText));
        if (_loadingSettings || value?.Name is not { } name || SelectedPrinter is not { } printer)
            return;
        if (_s.Presets.Get(printer.Name, name) is { } preset)
        {
            ApplyChoices(preset.Choices, fromSaved: true);
            _s.Presets.SetLastUsed(printer.Name, CurrentChoices());
        }
        SavedMessage = null;
    }

    private List<string> SavedNames() => SelectedPrinter is { } p ? _s.Presets.For(p.Name).Select(x => x.Name).ToList() : [];

    /// <summary>"Save these settings": into the chosen saved setting, or asks for a name.</summary>
    [RelayCommand]
    private void SaveSettings()
    {
        if (SelectedPrinter is not { } printer) return;
        if (SelectedSaved?.Name is not { } name)
        {
            SaveAsNew();
            return;
        }
        if (_s.Presets.Update(printer.Name, name, CurrentChoices()))
        {
            _applied = CurrentChoices();
            SelectedSaved.IsChanged = false;
            SavedMessage = PresetMessages.Saved;
        }
    }

    [RelayCommand]
    private void SaveAsNew()
    {
        if (SelectedPrinter is not { } printer) return;
        var names = SavedNames();
        if (names.Count >= SavedSettingNames.MaxPerPrinter)
        {
            SavedMessage = $"This printer already has {SavedSettingNames.MaxPerPrinter} saved settings. Delete one first.";
            return;
        }
        var name = _s.Dialogs.AskText(new TextRequest("Save as new",
            $"Name for these settings for {printer.Name}, for example Invoices:", "Save", n => SavedSettingNames.Problem(n, names)));
        if (name is null) return;
        if (_s.Presets.Add(printer.Name, name, CurrentChoices()) is { } problem)
        {
            SavedMessage = problem;
            return;
        }
        ReloadSavedList(printer.Name, name);
        _applied = CurrentChoices();
        SavedMessage = PresetMessages.Saved;
    }

    public string DefaultButtonText => SelectedSaved is { IsDefault: true } ? "Remove default" : "Use as default for this printer";

    public const string RenameText = "Rename";
    public const string DeleteText = "Delete";
    public const string ExportText = "Export all saved settings...";
    public const string ImportText = "Import saved settings...";
    public const string CancelText = "Cancel";

    /// <summary>The Manage choices in the big-button question window.</summary>
    [RelayCommand]
    private void Manage()
    {
        if (SelectedPrinter is not { } printer) return;
        var buttons = new List<string>();
        if (SelectedSaved?.Name is not null)
            buttons.AddRange([RenameText, DeleteText, DefaultButtonText]);
        buttons.AddRange([ExportText, ImportText, CancelText]);
        var message = SelectedSaved?.Name is { } n
            ? $"Saved settings '{n}' for {printer.Name}. What do you want to do?"
            : $"Saved settings for {printer.Name}. Choose saved settings in the list to rename, delete or make them the default.";
        var answer = _s.Dialogs.Ask(new AskRequest("Manage saved settings", message, buttons, Default: buttons.Count - 1, Cancel: buttons.Count - 1));
        if (answer < 0 || answer >= buttons.Count) return;
        switch (buttons[answer])
        {
            case RenameText: Rename(); break;
            case DeleteText: Delete(); break;
            case ExportText: Export(); break;
            case ImportText: Import(); break;
            case CancelText: break;
            default: ToggleDefault(); break;
        }
    }

    public void Rename()
    {
        if (SelectedPrinter is not { } printer || SelectedSaved?.Name is not { } old) return;
        var names = SavedNames();
        var name = _s.Dialogs.AskText(new TextRequest("Rename", $"New name for '{old}':", "Rename",
            n => SavedSettingNames.Problem(n, names, except: old))
        { Initial = old });
        if (name is null) return;
        if (_s.Presets.Rename(printer.Name, old, name) is { } problem)
        {
            SavedMessage = problem;
            return;
        }
        var changed = SelectedSaved.IsChanged;
        ReloadSavedList(printer.Name, name);
        SelectedSaved!.IsChanged = changed;
        SavedMessage = $"Renamed to '{name.Trim()}'.";
    }

    public void Delete()
    {
        if (SelectedPrinter is not { } printer || SelectedSaved?.Name is not { } name) return;
        if (_s.Dialogs.Ask(new AskRequest("Delete", $"Delete saved settings '{name}'?", ["Delete", "Keep"], Default: 1, Cancel: 1)) != 0)
            return;
        _s.Presets.Delete(printer.Name, name);
        ReloadSavedList(printer.Name, null); // the options on screen stay as they are
        SavedMessage = $"'{name}' was deleted.";
    }

    public void ToggleDefault()
    {
        if (SelectedPrinter is not { } printer || SelectedSaved?.Name is not { } name) return;
        var makeDefault = !SelectedSaved.IsDefault;
        _s.Presets.SetDefault(printer.Name, makeDefault ? name : null);
        var changed = SelectedSaved.IsChanged;
        ReloadSavedList(printer.Name, name);
        SelectedSaved!.IsChanged = changed;
        SavedMessage = makeDefault
            ? $"'{name}' is now used whenever you choose {printer.Name}."
            : $"{printer.Name} has no default saved settings now.";
    }

    public void Export()
    {
        if (_s.Presets.Count == 0)
        {
            SavedMessage = "There are no saved settings to export yet.";
            return;
        }
        if (_s.Dialogs.ChooseSaveFile("Export saved settings", "FolderToPaper saved settings.json") is not { } path) return;
        try
        {
            File.WriteAllText(path, _s.Presets.Export());
            SavedMessage = $"{_s.Presets.Count:N0} saved settings were exported.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _s.Log.Error("Export of saved settings failed.", ex);
            SavedMessage = "FolderToPaper could not write this file. Choose another folder, then try again.";
        }
    }

    public void Import()
    {
        if (_s.Dialogs.ChooseOpenFile("Import saved settings") is not { } path) return;
        var plan = _s.Presets.PlanImport(path, out var problem);
        if (plan is null)
        {
            _s.Dialogs.Ask(new AskRequest("Import saved settings", problem ?? PresetMessages.ImportNotValid, ["OK"], 0, 0));
            SavedMessage = problem;
            return;
        }
        if (plan.Entries.Count == 0)
        {
            _s.Dialogs.Ask(new AskRequest("Import saved settings", plan.Summary + " Nothing to import.", ["OK"], 0, 0));
            return;
        }
        // A plain summary before anything changes; duplicates: Keep both, Replace or Skip.
        List<string> buttons = plan.Duplicates > 0 ? ["Keep both", "Replace", "Skip", CancelText] : ["Import", CancelText];
        var answer = _s.Dialogs.Ask(new AskRequest("Import saved settings", plan.Summary, buttons, Default: 0, Cancel: buttons.Count - 1));
        if (answer < 0 || buttons[answer] == CancelText) return;
        var mode = buttons[answer] switch { "Replace" => ImportDuplicates.Replace, "Skip" => ImportDuplicates.Skip, _ => ImportDuplicates.KeepBoth };
        var count = _s.Presets.ApplyImport(plan, mode);
        if (SelectedPrinter is { } printer)
        {
            // If the import brought a default for this printer, choose it now (and use its options).
            var importedDefault = plan.Entries.Any(e => e.IsDefault && string.Equals(e.Printer, printer.Name, StringComparison.OrdinalIgnoreCase))
                ? _s.Presets.DefaultFor(printer.Name) : null;
            ReloadSavedList(printer.Name, importedDefault ?? SelectedSaved?.Name);
            if (importedDefault is not null && _s.Presets.Get(printer.Name, importedDefault) is { } preset)
            {
                ApplyChoices(preset.Choices, fromSaved: true);
                _s.Presets.SetLastUsed(printer.Name, CurrentChoices());
            }
        }
        SavedMessage = count == 1 ? "1 saved setting was imported." : $"{count:N0} saved settings were imported.";
    }

    /// <summary>", using 'Invoices'" / ", using 'Invoices' (changed)" / "" for the confirmation.</summary>
    public string? UsedSettingName => SelectedSaved?.Name is { } n ? $"'{n}'" + (SelectedSaved.IsChanged ? " (changed)" : "") : null;

    /// <summary>
    /// Makes the list equal to <paramref name="wanted"/> without removing items that stay. Clearing it instead made the
    /// Paper box lose "Match each file": WPF read the value back while the list was empty and never tried again, so the
    /// box stayed blank (found by the step 10 keyboard check).
    /// </summary>
    public static void SyncInPlace(ObservableCollection<string> list, IReadOnlyList<string> wanted)
    {
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < list.Count && list[i] == wanted[i])
                continue;
            var at = -1;
            for (var j = i + 1; j < list.Count; j++)
                if (list[j] == wanted[i]) { at = j; break; }
            if (at >= 0) list.Move(at, i);
            else list.Insert(i, wanted[i]);
        }
        while (list.Count > wanted.Count)
            list.RemoveAt(list.Count - 1);
    }

    private void RaiseOptions()
    {
        foreach (var name in new[]
                 {
                     nameof(Options), nameof(CanBothSides), nameof(CanLongEdge), nameof(CanShortEdge), nameof(SidesReason),
                     nameof(CanColour), nameof(ColourReason), nameof(CanFixedPaper), nameof(PaperReason), nameof(SelectedPaper),
                     nameof(IsOneSide), nameof(IsLongEdge), nameof(IsShortEdge), nameof(IsColour), nameof(IsBlackAndWhite),
                 })
            OnPropertyChanged(name);
        RefreshPrintButton();
    }

    // ----------------------------------------------------------------- print button

    [ObservableProperty]
    private string _printButtonText = "Print";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PrintCommand))]
    private bool _canPrint;

    /// <summary>Why Print is disabled, in plain words; null when it can be pressed.</summary>
    [ObservableProperty]
    private string? _printBlockedReason;

    public void RefreshPrintButton()
    {
        var totals = JobList.Totals(_files.Items);
        PrintButtonText = totals.Ticked == 0 ? "Print"
            : totals.UnknownPages > 0 ? $"Print {totals.Ticked:N0} {(totals.Ticked == 1 ? "file" : "files")}" // Office pages are not known yet
            : $"Print {totals.Ticked:N0} {(totals.Ticked == 1 ? "file" : "files")} ({totals.PagesTicked:N0} {(totals.PagesTicked == 1 ? "page" : "pages")})";
        PrintBlockedReason =
            IsRunActive ? "Printing is in progress."
            : SelectedPrinter is null ? (IsLoadingPrinters ? "Looking for printers..." : "Choose a printer first.")
            : _files.IsBusy ? "Wait until all files have been read."
            : IsLoadingCapabilities ? "Reading what the printer can do..."
            : totals.Ticked == 0 ? (_files.HasItems ? "Tick at least one file to print." : "Choose a folder first.")
            : null;
        CanPrint = PrintBlockedReason is null;
    }

    /// <summary>The question on the confirmation dialog, for example "Print 498 files (4,213 pages) on Canon, one side, colour, 1 copy?".</summary>
    public string ConfirmText(JobTotals totals)
    {
        var copies = Copies == 1 ? "1 copy" : $"{Copies:N0} copies";
        var using_ = UsedSettingName is { } used ? $", using {used}" : "";
        var pages = $"{totals.PagesTicked:N0} {(totals.PagesTicked == 1 ? "page" : "pages")}";
        var office = $"{totals.UnknownPages:N0} Office {(totals.UnknownPages == 1 ? "file" : "files")}";
        if (totals.UnknownPages > 0)
            pages = totals.PagesTicked == 0 ? office : pages + " and " + office; // "(6 Office files)", not "(0 pages and ...)"
        return $"Print {totals.Ticked:N0} {(totals.Ticked == 1 ? "file" : "files")} ({pages}) on {SelectedPrinter?.Name}{using_}, " +
               $"{SidesText}, {ColourText}, {copies}?";
    }

    /// <summary>Fast check before printing: paper sizes the printer does not have, printer offline, other warnings.</summary>
    public List<string> PreCheckWarnings(IReadOnlyList<PrintJobItem> ticked)
    {
        var warnings = new List<string>();
        if (FixedPaper is null && _caps is { IsKnown: true, PaperSizes.Count: > 0 } caps)
        {
            var missing = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var item in ticked)
            {
                var need = item.PageSizes.FirstOrDefault(p => PaperMatcher.Match(p, caps.PaperSizes) is null);
                if (item.PageSizes.Count == 0 || need == default)
                    continue;
                var name = PaperNames.Describe(need);
                missing[name] = missing.GetValueOrDefault(name) + 1;
            }
            foreach (var (paper, count) in missing.OrderByDescending(m => m.Value))
                warnings.Add(count == 1
                    ? $"1 file needs {paper} paper. This printer does not have it. That file will be marked Failed and skipped."
                    : $"{count:N0} files need {paper} paper. This printer does not have it. Those {count:N0} files will be marked Failed and skipped.");
        }
        if (SelectedPrinter?.Status == PrinterStatus.Offline)
            warnings.Add("The printer shows as offline. Check that it is on and connected before printing.");
        else if (SelectedPrinter?.Status == PrinterStatus.Error)
            warnings.Add("The printer shows that it needs attention. Check it before printing.");
        if (OtherVirtualWarning is { } v)
            warnings.Add(v);
        var office = ticked.Count(i => i.Kind == FileKind.Office);
        if (office > 0)
            warnings.Add(office == 1
                ? "The paper of the Office file cannot be checked before printing. Pages on paper this printer does not have are fitted onto its own paper."
                : $"The paper of the {office:N0} Office files cannot be checked before printing. Pages on paper this printer does not have are fitted onto its own paper.");
        if (FixedPaper is null && ticked.Any(i => i.Kind == FileKind.Picture))
            warnings.Add("Pictures print on this printer's own paper, one page per picture.");
        if (IsPdfPrinter)
            warnings.Add($"The PDFs will be saved in {PdfFolder}.");
        return warnings;
    }

    /// <summary>
    /// Office programs the user has open that this run would need. FolderToPaper never uses them, so the run does not start
    /// ("Word is open. Close Word, then press Print.").
    /// </summary>
    public IReadOnlyList<OfficeApp> OfficeInTheWay(IReadOnlyList<PrintJobItem> ticked)
    {
        if (_s.Office is not { } office)
            return [];
        var needed = ticked.Where(i => i.Kind == FileKind.Office).Select(i => FileKinds.AppFor(i.Path)).OfType<OfficeApp>().ToHashSet();
        if (needed.Count == 0)
            return [];
        return office.OpenByUser().Where(needed.Contains).Distinct().OrderBy(a => a).ToList();
    }

    [RelayCommand(CanExecute = nameof(CanPrint))]
    private async Task PrintAsync()
    {
        RefreshPrintButton();
        if (!CanPrint || SelectedPrinter is not { } printer)
            return;
        var ticked = _files.Items.Where(i => i.IsTicked).ToList();
        var totals = JobList.Totals(_files.Items);
        if (OfficeInTheWay(ticked) is { Count: > 0 } open)
        {
            _s.Dialogs.Ask(new AskRequest("Print", RunMessages.OfficeOpenBeforePrint(open), ["OK"], Default: 0, Cancel: 0));
            return;
        }
        var answer = _s.Dialogs.Ask(new AskRequest("Print", ConfirmText(totals), ["Print", "Cancel"], Default: 0, Cancel: 1)
        {
            Points = PreCheckWarnings(ticked),
        });
        if (answer != 0)
            return;
        await StartRunAsync(printer.Name);
    }

    private RunSettings CurrentRunSettings(string printer) => new(printer)
    {
        Copies = Copies,
        Duplex = Duplex,
        Colour = Colour,
        PaperMode = FixedPaper is null ? PaperMode.MatchEachFile : PaperMode.Fixed,
        FixedPaperName = FixedPaper,
        Scaling = Scaling,
        WhenPaperMissing = MissingPaperAction.Fail,
        Render = CompatibilityMode ? RenderMode.Bitmap300 : RenderMode.DirectToPrinter,
        CopiesMode = CopiesMode.Auto,
    };

    private async Task StartRunAsync(string printer)
    {
        var settings = CurrentRunSettings(printer);
        Func<RunFile, string?>? output = null;
        if (IsPdfPrinter)
        {
            try
            {
                Directory.CreateDirectory(PdfFolder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _s.Log.Error("Could not create the folder for the PDFs.", ex);
                _s.Dialogs.Ask(new AskRequest("Print",
                    "FolderToPaper could not make the folder for the PDFs. Choose another folder, then press Print again.", ["OK"], 0, 0));
                return;
            }
            var names = new PdfOutputNames(PdfFolder, _s.OutputExists);
            output = f => names.For(f.Path);
        }

        // A file ticked again after an earlier run starts fresh: its old Sent or Failed must not count in this run.
        foreach (var item in _files.Items.Where(i => i.IsTicked && i.Status != JobStatus.Waiting))
        {
            item.Status = JobStatus.Waiting;
            item.ErrorText = null;
        }
        var savedName = SelectedSaved?.Name is { } chosen ? chosen + (SelectedSaved.IsChanged ? " (changed)" : "") : null;
        _plan = RunPlan.FromTicked(_files.Items, settings, _carryOver, savedName);
        _carryOver = [];
        var reports = _s.ReportsFolder;
        var log = _s.Log;
        _runner = new JobRunner(_s.Engine, new JobRunnerOptions
        {
            Gate = _s.Gate, Power = _s.Power, Journal = _s.Journal, History = _s.History, Log = _s.Log,
            Inspect = _s.Inspect, OutputFileFor = output, PrintedFiles = _s.PrintedFiles,
            Office = _s.Office, ConvertFolder = _s.ConvertFolder,
            // Saved after every run that ends normally (also Stop and a resumed run); never fails the run.
            WriteReport = (plan, summary) => RunReportWriter.Write(RunReportData.From(plan, summary), reports, log),
        });
        ReportPath = null;
        _runner.StateChanged += (_, _) => _dispatcher.BeginInvoke(RefreshRun);
        _runner.Warning += (_, w) => _dispatcher.BeginInvoke(() => RunWarning = w.Message);
        _files.ShowProblemsOnly = false;
        Summary = null;
        RunWarning = null;
        _progress = null;
        FollowPrinting = true;
        _lastState = RunState.Idle;
        IsRunActive = true;
        _files.IsLocked = true;
        RefreshRun();
        _s.Log.Info($"Run {_plan.RunId}: {_plan.Items.Count} file(s) on '{printer}'.");

        var progress = new UiProgress(this);
        RunSummary summary;
        try
        {
            summary = await _runner.RunAsync(_plan, progress);
        }
        catch (Exception ex)
        {
            _s.Log.Error("The run failed unexpectedly.", ex);
            summary = RunSummary.From(_plan, DateTime.UtcNow, DateTime.UtcNow, RunEnd.Interrupted);
        }
        Finish(summary);
    }

    private sealed class UiProgress(PrintViewModel vm) : IProgress<RunProgress>
    {
        public void Report(RunProgress value)
        {
            Volatile.Write(ref vm._latest, value);
            if (Interlocked.Exchange(ref vm._progressQueued, 1) == 0)
                vm._dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    Interlocked.Exchange(ref vm._progressQueued, 0);
                    vm.ApplyProgress(Volatile.Read(ref vm._latest));
                });
        }
    }

    private RunProgress? _latest;
    private RunState _lastState;
    private int _progressQueued;

    // ----------------------------------------------------------------- run panel

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSettingsVisible))]
    private bool _isRunActive;

    public bool IsSettingsVisible => !IsRunActive && Summary is null;

    [ObservableProperty]
    private string _runTitle = "";

    [ObservableProperty]
    private string? _currentFileName;

    [ObservableProperty]
    private string? _pageText;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private double _progressMaximum = 1;

    [ObservableProperty]
    private string? _timeLeftText;

    [ObservableProperty]
    private int _printedCount;

    [ObservableProperty]
    private int _sentCount;

    [ObservableProperty]
    private int _failedCount;

    [ObservableProperty]
    private int _waitingCount;

    [ObservableProperty]
    private int _checkCount;

    [ObservableProperty]
    private string? _runStateText;

    [ObservableProperty]
    private bool _canPause;

    [ObservableProperty]
    private bool _canResume;

    [ObservableProperty]
    private bool _canStop;

    [ObservableProperty]
    private string? _runWarning;

    /// <summary>Keep the file being printed in view. On at the start of each run; turns off when the user scrolls.</summary>
    [ObservableProperty]
    private bool _followPrinting = true;

    [ObservableProperty]
    private BannerKind _banner;

    [ObservableProperty]
    private string? _bannerText;

    [ObservableProperty]
    private bool _bannerShowsContinue;

    [ObservableProperty]
    private string _bannerContinueText = "Continue";

    [ObservableProperty]
    private bool _bannerShowsPrintAgain;

    [ObservableProperty]
    private TaskbarState _taskbarState;

    [ObservableProperty]
    private double _taskbarProgress;

    private void ApplyProgress(RunProgress? p)
    {
        if (p is null || !IsRunActive) return;
        _progress = p;
        var total = Math.Max(1, p.FilesTotal);
        var current = Math.Min(p.CurrentIndex + 1, p.FilesTotal);
        RunTitle = p.FilesTotal == 0 ? "Printing" : $"Printing file {current:N0} of {p.FilesTotal:N0}";
        CurrentFileName = p.CurrentName;
        PageText = p.PagesTotal > 0 ? $"Page {Math.Min(p.PagesSent + 1, p.PagesTotal):N0} of {p.PagesTotal:N0}" : null;
        var fraction = p.PagesTotal > 0 ? Math.Clamp((double)p.PagesSent / p.PagesTotal, 0, 1) : 0;
        ProgressMaximum = total;
        ProgressValue = Math.Min(total, p.FilesDone + (p.FilesDone < p.FilesTotal ? fraction : 0));
        TimeLeftText = p.TimeLeftText is { } t ? char.ToUpperInvariant(t[0]) + t[1..] : null;
        TaskbarProgress = ProgressValue / total;
        CountStatuses();
        if (_plan is not null && p.CurrentIndex < _plan.Items.Count)
            CurrentItemChanged?.Invoke(_plan.Items[p.CurrentIndex]);
    }

    private void CountStatuses()
    {
        if (_plan is null) return;
        int printed = 0, sent = 0, failed = 0, waiting = 0, check = 0;
        foreach (var item in _plan.Items)
        {
            switch (item.Status)
            {
                case JobStatus.Printed: printed++; break;
                case JobStatus.Sent: sent++; break;
                case JobStatus.Waiting or JobStatus.Printing: waiting++; break;
                case JobStatus.CheckThePrinter: check++; break;
                default: failed++; break;
            }
        }
        (PrintedCount, SentCount, FailedCount, WaitingCount, CheckCount) = (printed, sent, failed, waiting, check);
    }

    private void RefreshRun()
    {
        if (_runner is null || !IsRunActive) return;
        var state = _runner.State;
        var reason = _runner.PauseReason;
        var wasPaused = _lastState == RunState.Paused;
        _lastState = state;
        CountStatuses();

        Banner = state == RunState.Paused ? reason switch
        {
            PauseReason.PrinterNotAvailable => BannerKind.PrinterNotAvailable,
            PauseReason.CheckThePrinter => BannerKind.CheckThePrinter,
            PauseReason.PrinterNeedsAttention => BannerKind.NeedsAttention,
            PauseReason.CancelledInWindows => BannerKind.CancelledInWindows,
            PauseReason.OfficeOpen => BannerKind.OfficeOpen,
            _ => BannerKind.None,
        } : BannerKind.None;
        BannerText = Banner switch
        {
            BannerKind.None => null,
            BannerKind.CheckThePrinter => _runner.PauseMessage,
            _ => _runner.PauseMessage,
        };
        BannerShowsContinue = Banner is BannerKind.PrinterNotAvailable or BannerKind.CheckThePrinter or BannerKind.CancelledInWindows
            or BannerKind.OfficeOpen;
        BannerContinueText = Banner is BannerKind.PrinterNotAvailable or BannerKind.OfficeOpen ? "Continue" : "Continue with the next file";
        BannerShowsPrintAgain = Banner == BannerKind.CheckThePrinter;

        RunStateText = state switch
        {
            RunState.Pausing => "Pausing after this file...",
            RunState.Paused when reason == PauseReason.User => "Printing is paused. Press Resume to print the next file.",
            RunState.Paused => "Printing is waiting. See the message above.",
            RunState.Stopping => "Stopping after this file...",
            _ => null,
        };
        CanPause = state == RunState.Running;
        CanResume = state is RunState.Paused or RunState.Pausing && reason is PauseReason.User or PauseReason.None;
        CanStop = state is RunState.Running or RunState.Pausing or RunState.Paused;
        TaskbarState = state is RunState.Paused or RunState.Pausing ? TaskbarState.Paused : TaskbarState.Normal;
        if (state == RunState.Paused && !wasPaused)
            AttentionNeeded?.Invoke();
    }

    /// <summary>FolderToPaper is crashing: stop the run where it is and leave the journal for recovery.</summary>
    public void HaltForCrash() => _runner?.Halt();

    [RelayCommand]
    private void Pause() => _runner?.Pause();

    [RelayCommand]
    private void Resume() => _runner?.Resume(ResumeDecision.Continue);

    [RelayCommand]
    private void StopAfterThisFile() => _runner?.StopAfterThisFile();

    public const string StopNowQuestion = "The file being printed may come out incomplete. Stop now?";

    [RelayCommand]
    private void StopNow()
    {
        if (_runner is null) return;
        if (_s.Dialogs.Ask(new AskRequest("Stop now", StopNowQuestion, ["Stop now", "Keep printing"], Default: 1, Cancel: 1)) == 0)
            _runner.StopNow();
    }

    [RelayCommand]
    private void BannerContinue() => _runner?.Resume(ResumeDecision.Continue);

    public string PrintAgainQuestion => $"Print {_plan?.Items.FirstOrDefault(i => i.Status == JobStatus.CheckThePrinter)?.Name ?? "this file"} again? " +
                                        "Only do this if it did not come out of the printer.";

    [RelayCommand]
    private void BannerPrintAgain()
    {
        if (_runner is null) return;
        if (_s.Dialogs.Ask(new AskRequest("Print this file again", PrintAgainQuestion, ["Print it again", "Go back"], Default: 1, Cancel: 1)) == 0)
            _runner.Resume(ResumeDecision.PrintAgain);
    }

    /// <summary>Stop on a banner. While the printer needs attention the file is already sent; the wait just ends.</summary>
    [RelayCommand]
    private void BannerStop()
    {
        if (_runner is null) return;
        if (Banner == BannerKind.NeedsAttention)
            _runner.StopAfterThisFile();
        else
            _runner.Resume(ResumeDecision.Stop);
    }

    // ----------------------------------------------------------------- finished

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSettingsVisible), nameof(IsSummaryVisible))]
    private string? _summary;

    public bool IsSummaryVisible => Summary is not null;

    public ObservableCollection<ProblemFile> Problems { get; } = [];

    public RunSummary? LastSummary { get; private set; }

    private void Finish(RunSummary summary)
    {
        LastSummary = summary;
        IsRunActive = false;
        _files.IsLocked = false;
        Banner = BannerKind.None;
        BannerText = null;
        RunStateText = null;
        CanPause = CanResume = CanStop = false;
        CountStatuses();

        Problems.Clear();
        foreach (var item in _plan?.Items.Where(i => StatusWords.IsProblem(i.Status)) ?? [])
            Problems.Add(new ProblemFile(item.Name, item.ErrorText ?? item.StatusText, item.Status == JobStatus.CheckThePrinter));
        ReportPath = summary.ReportPath;
        Summary = SummaryText(summary.End, PrintedCount, SentCount, FailedCount, CheckCount, WaitingCount)
                  + (_plan?.SavedSettingName is { } used ? $" Saved settings used: '{used}'." : "");
        TaskbarState = summary.End == RunEnd.Completed && FailedCount + CheckCount == 0 ? TaskbarState.None : TaskbarState.Error;
        TaskbarProgress = summary.End == RunEnd.Completed ? 1 : TaskbarProgress;
        if (TaskbarState == TaskbarState.None) TaskbarProgress = 0;
        _files.RefreshTotals();
        RefreshPrintButton();
        _s.Log.Info($"Run {summary.RunId} ended: {summary.End}, sent {SentCount}, problems {FailedCount + CheckCount}, waiting {WaitingCount}.");
        AttentionNeeded?.Invoke();
        if (_closeWhenFinished)
            CloseRequested?.Invoke();
    }

    /// <summary>
    /// "Done. 498 files printed." / "Done. 490 files printed, 8 sent (not confirmed)." / "Stopped. 37 files printed.
    /// 461 not printed." / "... 2 failed. 1 needs checking."
    /// </summary>
    public static string SummaryText(RunEnd end, int printed, int sent, int failed, int needsChecking, int notPrinted)
    {
        string Files(int n) => n == 1 ? "1 file" : $"{n:N0} files";
        var text = end switch
        {
            RunEnd.Completed => "Done.",
            RunEnd.Stopped => "Stopped.",
            _ => "Printing stopped because of an unexpected problem.",
        };
        text += sent == 0 ? $" {Files(printed)} printed."
            : printed == 0 ? $" {Files(sent)} sent (not confirmed)."
            : $" {Files(printed)} printed, {sent:N0} sent (not confirmed).";
        if (failed > 0) text += $" {failed:N0} failed.";
        if (needsChecking > 0) text += needsChecking == 1 ? " 1 needs checking." : $" {needsChecking:N0} need checking.";
        if (notPrinted > 0) text += $" {notPrinted:N0} not printed.";
        return text;
    }

    [RelayCommand]
    private void ShowProblems() => _files.ShowProblemsOnly = true;

    /// <summary>The HTML report of the last run, or null when it could not be written.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    [NotifyCanExecuteChangedFor(nameof(OpenReportCommand))]
    private string? _reportPath;

    public bool HasReport => ReportPath is not null;

    [RelayCommand(CanExecute = nameof(HasReport))]
    private void OpenReport()
    {
        if (ReportPath is { } path)
            _s.Shell.OpenReport(path);
    }

    [RelayCommand]
    private void OpenReportsFolder() => _s.Shell.OpenFolder(_s.ReportsFolder);

    /// <summary>"What do these words mean?": one plain sentence per status word.</summary>
    [RelayCommand]
    private void ShowHelp() => _s.Dialogs.Ask(new AskRequest("What do these words mean?",
        "What the words in the Status column mean:", ["Close"], 0, 0)
    {
        Points = [.. StatusHelp.All.Select(h => $"{h.Word}: {h.Meaning}"), StatusHelp.FileTypesNote],
        // The same icon as in the list, so the word, the icon and the meaning are seen together.
        PointIcons = [.. StatusHelp.All.Select(h => h.Word switch
        {
            "Waiting" => "Icon.Waiting", "Printing" => "Icon.Printer", "Sent" => "Icon.Sent", "Printed" => "Icon.Printed",
            "Skipped" => "Icon.Skipped", "Check the printer" => "Icon.Warning", "Needs a password" => "Icon.Lock", _ => "Icon.Failed",
        }), "Icon.Files"],
    });

    [RelayCommand]
    private async Task ChooseAnotherFolderAsync()
    {
        CloseSummary();
        await _files.ChooseFolderCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void CloseSummary()
    {
        Summary = null;
        Problems.Clear();
        _files.ShowProblemsOnly = false;
        TaskbarState = TaskbarState.None;
        TaskbarProgress = 0;
    }

    // ----------------------------------------------------------------- closing the window

    public const string ClosingQuestion = "Printing is in progress.";

    /// <summary>Asked when the window is about to close. True: close now. False: keep the window open.</summary>
    public bool ConfirmClose()
    {
        if (!IsRunActive || _runner is null)
            return true;
        if (_closeWhenFinished)
            return false; // already stopping; the window closes when the current file is done
        var answer = _s.Dialogs.Ask(new AskRequest("FolderToPaper", ClosingQuestion,
            ["Keep printing", "Stop after this file and close"], Default: 0, Cancel: 0));
        if (answer != 1)
            return false;
        _closeWhenFinished = true;
        _runner.StopAfterThisFile();
        return false;
    }

    // ----------------------------------------------------------------- recovery

    /// <summary>
    /// After "Continue" on the recovery screen: the old settings, and the files that are not printed again
    /// (Sent and "Check the printer") are carried into the next run's journal and history.
    /// </summary>
    public async Task UseRecoveredRunAsync(RunSettings settings, IEnumerable<PrintJobItem> carryOver, string? savedSettingName = null)
    {
        _carryOver = carryOver.ToList();
        var choices = new PrintChoices
        {
            Copies = Math.Max(1, settings.Copies), Duplex = settings.Duplex, Colour = settings.Colour,
            FixedPaperName = settings.PaperMode == PaperMode.Fixed ? settings.FixedPaperName : null,
            Scaling = settings.Scaling, Render = settings.Render, PdfOutputFolder = PdfFolder,
        };
        // The saved-setting name without " (changed)": select it if it still exists.
        var name = savedSettingName?.Replace(" (changed)", "", StringComparison.Ordinal);
        if (Printers.Count == 0)
            await LoadPrintersAsync();
        await Ui.WaitAsync(() => !IsLoadingCapabilities);
        var printer = Printers.FirstOrDefault(p => string.Equals(p.Name, settings.PrinterName, StringComparison.OrdinalIgnoreCase));
        if (printer is null)
        {
            ApplyChoices(choices, fromSaved: false);
        }
        else
        {
            var exists = name is not null && _s.Presets.Get(printer.Name, name) is not null;
            _pendingRecovered = (exists ? name : null, choices);
            if (Equals(SelectedPrinter, printer))
                await LoadCapabilitiesAsync(printer);
            else
                SelectedPrinter = printer;
            await Ui.WaitAsync(() => !IsLoadingCapabilities);
            if (exists && SelectedSaved is { } chosen)
                chosen.IsChanged = savedSettingName != name || !CurrentChoices().SameOptions(_s.Presets.Get(printer.Name, name!)!.Choices);
        }
        RefreshPrintButton();
    }

    public IReadOnlyList<PrintJobItem> CarryOver => _carryOver;
}

internal static class Ui
{
    /// <summary>Waits on the screen thread (it keeps working) until the condition is true, at most 30 s.</summary>
    public static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 3000 && !condition(); i++)
            await Task.Delay(10);
    }
}
