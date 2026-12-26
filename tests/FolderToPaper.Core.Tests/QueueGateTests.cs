using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

/// <summary>A pretend Windows queue. Each read returns the next scripted list (the last one repeats), or the live jobs.</summary>
internal sealed class FakeQueue : IPrintQueueReader
{
    private readonly object _gate = new();
    private readonly Queue<IReadOnlyList<QueueJob>?> _script = new();
    private IReadOnlyList<QueueJob>? _last = [];

    public int Reads { get; private set; }

    /// <summary>Live jobs (used when nothing is scripted). Each job leaves after its count of reads.</summary>
    public List<(QueueJob Job, int ReadsLeft)> Live { get; } = [];

    public FakeQueue Then(params QueueJob[] jobs) { lock (_gate) _script.Enqueue(jobs); return this; }
    public FakeQueue ThenUnreadable() { lock (_gate) _script.Enqueue(null); return this; }

    public void Add(QueueJob job, int reads) { lock (_gate) Live.Add((job, reads)); }
    public int LiveCount { get { lock (_gate) return Live.Count; } }

    public IReadOnlyList<QueueJob>? ReadJobs(string printerName)
    {
        lock (_gate)
        {
            Reads++;
            if (_script.Count > 0)
                return _last = _script.Dequeue();
            if (Live.Count == 0)
                return _last;
            var now = Live.Select(l => l.Job).ToList();
            for (var i = Live.Count - 1; i >= 0; i--)
            {
                var (job, left) = Live[i];
                if (left <= 1) Live.RemoveAt(i); else Live[i] = (job, left - 1);
            }
            return now;
        }
    }
}

internal sealed class ListProgress<T> : IProgress<T>
{
    public List<T> Values { get; } = [];
    public void Report(T value) { lock (Values) Values.Add(value); }
}

public class QueueWatchGateTests
{
    private static readonly DateTime Submitted = new(2026, 11, 12, 10, 0, 0, DateTimeKind.Utc);
    private DateTime _now = Submitted.AddSeconds(1);

    private QueueWatchGate Gate(IPrintQueueReader queue, TimeSpan? timeout = null) => new(queue)
    {
        UserName = "me",
        UtcNow = () => _now,
        Delay = (d, ct) => { ct.ThrowIfCancellationRequested(); _now += d; return Task.CompletedTask; },
        Timeout = timeout ?? QueueWatchGate.DefaultTimeout,
    };

    private static PrintFileResult Sent(string name = "a.pdf") => new()
    {
        Outcome = PrintOutcome.Sent, DocumentName = name, SubmittedAtUtc = Submitted, Jobs = 1,
    };

    private static QueueJob Job(QueueJobFlags flags = QueueJobFlags.Spooling, int id = 7, string doc = "a.pdf", string user = "me", int secondsAfter = 0) =>
        new(id, doc, user, Submitted.AddSeconds(secondsAfter), flags);

    [Fact]
    public async Task Job_already_gone_before_the_first_look_is_fine()
    {
        var queue = new FakeQueue();
        var attention = new ListProgress<string?>();
        var result = await Gate(queue).ConfirmAsync("P", Sent(), attention, default);
        Assert.Equal(QueueWaitKind.LeftQueueNormally, result.Kind);
        Assert.Equal(1, queue.Reads);
        Assert.Empty(attention.Values);
    }

