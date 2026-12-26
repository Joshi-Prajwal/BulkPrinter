using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FolderToPaper.App.Services;
using FolderToPaper.Core;
using FolderToPaper.Pdf;

namespace FolderToPaper.App.ViewModels;

/// <summary>Theme and text size as the main screen needs them (ThemeService in the app, a fake in tests).</summary>
public interface IThemeSettings
{
    ThemeChoice Choice { get; }
    TextSize TextSize { get; }
    void SetChoice(ThemeChoice choice);
    void SetTextSize(TextSize size);
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IThemeSettings _theme;
    private readonly SettingsStore _store;
    private readonly FileLogger _log;
    private readonly RecoveryService? _recoveryService;
    private readonly Action _shutdown;
    private readonly string? _logsFolder;
    private readonly IShell _shell;
    private readonly object _settingsGate = new();
    private AppSettings _settings;

    public MainViewModel(IThemeSettings theme, SettingsStore store, AppSettings settings, PrintServices services,
        IPdfInspector inspector, FileLogger log, Dispatcher dispatcher,
        RecoveryReport? recovery = null, RecoveryService? recoveryService = null, Action? shutdown = null)
    {
        _theme = theme;
        _store = store;
        _settings = settings;
        _log = log;
        _recoveryService = recoveryService;
        _shutdown = shutdown ?? (() => { });
        _logsFolder = services.LogsFolder;
        _shell = services.Shell;
        Printers = new PrintersViewModel(services.Catalog, log);
        Files = new FilesViewModel(inspector, log, dispatcher, () => _settings, UpdateSettings, services.Office?.IsInstalled == true);
        Print = new PrintViewModel(services, Files, () => _settings, UpdateSettings, dispatcher);
        Files.PrintedFiles = services.PrintedFiles;
        History = new HistoryViewModel(() => services.History is FileRunHistory h ? h.Read() : [], services.Shell, log);
        if (recovery is not null)
            Recovery = new RecoveryViewModel(recovery, () => ContinueRecoveredAsync(recovery), StartOver, _shutdown);
    }

    public PrintersViewModel Printers { get; }

    /// <summary>"FolderToPaper version 0.10.0" (Printers page).</summary>
    public string VersionText { get; } = "FolderToPaper version " + Services.SelfTest.VersionText;

    public bool CanOpenLogs => _logsFolder is not null;

