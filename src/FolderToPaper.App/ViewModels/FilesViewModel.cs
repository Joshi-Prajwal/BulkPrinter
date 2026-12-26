using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using Microsoft.Win32;

namespace FolderToPaper.App.ViewModels;

/// <summary>Steps 1 and 2 of the main screen: choose a folder, read every file to print (PDFs, and pictures and Office files when ticked), show the list.</summary>
public sealed partial class FilesViewModel : ObservableObject
{
    private readonly IPdfInspector _inspector;
    private readonly FileLogger _log;
    private readonly Dispatcher _dispatcher;
    private readonly Func<AppSettings> _settings;
    private readonly Action<Func<AppSettings, AppSettings>> _updateSettings;
    private CancellationTokenSource? _scan;
    private string? _currentFolder;
    private bool _totalsQueued;

    public FilesViewModel(IPdfInspector inspector, FileLogger log, Dispatcher dispatcher,
        Func<AppSettings> settings, Action<Func<AppSettings, AppSettings>> updateSettings, bool officeAvailable = false)
    {
        _inspector = inspector;
        _log = log;
        _dispatcher = dispatcher;
        _settings = settings;
        _updateSettings = updateSettings;
        _includeSubfolders = settings().IncludeSubfolders;
        _includePictures = settings().IncludePictures;
        OfficeAvailable = officeAvailable;
        _includeOffice = officeAvailable && settings().IncludeOffice;
    }

    /// <summary>Microsoft Office (Word, Excel or PowerPoint) is on this PC; otherwise the Office tick box is off and disabled.</summary>
    public bool OfficeAvailable { get; }

    /// <summary>Shown next to the disabled Office tick box.</summary>
    public string? OfficeUnavailableText => OfficeAvailable ? null : "Needs Microsoft Office on this PC.";

    [ObservableProperty]
    private bool _includePictures;

    [ObservableProperty]
    private bool _includeOffice;

    /// <summary>Which kinds of file the scan lists (PDF always).</summary>
    public FileTypes Types => new(IncludePictures, IncludeOffice && OfficeAvailable);

    partial void OnIncludePicturesChanged(bool value)
    {
        _updateSettings(s => s with { IncludePictures = value });
        if (_currentFolder is not null)
            _ = LoadFolderAsync(_currentFolder);
    }