    [Fact]
    public async Task Waits_while_the_job_is_spooling_and_printing_then_it_left_normally()
    {
        var queue = new FakeQueue().Then(Job(QueueJobFlags.Spooling)).Then(Job(QueueJobFlags.Printing)).Then(Job(QueueJobFlags.Printing)).Then();
        var start = _now;
        var result = await Gate(queue).ConfirmAsync("P", Sent(), null, default);
        Assert.Equal(QueueWaitKind.LeftQueueNormally, result.Kind);
        Assert.Equal(4, queue.Reads);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), _now - start); // three waits of 500 ms, no busy loop
    }

    [Theory]
    [InlineData(QueueJobFlags.Error, "Printer error")]
    [InlineData(QueueJobFlags.Offline, "Offline")]
    [InlineData(QueueJobFlags.PaperOut, "Out of paper")]
    [InlineData(QueueJobFlags.UserIntervention, "It needs someone to look at it")]
    [InlineData(QueueJobFlags.BlockedDevQueue, "The print job is blocked")]
    [InlineData(QueueJobFlags.Paused, "The print job is paused in Windows")]
    public async Task Attention_states_are_shown_and_the_wait_goes_on_until_they_clear(QueueJobFlags state, string reason)
    {
        var queue = new FakeQueue()
            .Then(Job(QueueJobFlags.Printing))
            .Then(Job(QueueJobFlags.Printing | state))
            .Then(Job(QueueJobFlags.Printing | state))
            .Then(Job(QueueJobFlags.Printing))
            .Then();
        var attention = new ListProgress<string?>();
        var result = await Gate(queue).ConfirmAsync("P", Sent(), attention, default);
        Assert.Equal(QueueWaitKind.LeftQueueNormally, result.Kind); // not Unknown: the file was sent
        Assert.Equal([reason, null], attention.Values); // shown once, cleared once
    }

    [Theory]
    [InlineData(QueueJobFlags.Deleting)]
    [InlineData(QueueJobFlags.Deleted)]
    [InlineData(QueueJobFlags.Deleting | QueueJobFlags.Printing)]
    public async Task Job_that_disappears_after_deleting_was_cancelled_in_Windows(QueueJobFlags flags)
    {
        var queue = new FakeQueue().Then(Job(QueueJobFlags.Printing)).Then(Job(flags)).Then();
        var result = await Gate(queue).ConfirmAsync("P", Sent(), null, default);
        Assert.Equal(QueueWaitKind.CancelledInWindows, result.Kind);
    }

    [Fact]
    public async Task Job_still_there_after_30_minutes_times_out()
    {
        var queue = new FakeQueue().Then(Job(QueueJobFlags.Printing));
        var start = _now;
        var result = await Gate(queue).ConfirmAsync("P", Sent(), null, default);
        Assert.Equal(QueueWaitKind.TimedOut, result.Kind);
        Assert.Equal(TimeSpan.FromMinutes(30), _now - start);
        Assert.Equal(3601, queue.Reads); // every 500 ms for 30 minutes
    }

    [Fact]
    public async Task Timeout_keeps_the_last_attention_reason()
    {
        var queue = new FakeQueue().Then(Job(QueueJobFlags.PaperOut));
        var result = await Gate(queue, TimeSpan.FromSeconds(5)).ConfirmAsync("P", Sent(), null, default);
        Assert.Equal(new QueueWaitResult(QueueWaitKind.TimedOut, "Out of paper"), result);
    }

    [Fact]
    public async Task Stop_ends_the_wait_at_once_and_clears_the_attention()
    {
        var queue = new FakeQueue().Then(Job(QueueJobFlags.PaperOut));
        using var cts = new CancellationTokenSource();
        var attention = new ListProgress<string?>();
        var gate = new QueueWatchGate(queue) { UserName = "me", UtcNow = () => _now, PollInterval = TimeSpan.FromMilliseconds(20) };
        var wait = gate.ConfirmAsync("P", Sent(), attention, cts.Token);
        await T.Until(() => attention.Values.Count == 1, "attention shown");
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(["Out of paper", null], attention.Values);
    }

    [Fact]
    public async Task Only_our_job_counts_never_other_users_other_documents_or_older_jobs()
    {
        var others = new[]
        {
            Job(id: 1, user: "someone else"),
            Job(id: 2, doc: "b.pdf"),
            Job(id: 3, secondsAfter: -60), // same name, but sent before our job started
        };
        var queue = new FakeQueue().Then([.. others, Job(id: 9)]).Then(others);
        var result = await Gate(queue).ConfirmAsync("P", Sent(), null, default);
        Assert.Equal(QueueWaitKind.LeftQueueNormally, result.Kind);
        Assert.Equal(2, queue.Reads); // did not wait for the other jobs
    }

    [Fact]
    public async Task Several_jobs_of_one_file_are_all_waited_for()
    {
        // A file with mixed paper may go out as several jobs with the same name.
        var queue = new FakeQueue().Then(Job(id: 1), Job(id: 2, secondsAfter: 3)).Then(Job(id: 2, secondsAfter: 3)).Then();
        var result = await Gate(queue).ConfirmAsync("P", Sent(), null, default);
        Assert.Equal(QueueWaitKind.LeftQueueNormally, result.Kind);
        Assert.Equal(3, queue.Reads);
    }

    [Fact]
    public async Task A_finished_job_that_Windows_keeps_in_the_queue_counts_as_left()
    {
        var queue = new FakeQueue().Then(Job(QueueJobFlags.Printing)).Then(Job(QueueJobFlags.Complete | QueueJobFlags.Retained));
        var result = await Gate(queue).ConfirmAsync("P", Sent(), null, default);
        Assert.Equal(QueueWaitKind.LeftQueueNormally, result.Kind);
    }

    [Fact]
    public async Task A_queue_that_cannot_be_read_stops_being_followed_and_a_short_failure_does_not()
    {
        var shortFailure = new FakeQueue().Then(Job()).ThenUnreadable().ThenUnreadable().Then(Job()).Then();
        Assert.Equal(QueueWaitKind.LeftQueueNormally, (await Gate(shortFailure).ConfirmAsync("P", Sent(), null, default)).Kind);

        var broken = new FakeQueue();
        for (var i = 0; i < QueueWatchGate.MaxFailedReads; i++) broken.ThenUnreadable();
        Assert.Equal(QueueWaitKind.CouldNotRead, (await Gate(broken).ConfirmAsync("P", Sent(), null, default)).Kind);
        Assert.Equal(QueueWatchGate.MaxFailedReads, broken.Reads);
    }
}

