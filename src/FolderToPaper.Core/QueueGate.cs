namespace FolderToPaper.Core;

/// <summary>Windows job status bits (JOB_STATUS_*), as the spooler reports them.</summary>
[Flags]
public enum QueueJobFlags : uint
{
    None = 0,
    Paused = 0x1,
    Error = 0x2,
    Deleting = 0x4,
    Spooling = 0x8,
    Printing = 0x10,
    Offline = 0x20,
    PaperOut = 0x40,
    Printed = 0x80,
    Deleted = 0x100,
    BlockedDevQueue = 0x200,
    UserIntervention = 0x400,
    Restart = 0x800,
    Complete = 0x1000,
    Retained = 0x2000,
}

/// <summary>One job in a printer's Windows queue (read only; FolderToPaper never changes or deletes a job).</summary>
public sealed record QueueJob(int Id, string Document, string? User, DateTime SubmittedUtc, QueueJobFlags Flags)
{
    /// <summary>As the driver reports them (information only: drivers count copies and both sides differently).</summary>
    public int PagesPrinted { get; init; }
    public int TotalPages { get; init; }
}

public interface IPrintQueueReader
{
    /// <summary>The jobs in this printer's queue now, or null if the queue could not be read. Never throws.</summary>
    IReadOnlyList<QueueJob>? ReadJobs(string printerName);
}

/// <summary>
/// After a file was Sent, waits until its job has left the printer's Windows queue, so there is never more than one
/// of our jobs in the queue. Looks only at OUR jobs: same document name, same Windows user, submitted at or after the
/// time the engine started the job. Reads the queue about every 500 ms (a timer wait, no busy loop).
/// </summary>
public sealed class QueueWatchGate : IPrinterQueueGate
{
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(30);

    /// <summary>Spooler and our clock may differ a little; a job submitted this much before our time still counts.</summary>
    public static readonly TimeSpan ClockSlack = TimeSpan.FromSeconds(5);

    /// <summary>After this many failed reads in a row the job is no longer followed (logged; the run goes on).</summary>
    public const int MaxFailedReads = 10;

    private readonly IPrintQueueReader _reader;
    private readonly FileLogger? _log;

    public QueueWatchGate(IPrintQueueReader reader, FileLogger? log = null)
    {
        _reader = reader;
        _log = log;
    }

    public TimeSpan PollInterval { get; init; } = DefaultPollInterval;
    public TimeSpan Timeout { get; init; } = DefaultTimeout;
    public string? UserName { get; init; } = Environment.UserName;
    public Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    public Task WaitUntilReadyAsync(string printerName, CancellationToken ct) => Task.CompletedTask;

    public async Task<QueueWaitResult> ConfirmAsync(string printerName, PrintFileResult result, IProgress<string?>? attention,
        CancellationToken ct)
    {
        var since = (result.SubmittedAtUtc ?? UtcNow() - result.Elapsed) - ClockSlack;
        var deadline = UtcNow() + Timeout;
        var seen = new HashSet<int>();
        var deleting = new HashSet<int>();
        var cancelled = false;
        string? shown = null;
        var failedReads = 0;
        int? pagesPrinted = null, totalPages = null;

        void Show(string? reason)
        {
            if (reason == shown) return;
            shown = reason;
            attention?.Report(reason);
        }

        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var jobs = _reader.ReadJobs(printerName);
                if (jobs is null)
                {
                    if (++failedReads >= MaxFailedReads)
                    {
                        _log?.Warn($"The print queue of '{printerName}' could not be read; the job of '{result.DocumentName}' is no longer followed.");
                        return new QueueWaitResult(QueueWaitKind.CouldNotRead) { PagesPrinted = pagesPrinted, TotalPages = totalPages };
                    }
                }
                else
                {
                    failedReads = 0;
                    var ours = jobs.Where(j => IsOurs(j, result.DocumentName, since)).ToList();
                    foreach (var job in ours)
                    {
                        seen.Add(job.Id);
                        // Kept as information only (never decides Printed or Failed).
                        if (job.PagesPrinted > 0) pagesPrinted = Math.Max(pagesPrinted ?? 0, job.PagesPrinted);
                        if (job.TotalPages > 0) totalPages = Math.Max(totalPages ?? 0, job.TotalPages);
                        if ((job.Flags & (QueueJobFlags.Deleting | QueueJobFlags.Deleted)) != 0)
                            deleting.Add(job.Id);
                    }
                    var gone = seen.Where(id => ours.All(j => j.Id != id)).ToList();
                    if (gone.Any(deleting.Contains))
                        cancelled = true;

                    // "Keep printed documents" in Windows leaves finished jobs in the queue: those count as done.
                    var waiting = ours.Where(j => (j.Flags & (QueueJobFlags.Complete | QueueJobFlags.Printed)) == 0
                                                  || (j.Flags & (QueueJobFlags.Deleting | QueueJobFlags.Deleted)) != 0).ToList();
                    if (waiting.Count == 0)
                        return new QueueWaitResult(cancelled ? QueueWaitKind.CancelledInWindows : QueueWaitKind.LeftQueueNormally)
                        {
                            PagesPrinted = pagesPrinted, TotalPages = totalPages,
                        };

                    Show(waiting.Select(j => AttentionReason(j.Flags)).FirstOrDefault(r => r is not null));
                }

                if (UtcNow() >= deadline)
                {
                    _log?.Warn($"The job of '{result.DocumentName}' was still in the queue of '{printerName}' after {Timeout.TotalMinutes:0} minutes.");
                    return new QueueWaitResult(QueueWaitKind.TimedOut, shown) { PagesPrinted = pagesPrinted, TotalPages = totalPages };
                }
                await Delay(PollInterval, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            Show(null);
        }
    }

    private bool IsOurs(QueueJob job, string documentName, DateTime since) =>
        string.Equals(job.Document, documentName, StringComparison.OrdinalIgnoreCase)
        && job.SubmittedUtc >= since
        && (UserName is null || job.User is null || string.Equals(job.User, UserName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Plain words for a job state that needs a person, or null when the job is fine.</summary>
    public static string? AttentionReason(QueueJobFlags flags)
    {
        if ((flags & (QueueJobFlags.Deleting | QueueJobFlags.Deleted)) != 0) return null;
        if ((flags & QueueJobFlags.PaperOut) != 0) return "Out of paper";
        if ((flags & QueueJobFlags.Offline) != 0) return "Offline";
        if ((flags & QueueJobFlags.UserIntervention) != 0) return "It needs someone to look at it";
        if ((flags & QueueJobFlags.Error) != 0) return "Printer error";
        if ((flags & QueueJobFlags.BlockedDevQueue) != 0) return "The print job is blocked";
        if ((flags & QueueJobFlags.Paused) != 0) return "The print job is paused in Windows";
        return null;
    }
}
