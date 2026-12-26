using System.Globalization;

namespace FolderToPaper.Core;

/// <summary>
/// The print settings of one run, copied when the run starts. A record: it cannot be changed afterwards,
/// so changing settings on screen never affects a run in progress.
/// </summary>
public sealed record RunSettings(string PrinterName)
{
    public int Copies { get; init; } = 1;
    public bool Collate { get; init; } = true;
    public DuplexMode Duplex { get; init; } = DuplexMode.None;
    public ColourMode Colour { get; init; } = ColourMode.Colour;
    public PaperMode PaperMode { get; init; } = PaperMode.MatchEachFile;
    public string? FixedPaperName { get; init; }
    public ScalingMode Scaling { get; init; } = ScalingMode.FitToPrintableArea;
    public MissingPaperAction WhenPaperMissing { get; init; } = MissingPaperAction.Fail;
    public RenderMode Render { get; init; } = RenderMode.DirectToPrinter;
    public CopiesMode CopiesMode { get; init; } = CopiesMode.Auto;

    public PrintRequest ToRequest(string path, string? outputFile) => new(path, PrinterName)
    {
        Copies = Copies, Collate = Collate, Duplex = Duplex, Colour = Colour, PaperMode = PaperMode,
        FixedPaperName = FixedPaperName, Scaling = Scaling, WhenPaperMissing = WhenPaperMissing,
        Render = Render, CopiesMode = CopiesMode, OutputFile = outputFile,
    };
}

/// <summary>One file of a run as it was when the run started. Size -1: not known.</summary>
public sealed record RunFile(int Index, string Path, string Name, long Size, DateTime LastWriteUtc, int Pages);

/// <summary>Size and time of a file on disk, used to notice that a file changed after it was checked.</summary>
public readonly record struct FileStamp(long Size, DateTime LastWriteUtc)
{
    /// <summary>Null when the file is gone. A file we may not read is reported as unknown (size -1), not as gone.</summary>
    public static FileStamp? Read(string path)
    {
        try
        {
            var info = new FileInfo(SafePath.ForOpen(path));
            return info.Exists ? new FileStamp(info.Length, info.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new FileStamp(-1, default);
        }
    }

    /// <summary>Changed if size or time differ (2 s tolerance for FAT and network drives). Unknown never counts as changed.</summary>
    public bool DiffersFrom(RunFile file)
    {
        if (Size < 0)
            return false;
        if (file.Size >= 0 && Size != file.Size)
            return true;
        return file.LastWriteUtc != default && (LastWriteUtc - file.LastWriteUtc).Duration() > TimeSpan.FromSeconds(2);
    }
}

/// <summary>
/// What one run prints: the TICKED files in the order shown, plus the settings snapshot.
/// Items are the same objects as on screen (so their status updates show), but which files are in the run
/// and in what order is fixed here: ticking or unticking later does not change it.
/// </summary>
public sealed class RunPlan
{
    private RunPlan(string runId, RunSettings settings, IReadOnlyList<PrintJobItem> items, IReadOnlyList<RunFile> files,
        IReadOnlyList<PrintJobItem> carriedOver)
    {
        RunId = runId;
        Settings = settings;
        Items = items;
        Files = files;
        CarriedOver = carriedOver;
    }

    public string RunId { get; }
    public RunSettings Settings { get; }
    public IReadOnlyList<PrintJobItem> Items { get; }
    public IReadOnlyList<RunFile> Files { get; }

    /// <summary>
    /// After a crash: files of the interrupted run that are NOT printed again (Sent, or "Check the printer").
    /// They are written into the new journal and history so the record of the whole job stays complete.
    /// </summary>
    public IReadOnlyList<PrintJobItem> CarriedOver { get; }

    /// <summary>The saved setting the run used ("Invoices"), with " (changed)" when options were changed after choosing it; null when none.</summary>
    public string? SavedSettingName { get; private init; }

    public static RunPlan FromTicked(IEnumerable<PrintJobItem> list, RunSettings settings, IEnumerable<PrintJobItem>? carriedOver = null,
        string? savedSettingName = null)
    {
        var items = list.Where(i => i.IsTicked).ToList();
        var files = items.Select((item, index) => new RunFile(index, item.Path, item.Name, item.Size,
            item.LastWriteTime == default ? default : item.LastWriteTime.ToUniversalTime(), item.Pages ?? 0)).ToList();
        var carried = (carriedOver ?? []).Where(c => !items.Contains(c)).ToList();
        return new RunPlan(NewRunId(), settings, items, files, carried) { SavedSettingName = savedSettingName };
    }

    private static string NewRunId() =>
        DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6];
}