/// <summary>The queue gate inside a real JobRunner run.</summary>
public class RunnerQueueTests
{
    /// <summary>Engine that puts a job into the fake queue for each file, like the spooler does.</summary>
    private sealed class QueueEngine(FakeQueue queue, int readsInQueue) : IPrintEngine
    {
        public List<int> JobsInQueueWhenCalled { get; } = [];
        public Task<PrintFileResult> PrintFileAsync(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct)
        {
            JobsInQueueWhenCalled.Add(queue.LiveCount);
            var name = Path.GetFileName(request.FilePath);
            var submitted = DateTime.UtcNow;
            queue.Add(new QueueJob(JobsInQueueWhenCalled.Count, name, "me", submitted, QueueJobFlags.Printing), readsInQueue);
            return Task.FromResult(new PrintFileResult
            {
                Outcome = PrintOutcome.Sent, DocumentName = name, SubmittedAtUtc = submitted, PagesSent = 1, Jobs = 1,
            });
        }
    }

    private static QueueWatchGate FastGate(IPrintQueueReader queue) => new(queue)
    {
        UserName = "me", Delay = (_, ct) => Task.Delay(1, ct),
    };

    [Fact]
    public async Task A_second_file_is_never_sent_before_the_first_job_left_the_queue()
    {
        var queue = new FakeQueue();
        var engine = new QueueEngine(queue, readsInQueue: 4);
        var items = T.Items(10);
        var summary = await T.Runner(engine, o => o.With(b => b.Gate = FastGate(queue))).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();
        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(10, engine.JobsInQueueWhenCalled.Count);
        Assert.All(engine.JobsInQueueWhenCalled, n => Assert.Equal(0, n));
        Assert.All(items, i => Assert.Equal(JobStatus.Printed, i.Status)); // step 07: each job left the queue normally
    }

