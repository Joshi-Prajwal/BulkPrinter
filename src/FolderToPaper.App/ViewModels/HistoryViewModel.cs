using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FolderToPaper.App.Services;
using FolderToPaper.Core;

namespace FolderToPaper.App.ViewModels;

/// <summary>One past run on the History page.</summary>
public sealed partial class HistoryRow
{
    private readonly IShell _shell;

    public HistoryRow(RunSummary run, IShell shell, Func<string, bool> exists)
    {
        _shell = shell;
        Run = run;
        When = run.StartedUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("en-GB"));
        CountsText = Counts(run);
        SavedSettingText = run.SavedSetting is { } s ? $"Saved settings: '{s}'" : null;
        ReportPath = run.ReportPath;
        HasReport = ReportPath is not null && exists(ReportPath);
        ReportNote = HasReport ? null : ReportPath is null ? "No report was saved for this run." : "The report file is no longer there.";
    }

    public RunSummary Run { get; }
    public string When { get; }
    public string Printer => Run.Printer;
    public string CountsText { get; }
    public string? SavedSettingText { get; }
    public string? ReportPath { get; }
    public bool HasReport { get; }
    public string? ReportNote { get; }
    public string AccessibleText => $"{When}, {Printer}, {CountsText}" + (SavedSettingText is { } s ? $", {s}" : "");

    /// <summary>"498 printed, 2 failed", "10 printed, 1 sent (not confirmed), 1 needs checking, 5 not printed".</summary>
    public static string Counts(RunSummary run)
    {
        int C(params JobStatus[] s) => s.Sum(x => run.Counts.TryGetValue(x.ToString(), out var n) ? n : 0);
        var parts = new List<string> { $"{C(JobStatus.Printed):N0} printed" };
        var sent = C(JobStatus.Sent);
        if (sent > 0) parts.Add($"{sent:N0} sent (not confirmed)");
        var failed = C(JobStatus.Failed, JobStatus.CannotOpen, JobStatus.NeedsPassword);
        if (failed > 0) parts.Add($"{failed:N0} failed");
        var check = C(JobStatus.CheckThePrinter);
        if (check > 0) parts.Add(check == 1 ? "1 needs checking" : $"{check:N0} need checking");
        var waiting = C(JobStatus.Waiting, JobStatus.Printing, JobStatus.Skipped);
        if (waiting > 0) parts.Add($"{waiting:N0} not printed");
        if (run.End == RunEnd.Stopped) parts.Add("stopped");
        return string.Join(", ", parts);
    }

    [RelayCommand]
    private void OpenReport()
    {
        if (HasReport && ReportPath is not null)
            _shell.OpenReport(ReportPath);
    }
}

/// <summary>The History page: past runs from history.jsonl, newest first, at most 500. Read in the background.</summary>
public sealed partial class HistoryViewModel : ObservableObject
{
    public const int MaxRuns = 500;
    public const string EmptyText = "Nothing printed yet.";

    private readonly Func<IReadOnlyList<RunSummary>> _read;
    private readonly IShell _shell;
    private readonly Func<string, bool> _exists;
    private readonly FileLogger _log;

    public HistoryViewModel(Func<IReadOnlyList<RunSummary>> read, IShell shell, FileLogger log, Func<string, bool>? exists = null)
    {
        _read = read;
        _shell = shell;
        _log = log;
        _exists = exists ?? File.Exists;
    }

    public ObservableCollection<HistoryRow> Runs { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _hasLoaded;

    public bool IsEmpty => HasLoaded && !IsLoading && Runs.Count == 0;

    public async Task LoadAsync()
    {
        IsLoading = true;
        List<HistoryRow> rows;
        try
        {
            rows = await Task.Run(() => _read()
                .OrderByDescending(r => r.StartedUtc)
                .Take(MaxRuns)
                .Select(r => new HistoryRow(r, _shell, _exists))
                .ToList());
        }
        catch (Exception ex)
        {
            _log.Error("Could not read the history.", ex);
            rows = [];
        }
        Runs.Clear();
        foreach (var row in rows)
            Runs.Add(row);
        HasLoaded = true;
        IsLoading = false;
        OnPropertyChanged(nameof(IsEmpty));
    }
}