public enum RunState { Idle, Running, Pausing, Paused, Stopping, Finished }

/// <summary>How a run ended. Interrupted: it did not end normally (error or app closing); the journal stays for recovery.</summary>
public enum RunEnd { None, Completed, Stopped, Interrupted }

/// <summary>
/// Why the run waits. PrinterNeedsAttention is different from the others: the file was sent and the run waits for the
/// Windows queue; it carries on by itself when the problem clears (only Stop is offered).
/// </summary>
public enum PauseReason { None, User, PrinterNotAvailable, CheckThePrinter, PrinterNeedsAttention, CancelledInWindows, OfficeOpen }

/// <summary>
/// What the user chose while the run is paused. PrintAgain only matters after "Check the printer":
/// it prints that file once more, and only because the user asked.
/// </summary>
public enum ResumeDecision { Continue, PrintAgain, Stop }

public sealed record RunProgress(
    int FilesDone, int FilesTotal, int CurrentIndex, string? CurrentName,
    int PagesSent, int PagesTotal, TimeSpan Elapsed, TimeSpan? TimeLeft)
{
    /// <summary>"about 12 minutes left", or null until 5 files are done.</summary>
    public string? TimeLeftText => TimeLeft is { } t ? TimeLeftWords.Describe(t) : null;
}

/// <summary>Something the user should be told once, without stopping the run.</summary>
public sealed record RunWarning(string Message);

public static class RunMessages
{
    public const string Paused = "Printing is paused. Press Continue to print the next file.";

    public static string PrinterNotAvailable(string printer) =>
        $"FolderToPaper cannot reach {printer}. Check that it is on and connected, then press Continue.";

    public static string CheckThePrinterPaused(string fileName) =>
        $"FolderToPaper is not sure that {fileName} was printed. Look at the printer.";

    public static string NeedsAttention(string printer, string reason) =>
        $"{printer} needs attention: {reason}. Fix it and printing will carry on by itself.";

    public const string CancelledInWindows = "A print job was cancelled in Windows.";

    /// <summary>The run waits: the user opened Word (Excel, PowerPoint) during the run. FolderToPaper never uses it.</summary>
    public static string OfficeOpen(OfficeApp app) => $"{FileKinds.Name(app)} is open. Close {FileKinds.Name(app)}, then press Continue.";

    /// <summary>On the confirmation dialog: the run does not start while an Office program it needs is open.</summary>
    public static string OfficeOpenBeforePrint(IReadOnlyList<OfficeApp> apps) => apps.Distinct().Count() == 1
        ? $"{FileKinds.Name(apps[0])} is open. Close {FileKinds.Name(apps[0])}, then press Print."
        : $"{FileKinds.Names(apps)} are open. Close them, then press Print.";

    /// <summary>The second line under "Printing" while Office turns the file into a PDF.</summary>
    public const string Preparing = "Preparing...";

    /// <summary>Shown in the list for the file whose job was cancelled in the Windows queue.</summary>
    public const string CancelledInWindowsFile = "The print job was cancelled in Windows.";

    /// <summary>Told once per run when the queue could not be read, so files cannot become Printed.</summary>
    public const string NotConfirmed = "FolderToPaper could not confirm the printing. Files show Sent.";

    public const string ReportFailed =
        "FolderToPaper could not save the report of this run. The printing itself was not affected.";
    public const string JournalFailed =
        "FolderToPaper could not save its record of this run. Printing goes on, but if the PC turns off, FolderToPaper cannot tell which files were already printed.";
    public const string HistoryFailed = "FolderToPaper could not save this run in its history. The printing itself was not affected.";
    public const string Interrupted = "Printing stopped because of an unexpected problem. Check the printer, then start FolderToPaper again.";
}