    [Fact]
    public async Task Printer_needs_attention_pauses_with_a_stop_only_banner_and_carries_on_by_itself()
    {
        var hold = new TaskCompletionSource();
        var gate = new ScriptGate(async (attention, ct) =>
        {
            attention?.Report("Out of paper");
            await hold.Task.WaitAsync(ct);
            attention?.Report(null);
            return QueueWaitResult.LeftNormally;
        });
        var items = T.Items(2);
        var runner = T.Runner(new ScriptEngine(), o => o.With(b => b.Gate = gate));
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => runner.PauseReason == PauseReason.PrinterNeedsAttention, "attention");
        Assert.Equal(RunState.Paused, runner.State);
        Assert.Equal("Test printer needs attention: Out of paper. Fix it and printing will carry on by itself.", runner.PauseMessage);
        Assert.Equal(JobStatus.Sent, items[0].Status); // not Unknown: it was sent
        runner.Resume(); // Continue does nothing here: the wait ends by itself
        Assert.Equal(RunState.Paused, runner.State);
        hold.SetResult();
        var summary = await run.Within();
        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(2, gate.Calls);
    }

    [Fact]
    public async Task Stop_while_the_printer_needs_attention_ends_the_wait_and_keeps_the_file_sent()
    {
        var gate = new ScriptGate(async (attention, ct) =>
        {
            attention?.Report("Offline");
            await Task.Delay(Timeout.Infinite, ct);
            return QueueWaitResult.LeftNormally;
        });
        var items = T.Items(3);
        var runner = T.Runner(new ScriptEngine(), o => o.With(b => b.Gate = gate));
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => runner.PauseReason == PauseReason.PrinterNeedsAttention, "attention");
        runner.StopAfterThisFile();
        var summary = await run.Within();
        Assert.Equal(RunEnd.Stopped, summary.End);
        Assert.Equal([JobStatus.Sent, JobStatus.Waiting, JobStatus.Waiting], items.Select(i => i.Status));
    }

    [Fact]
    public async Task Job_cancelled_in_Windows_pauses_and_Continue_goes_on_with_the_next_file()
    {
        var calls = 0;
        var gate = new ScriptGate((_, _) => Task.FromResult(++calls == 1 ? new QueueWaitResult(QueueWaitKind.CancelledInWindows) : QueueWaitResult.LeftNormally));
        var items = T.Items(3);
        var engine = new ScriptEngine();
        var runner = T.Runner(engine, o => o.With(b => b.Gate = gate));
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => runner.State == RunState.Paused, "paused");
        Assert.Equal(PauseReason.CancelledInWindows, runner.PauseReason);
        Assert.Equal("A print job was cancelled in Windows.", runner.PauseMessage);
        Assert.Equal(JobStatus.Failed, items[0].Status);
        Assert.Equal(RunMessages.CancelledInWindowsFile, items[0].ErrorText);
        runner.Resume(ResumeDecision.Continue);
        await run.Within();
        Assert.Equal(["file-1.pdf", "file-2.pdf", "file-3.pdf"], engine.Names); // the cancelled file is not sent again
    }

    [Fact]
    public async Task Queue_timeout_becomes_check_the_printer_and_is_never_retried_by_itself()
    {
        var gate = new ScriptGate((_, _) => Task.FromResult(new QueueWaitResult(QueueWaitKind.TimedOut)));
        var items = T.Items(2);
        var engine = new ScriptEngine();
        var runner = T.Runner(engine, o => o.With(b => b.Gate = gate));
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => runner.State == RunState.Paused, "paused");
        Assert.Equal(PauseReason.CheckThePrinter, runner.PauseReason);
        Assert.Equal("FolderToPaper is not sure that file-1.pdf was printed. Look at the printer.", runner.PauseMessage);
        Assert.Equal(JobStatus.CheckThePrinter, items[0].Status);
        runner.Resume(ResumeDecision.Stop);
        await run.Within();
        Assert.Single(engine.Calls);
    }

    [Fact]
    public async Task Every_queue_result_is_written_to_the_journal()
    {
        using var dir = new TempFolder();
        using var journal = new FileRunJournal(dir.File("journal.jsonl"));
        var kinds = new Queue<QueueWaitResult>([QueueWaitResult.LeftNormally, new QueueWaitResult(QueueWaitKind.CancelledInWindows)]);
        var gate = new ScriptGate((attention, _) =>
        {
            attention?.Report("Out of paper");
            attention?.Report(null);
            return Task.FromResult(kinds.Dequeue());
        });
        var runner = T.Runner(new ScriptEngine(), o => o.With(b => { b.Gate = gate; b.Journal = journal; }));
        var run = runner.RunAsync(RunPlan.FromTicked(T.Items(2), T.Settings));
        await T.Until(() => runner.PauseReason == PauseReason.CancelledInWindows, "cancelled pause");
        runner.Resume();
        await run.Within();
        var lines = FileRunJournal.Read(journal.LastPath);
        Assert.Equal([QueueWaitKind.LeftQueueNormally, QueueWaitKind.CancelledInWindows],
            lines.Where(l => l.Type == JournalTypes.QueueResult).Select(l => l.Queue!.Value));
        Assert.Contains(lines, l => l.Type == JournalTypes.QueueAttention && l.Reason == "Out of paper");
        Assert.Contains(lines, l => l.Type == JournalTypes.QueueCleared);
    }

    private sealed class ScriptGate(Func<IProgress<string?>?, CancellationToken, Task<QueueWaitResult>> confirm) : IPrinterQueueGate
    {
        public int Calls;
        public Task WaitUntilReadyAsync(string printerName, CancellationToken ct) => Task.CompletedTask;
        public Task<QueueWaitResult> ConfirmAsync(string printerName, PrintFileResult result, IProgress<string?>? attention, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return confirm(attention, ct);
        }
    }
}