    partial void OnIncludeOfficeChanged(bool value)
    {
        if (value && !OfficeAvailable)
        {
            IncludeOffice = false;
            return;
        }
        _updateSettings(s => s with { IncludeOffice = value });
        if (_currentFolder is not null)
            _ = LoadFolderAsync(_currentFolder);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItems), nameof(IsEmptyState), nameof(ShowLastFolder))]
    private ObservableCollection<PrintJobItem> _items = [];

    /// <summary>Raised after the totals were counted again (ticks, pages or statuses changed).</summary>
    public event Action? TotalsChanged;

    /// <summary>While a run is active: no other folder, no tick changes, no sorting.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnlocked))]
    private bool _isLocked;

    public bool IsUnlocked => !IsLocked;

    /// <summary>"Show problems" after a run: the list shows only files that did not print.</summary>
    [ObservableProperty]
    private bool _showProblemsOnly;

    partial void OnShowProblemsOnlyChanged(bool value) => ApplyFilter();

    partial void OnItemsChanged(ObservableCollection<PrintJobItem> value) => ApplyFilter();

    private void ApplyFilter()
    {
        var view = CollectionViewSource.GetDefaultView(Items);
        if (view is null) return;
        view.Filter = ShowProblemsOnly ? o => o is PrintJobItem { IsProblem: true } : null;
    }

    [RelayCommand]
    private void ShowAllFiles() => ShowProblemsOnly = false;

    /// <summary>Files that ended Printed in earlier runs; null: no notice.</summary>
    public PrintedFilesIndex? PrintedFiles { get; set; }

    /// <summary>"120 of these files were already printed (last on 12 Nov 2026)." or null.</summary>
    [ObservableProperty]
    private string? _alreadyPrintedText;

    /// <summary>Marks the listed files that were printed before (same path, size and time). Never unticks anything.</summary>
    public void CheckPrintedBefore()
    {
        if (PrintedFiles is not { } index) return;
        var current = Items;
        var items = current.ToList();
        _ = Task.Run(() =>
        {
            index.Load();
            return items.Select(i => (Item: i, When: i.Size >= 0 && i.LastWriteTime != default
                ? index.PrintedAt(i.Path, i.Size, i.LastWriteTime.ToUniversalTime()) : null)).ToList();
        }).ContinueWith(t =>
        {
            if (t.IsFaulted) { _log.Error("Could not check the printed-files list.", t.Exception); return; }
            if (!ReferenceEquals(current, Items)) return; // another folder was chosen meanwhile
            var matches = t.Result.Where(r => r.When is not null).ToList();
            foreach (var (item, when) in t.Result)
                item.PrintedBefore = when is not null;
            AlreadyPrintedText = matches.Count == 0 ? null
                : $"{(matches.Count == 1 ? "1 of these files was" : $"{matches.Count:N0} of these files were")} already printed " +
                  $"(last on {matches.Max(m => m.When!.Value).ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"))}).";
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>"Untick them": unticks the files printed before (only when the user presses it).</summary>
    [RelayCommand]
    private void UntickPrinted()
    {
        foreach (var item in Items.Where(i => i.PrintedBefore))
            item.IsTicked = false;
    }

    public void RefreshTotals() => UpdateTotals();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmptyState), nameof(ShowLastFolder))]
    private bool _isBusy;

    [ObservableProperty]
    private string? _folderText;

    [ObservableProperty]
    private string _totalsText = "";

    [ObservableProperty]
    private string? _progressText;

    [ObservableProperty]
    private string? _noteText;

    [ObservableProperty]
    private bool _includeSubfolders;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSortByName), nameof(IsSortByDate))]
    private SortOrder _sort = SortOrder.Name;

    public bool HasItems => Items.Count > 0;
    public bool IsEmptyState => !HasItems && !IsBusy;

    public string? LastFolder => _settings().LastFolder;
    public string LastFolderText =>
        "Open last folder: " + (Path.GetFileName(LastFolder?.TrimEnd('\\')) is { Length: > 0 } name ? name : LastFolder);
    public bool ShowLastFolder => IsEmptyState && !string.IsNullOrEmpty(LastFolder) && _currentFolder is null && FolderText is null;

    public bool IsSortByName
    {
        get => Sort == SortOrder.Name;
        set { if (value) Sort = SortOrder.Name; }
    }

    public bool IsSortByDate
    {
        get => Sort == SortOrder.Date;
        set { if (value) Sort = SortOrder.Date; }
    }

    partial void OnSortChanged(SortOrder value)
    {
        if (HasItems)
            Items = new ObservableCollection<PrintJobItem>(JobList.Sort(Items, value));
    }

    partial void OnIncludeSubfoldersChanged(bool value)
    {
        _updateSettings(s => s with { IncludeSubfolders = value });
        if (_currentFolder is not null)
            _ = LoadFolderAsync(_currentFolder);
    }

    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder of " + FileKinds.Describe(Types).Replace(" or ", " and ") };
        if (_currentFolder is not null || LastFolder is not null)
            dialog.InitialDirectory = _currentFolder ?? LastFolder;
        if (dialog.ShowDialog() == true)
            await LoadFolderAsync(dialog.FolderName);
    }

    [RelayCommand]
    private async Task OpenLastFolderAsync()
    {
        if (LastFolder is not null)
            await LoadFolderAsync(LastFolder);
    }

    [RelayCommand]
    private async Task ChooseFilesAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose files to print",
            Filter = FileFilter(Types),
            Multiselect = true,
        };
        if (dialog.ShowDialog() != true)
            return;

        var ct = StartNewScan();
        _currentFolder = null;
        FolderText = dialog.FileNames.Length == 1 ? "1 file chosen" : $"{dialog.FileNames.Length:N0} files chosen";
        var types = Types;
        var files = dialog.FileNames
            .Where(f => FileKinds.Includes(types, f))
            .Select(f => new FoundFile(f, Path.GetFileName(f), SafeLastWrite(f)))
            .ToList();
        await InspectAsync(files, new ScanResult(files, 0), Stopwatch.StartNew(), 0, ct);
    }

    [RelayCommand]
    private void SelectAll()
    {
        JobList.SelectAll(Items);
    }

    [RelayCommand]
    private void SelectNone()
    {
        JobList.SelectNone(Items);
    }

    public async Task LoadFolderAsync(string folder)
    {
        var ct = StartNewScan();
        _currentFolder = folder;
        FolderText = folder;
        _updateSettings(s => s with { LastFolder = folder });
        OnPropertyChanged(nameof(LastFolder));
        OnPropertyChanged(nameof(LastFolderText));
        var types = Types;
        ProgressText = $"Looking for {FileKinds.Describe(types).Replace(" or ", " and ")}...";

        var timer = Stopwatch.StartNew();
        var include = IncludeSubfolders;
        ScanResult result;
        try
        {
            result = await Task.Run(() => FolderScanner.Find(folder, include, ct, types), ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            _log.Error("Folder scan failed.", ex);
            result = new ScanResult([], 1, RootUnreadable: true);
        }
        await InspectAsync(result.Files, result, timer, timer.ElapsedMilliseconds, ct);
    }

    private CancellationToken StartNewScan()
    {
        AlreadyPrintedText = null;
        _scan?.Cancel();
        _scan?.Dispose();
        _scan = new CancellationTokenSource();
        Items = [];
        NoteText = null;
        TotalsText = "";
        IsBusy = true;
        return _scan.Token;
    }

    /// <summary>
    /// After a crash: shows the files of the interrupted run in their run order and reads each one again (it may have
    /// changed or gone). <paramref name="afterInspect"/> then sets what the journal says (Sent, Check the printer).
    /// </summary>
    public async Task LoadRecoveredAsync(IReadOnlyList<PrintJobItem> items, Action<PrintJobItem> afterInspect)
    {
        var ct = StartNewScan();
        _currentFolder = null;
        FolderText = "Files of the run that was interrupted";
        var files = items.Select(i => new FoundFile(i.Path, i.Name, i.LastWriteTime, i.Size)).ToList();
        await InspectAsync(files, new ScanResult(files, 0), Stopwatch.StartNew(), 0, ct, keepOrder: true);
        if (ct.IsCancellationRequested) return;
        foreach (var item in Items)
            afterInspect(item);
        UpdateTotals();
    }

    private async Task InspectAsync(IReadOnlyList<FoundFile> files, ScanResult scan, Stopwatch timer, long findMs, CancellationToken ct,
        bool keepOrder = false)
    {
        var created = files.Select(f =>
        {
            var item = new PrintJobItem(f.Path, f.RelativeName, f.LastWriteTime, f.Size);
            if (f.NotOnThisPc) item.MarkNotOnThisPc(); // never read: that would download it
            return item;
        });
        var items = keepOrder ? created.ToList() : JobList.Sort(created, Sort);
        foreach (var item in items)
            item.PropertyChanged += OnItemChanged;
        Items = new ObservableCollection<PrintJobItem>(items);
        NoteText = NoteFor(scan, files.Count);
        UpdateTotals();

        if (items.Count > 0)
        {
            var done = 0;
            ProgressText = $"Reading 0 of {items.Count:N0}...";
            var toRead = items.Where(i => !i.NotOnThisPc).ToList();
            done = items.Count - toRead.Count;
            var paths = toRead.Select(i => i.Path).ToList();
            await Task.Run(() => PdfBatch.InspectAllAsync(paths, _inspector, (index, info) =>
                _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    if (ct.IsCancellationRequested)
                        return;
                    toRead[index].Apply(info);
                    done++;
                    ProgressText = $"Reading {done:N0} of {items.Count:N0}...";
                }), ct), CancellationToken.None);

            // Let the results already queued on the screen thread finish first.
            await _dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
        }

        if (ct.IsCancellationRequested)
            return;
        IsBusy = false;
        ProgressText = null;
        UpdateTotals();
        CheckPrintedBefore();
        _log.Info($"Listed {items.Count} file(s) ({items.Count(i => i.Kind == FileKind.Picture)} picture(s), " +
                  $"{items.Count(i => i.Kind == FileKind.Office)} Office file(s)) in {timer.ElapsedMilliseconds} ms " +
                  $"(finding files {findMs} ms, {scan.UnreadableFolders} folder(s) not readable).");
    }

    private string? NoteFor(ScanResult scan, int count)
    {
        if (scan.RootUnreadable)
            return "This folder could not be opened. Check that it still exists and that you may open it, then choose it again.";
        var notes = new List<string>();
        if (scan.UnreadableFolders > 0)
            notes.Add(scan.UnreadableFolders == 1
                ? "1 folder could not be read, so its files are not listed."
                : $"{scan.UnreadableFolders:N0} folders could not be read, so their files are not listed.");
        var kinds = FileKinds.Describe(Types);
        if (count == 0)
            notes.Add(_currentFolder is not null && !IncludeSubfolders
                ? $"There are no {kinds} in this folder. To look inside the folders in it, tick \"Include sub-folders\"."
                : $"There are no {kinds} here.");
        return notes.Count == 0 ? null : string.Join(" ", notes);
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PrintJobItem.IsTicked) or nameof(PrintJobItem.Pages) or nameof(PrintJobItem.Status))
            QueueTotals();
    }

    /// <summary>Many changes arrive at once while reading; recount once per batch, not once per change.</summary>
    private void QueueTotals()
    {
        if (_totalsQueued)
            return;
        _totalsQueued = true;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _totalsQueued = false;
            UpdateTotals();
        });
    }

    private void UpdateTotals()
    {
        var totals = JobList.Totals(Items);
        TotalsText = HasItems ? totals.Describe() : "";
        TotalsChanged?.Invoke();
    }

    /// <summary>The Open dialog filter for the ticked kinds, all of them first.</summary>
    public static string FileFilter(FileTypes types)
    {
        var patterns = new List<string> { "*.pdf" };
        if (types.Pictures) patterns.AddRange(FileKinds.PictureExtensions.Select(e => "*" + e));
        if (types.Office) patterns.AddRange(FileKinds.OfficeExtensions.Select(e => "*" + e));
        var all = string.Join(";", patterns);
        var filter = $"{FileKinds.Describe(types).Replace(" or ", " and ")} ({all})|{all}";
        if (types.Pictures || types.Office)
            filter += "|PDF files (*.pdf)|*.pdf";
        return filter;
    }

    private static DateTime SafeLastWrite(string path)
    {
        try { return File.GetLastWriteTime(path); }
        catch (Exception) { return DateTime.MinValue; }
    }
}