/// <summary>Estimated time left: shown only after 5 files, from the average of the last 10 files, never to the second.</summary>
public static class TimeLeftWords
{
    public const int MinFilesDone = 5;
    public const int Window = 10;

    public static TimeSpan? Estimate(IReadOnlyCollection<TimeSpan> lastDurations, int filesDone, int filesLeft)
    {
        if (filesDone < MinFilesDone || lastDurations.Count == 0)
            return null;
        var average = lastDurations.TakeLast(Window).Average(d => d.TotalSeconds);
        return TimeSpan.FromSeconds(average * filesLeft);
    }

    public static string Describe(TimeSpan left)
    {
        if (left < TimeSpan.FromMinutes(1))
            return "less than a minute left";
        if (left < TimeSpan.FromMinutes(59.5))
        {
            var minutes = (int)Math.Round(left.TotalMinutes, MidpointRounding.AwayFromZero);
            return minutes == 1 ? "about 1 minute left" : $"about {minutes} minutes left";
        }
        var hours = (int)left.TotalHours;
        var rest = (int)(Math.Round((left.TotalMinutes - hours * 60) / 5, MidpointRounding.AwayFromZero) * 5);
        if (rest == 60) { hours++; rest = 0; }
        var h = hours == 1 ? "1 hour" : $"{hours} hours";
        return rest == 0 ? $"about {h} left" : $"about {h} {rest} minutes left";
    }
}

/// <summary>
/// Asked before each file and after each Sent file. The app uses <see cref="QueueWatchGate"/> (waits until our job
/// has left the Windows queue); <see cref="OpenQueueGate"/> lets everything through at once (tests).
/// </summary>
public interface IPrinterQueueGate
{
    Task WaitUntilReadyAsync(string printerName, CancellationToken ct);

    /// <summary>
    /// Called after a file was Sent. Returns when its job has left the queue (or could not be followed).
    /// <paramref name="attention"/> gets a plain reason while the printer needs attention, and null when it clears.
    /// Cancelling ends the wait at once (the file stays Sent).
    /// </summary>
    Task<QueueWaitResult> ConfirmAsync(string printerName, PrintFileResult result, IProgress<string?>? attention, CancellationToken ct);
}

/// <summary>How the wait for one Sent file ended. Step 07 upgrades Sent to Printed from this.</summary>
public enum QueueWaitKind
{
    /// <summary>The gate does not look at the queue (tests and tools without a queue check).</summary>
    NotChecked,
    /// <summary>The queue could not be read: the file stays Sent and the user is told once.</summary>
    CouldNotRead,
    LeftQueueNormally,
    CancelledInWindows,
    /// <summary>The wait was stopped while the printer still needed attention.</summary>
    NeedsAttention,
    TimedOut,
}

public sealed record QueueWaitResult(QueueWaitKind Kind, string? Reason = null)
{
    /// <summary>The highest page counts the queue showed for the job, when it showed any (information only).</summary>
    public int? PagesPrinted { get; init; }
    public int? TotalPages { get; init; }

    public static readonly QueueWaitResult NotChecked = new(QueueWaitKind.NotChecked);
    public static readonly QueueWaitResult LeftNormally = new(QueueWaitKind.LeftQueueNormally);
}

public sealed class OpenQueueGate : IPrinterQueueGate
{
    public static readonly OpenQueueGate Instance = new();
    public Task WaitUntilReadyAsync(string printerName, CancellationToken ct) => Task.CompletedTask;
    public Task<QueueWaitResult> ConfirmAsync(string printerName, PrintFileResult result, IProgress<string?>? attention, CancellationToken ct) =>
        Task.FromResult(QueueWaitResult.NotChecked);
}

/// <summary>Keeps the PC from going to sleep while a run is active (never keeps the screen on).</summary>
public interface IPowerRequest
{
    void Acquire();
    void Release();
}

/// <summary>Records calls, for tests.</summary>
public sealed class FakePowerRequest : IPowerRequest
{
    private int _held;
    public int Acquired { get; private set; }
    public int Released { get; private set; }
    public bool IsHeld => Volatile.Read(ref _held) > 0;

    public void Acquire() { Acquired++; Interlocked.Increment(ref _held); }
    public void Release() { Released++; Interlocked.Decrement(ref _held); }
}