public class RecoveryCarryOverTests
{
    [Fact]
    public async Task Resumed_run_carries_the_sent_and_doubtful_files_into_journal_history_and_a_second_recovery()
    {
        using var dir = new TempFolder();
        var path = dir.File("journal.jsonl");

        // Run 1: file-1 sent, file-2 starting when the app "crashes" (the journal is simply left behind).
        using (var journal = new FileRunJournal(path))
        {
            var items = T.Items(4);
            var plan = RunPlan.FromTicked(items, T.Settings);
            var engine = new ScriptEngine { Handler = (n, r, _) => n == 0 ? Task.FromResult(ScriptEngine.Sent(r)) : new TaskCompletionSource<PrintFileResult>().Task };
            var runner = T.Runner(engine, o => o.With(b => b.Journal = journal));
            _ = runner.RunAsync(plan);
            await T.Until(() => engine.Calls.Count == 2, "second file started");
            journal.Close();
        }
        var report = new RecoveryService(path).Inspect()!;
        Assert.Equal("FolderToPaper closed while printing. 1 file was printed or sent. 1 file needs checking. 2 files are waiting.", report.Message);

        // Run 2 (Continue): only the 2 waiting files; it "crashes" too, after one file.
        var historyPath = dir.File("history.jsonl");
        using (var journal = new FileRunJournal(path))
        {
            var plan = report.ResumePlan();
            Assert.Equal(["file-3.pdf", "file-4.pdf"], plan.Items.Select(i => i.Name));
            Assert.Equal(["file-1.pdf", "file-2.pdf"], plan.CarriedOver.Select(i => i.Name));
            var engine = new ScriptEngine { Handler = (n, r, _) => n == 0 ? Task.FromResult(ScriptEngine.Sent(r)) : new TaskCompletionSource<PrintFileResult>().Task };
            var runner = T.Runner(engine, o => o.With(b => b.Journal = journal));
            _ = runner.RunAsync(plan);
            await T.Until(() => engine.Calls.Count == 2, "second file started");
            journal.Close();
        }
        var second = new RecoveryService(path).Inspect()!;
        Assert.Equal(2, second.Sent);          // file-1 (carried) and file-3
        Assert.Equal(2, second.NeedsChecking); // file-2 (carried) and file-4
        Assert.Equal(0, second.Waiting);
        Assert.Equal(["file-3.pdf", "file-4.pdf", "file-1.pdf", "file-2.pdf"], second.Files.Select(f => f.File.Name));
        Assert.Equal([false, false, true, true], second.Files.Select(f => f.CarriedOver));

        // Run 3 finishes normally: the history line covers all four files.
        using (var journal = new FileRunJournal(path))
        {
            var report3 = second;
            var plan = RunPlan.FromTicked([], report3.Settings, report3.CarriedItems());
            var history = new FileRunHistory(historyPath);
            var summary = await T.Runner(new ScriptEngine(), o => o.With(b => { b.Journal = journal; b.History = history; })).RunAsync(plan).Within();
            Assert.Equal(4, summary.FilesTotal);
            Assert.Equal(2, summary.Counts["Sent"]);
            Assert.Equal(2, summary.Counts["CheckThePrinter"]);
            Assert.Equal(4, Assert.Single(history.Read()).FilesTotal);
        }
    }

    [Fact]
    public void Queue_cancelled_or_timed_out_counts_as_needs_checking_after_a_crash()
    {
        using var dir = new TempFolder();
        var path = dir.File("journal.jsonl");
        var lines = new[]
        {
            new JournalLine { Type = JournalTypes.RunStarted, RunId = "r", Settings = T.Settings, Items =
                [new JournalItem(0, "a", "a.pdf", 1, default, 1), new JournalItem(1, "b", "b.pdf", 1, default, 1), new JournalItem(2, "c", "c.pdf", 1, default, 1)] },
            new JournalLine { Type = JournalTypes.ItemResult, Index = 0, Outcome = PrintOutcome.Sent },
            new JournalLine { Type = JournalTypes.QueueResult, Index = 0, Queue = QueueWaitKind.LeftQueueNormally },
            new JournalLine { Type = JournalTypes.ItemResult, Index = 1, Outcome = PrintOutcome.Sent },
            new JournalLine { Type = JournalTypes.QueueResult, Index = 1, Queue = QueueWaitKind.CancelledInWindows },
            new JournalLine { Type = JournalTypes.ItemResult, Index = 2, Outcome = PrintOutcome.Sent },
            new JournalLine { Type = JournalTypes.QueueResult, Index = 2, Queue = QueueWaitKind.TimedOut },
        };
        using (var journal = new FileRunJournal(path))
            foreach (var line in lines) journal.Append(line);
        var report = new RecoveryService(path).Inspect()!;
        Assert.Equal([RecoveredStatus.Sent, RecoveredStatus.Unknown, RecoveredStatus.Unknown], report.Files.Select(f => f.Status));
    }
}
