using CommunityToolkit.Mvvm.Input;
using FolderToPaper.Core;

namespace FolderToPaper.App.ViewModels;

/// <summary>Shown at start, before anything else, when the last run did not finish (the app or the PC stopped).</summary>
public sealed partial class RecoveryViewModel
{
    private readonly Func<Task> _continue;
    private readonly Action _startOver;
    private readonly Action _close;

    public RecoveryViewModel(RecoveryReport report, Func<Task> onContinue, Action onStartOver, Action onClose)
    {
        Report = report;
        _continue = onContinue;
        _startOver = onStartOver;
        _close = onClose;
    }

    public RecoveryReport Report { get; }

    /// <summary>"FolderToPaper closed while printing. 37 files were sent. 1 file needs checking. 462 files are waiting."</summary>
    public string Message => Report.Message;

    public string? CheckText => Report.CheckText;

    /// <summary>"Continue with the 462 files"; when nothing is waiting, the files are still shown to look at.</summary>
    public string ContinueText => Report.ContinueText ?? "Show the files";

    public string Explanation =>
        "Continue shows the files again. Files that were sent are not printed again. A file that needs checking is not " +
        "printed again unless you tick it. Nothing prints until you press Print.";

    [RelayCommand]
    private Task Continue() => _continue();

    [RelayCommand]
    private void StartOver() => _startOver();

    [RelayCommand]
    private void Close() => _close();
}