    [RelayCommand]
    private void OpenLogsFolder()
    {
        if (_logsFolder is not null) _shell.OpenFolder(_logsFolder);
    }
    public FilesViewModel Files { get; }
    public PrintViewModel Print { get; }
    public HistoryViewModel History { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainVisible))]
    private bool _isHistoryPageOpen;

    [RelayCommand]
    private async Task OpenHistoryAsync()
    {
        IsPrintersPageOpen = false;
        IsHistoryPageOpen = true;
        await History.LoadAsync(); // newest runs each time it opens
    }

    /// <summary>The recovery screen, shown before anything else; null when there is nothing to recover.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRecoveryVisible), nameof(IsMainVisible))]
    private RecoveryViewModel? _recovery;

    public bool IsRecoveryVisible => Recovery is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainVisible))]
    private bool _isPrintersPageOpen;

    public bool IsMainVisible => !IsRecoveryVisible && !IsPrintersPageOpen && !IsHistoryPageOpen;

    /// <summary>Called once the window is shown: list the printers for step 3.</summary>
    public Task StartAsync() => Print.LoadPrintersAsync();

    [RelayCommand]
    private async Task OpenPrintersAsync()
    {
        IsHistoryPageOpen = false;
        IsPrintersPageOpen = true;
        if (!Printers.HasLoaded)
            await Printers.RefreshCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void Back()
    {
        IsPrintersPageOpen = false;
        IsHistoryPageOpen = false;
    }

    // ----------------------------------------------------------------- recovery

    private async Task ContinueRecoveredAsync(RecoveryReport report)
    {
        Recovery = null;
        // Earlier runs first (carried over), then this run in its own order.
        var files = report.Files.Where(f => f.CarriedOver).Concat(report.Files.Where(f => !f.CarriedOver)).ToList();
        var status = new Dictionary<string, RecoveredStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
            status[f.File.Path] = f.Status;
        var items = files.Select(f => new PrintJobItem(f.File.Path, f.File.Name,
            f.File.ModifiedUtc == default ? default : f.File.ModifiedUtc.ToLocalTime(), f.File.Size)).ToList();

        await Files.LoadRecoveredAsync(items, item =>
        {
            switch (status.GetValueOrDefault(item.Path, RecoveredStatus.Waiting))
            {
                case RecoveredStatus.Printed:
                    item.Status = JobStatus.Printed;
                    item.IsTicked = false;
                    break;
                case RecoveredStatus.Sent:
                    item.Status = JobStatus.Sent; // sent but not confirmed: shown as Sent, never printed again
                    item.IsTicked = false;
                    break;
                case RecoveredStatus.Unknown:
                    // Never printed again by itself; the user may tick it after looking at the printer.
                    item.Status = JobStatus.CheckThePrinter;
                    item.ErrorText = PrintMessages.CheckPrinter;
                    item.IsTicked = false;
                    break;
            }
        });
        var carry = Files.Items.Where(i => i.Status is JobStatus.Printed or JobStatus.Sent or JobStatus.CheckThePrinter).ToList();
        await Print.UseRecoveredRunAsync(report.Settings, carry, report.SavedSetting);
        _log.Info($"Recovery: continue run {report.RunId} ({report.Sent} sent, {report.NeedsChecking} to check, {report.Waiting} waiting).");
    }

    private void StartOver()
    {
        _recoveryService?.Discard(); // kept as journal.last.jsonl
        Recovery = null;
        _log.Info("Recovery: start over; the old journal was put aside.");
    }

    // ----------------------------------------------------------------- theme and text size

    public static IReadOnlyList<string> ThemeChoices { get; } = ["Same as Windows", "Light", "Dark"];
    public static IReadOnlyList<string> TextSizeChoices { get; } = ["Normal", "Large", "Extra large"];

    /// <summary>0 Same as Windows, 1 Light, 2 Dark (the drop-down in the header).</summary>
    public int SelectedThemeIndex
    {
        get => (int)_theme.Choice;
        set
        {
            if (value is < 0 or > 2 || (ThemeChoice)value == _theme.Choice)
                return;
            var choice = (ThemeChoice)value;
            // Logged: a theme change "by itself" was seen once in a screenshot run (step 04 follow-up).
            _log.Info($"Theme choice changed to {choice} from the Theme drop-down.");
            _theme.SetChoice(choice);
            OnPropertyChanged();
            UpdateSettings(s => s with { Theme = choice });
        }
    }

    /// <summary>0 Normal (100 %), 1 Large (125 %), 2 Extra large (150 %).</summary>
    public int SelectedTextSizeIndex
    {
        get => (int)_theme.TextSize;
        set
        {
            if (value is < 0 or > 2 || (TextSize)value == _theme.TextSize)
                return;
            var size = (TextSize)value;
            _theme.SetTextSize(size);
            OnPropertyChanged();
            UpdateSettings(s => s with { TextSize = size });
        }
    }

    public AppSettings CurrentSettings { get { lock (_settingsGate) return _settings; } }

    /// <summary>Changes settings and saves them in the background (atomic write).</summary>
    private void UpdateSettings(Func<AppSettings, AppSettings> change)
    {
        lock (_settingsGate)
            _settings = change(_settings);
        _ = Task.Run(() =>
        {
            try
            {
                AppSettings toSave;
                lock (_settingsGate)
                    toSave = _settings; // the newest settings, even if this task runs after a later change
                lock (_store)
                    _store.Save(toSave);
            }
            catch (Exception ex)
            {
                _log.Error("Could not save settings.", ex);
            }
        });
    }
}
