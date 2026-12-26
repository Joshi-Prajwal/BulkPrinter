using System.Diagnostics;
using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

/// <summary>A pretend engine whose answer for each call is decided by the test.</summary>
internal sealed class ScriptEngine : IPrintEngine
{
    private readonly object _gate = new();
    private int _running;

    /// <summary>(call number from 0, request, token) => result.</summary>
    public Func<int, PrintRequest, CancellationToken, Task<PrintFileResult>> Handler { get; set; } =
        (_, r, _) => Task.FromResult(Sent(r));

    public List<PrintRequest> Calls { get; } = [];
    public int MaxConcurrent { get; private set; }
    public List<string> Names { get { lock (_gate) return Calls.Select(c => Path.GetFileName(c.FilePath)).ToList(); } }

    public async Task<PrintFileResult> PrintFileAsync(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct)
    {
        int n;
        lock (_gate)
        {
            Calls.Add(request);
            n = Calls.Count - 1;
            MaxConcurrent = Math.Max(MaxConcurrent, ++_running);
        }
        try
        {
            await Task.Yield();
            var result = await Handler(n, request, ct);
            if (result.Outcome == PrintOutcome.Sent)
                progress?.Report(new PrintProgress(result.PagesSent, result.PagesSent));
            return result;
        }
        finally
        {
            lock (_gate) _running--;
        }
    }

    public static PrintFileResult Sent(PrintRequest r) => new()
    {
        Outcome = PrintOutcome.Sent, PagesSent = 1, Jobs = 1, DocumentName = Path.GetFileName(r.FilePath), SubmittedAtUtc = DateTime.UtcNow,
    };

    public static PrintFileResult NotSent(PrintErrorCode code) => PrintFileResult.NotSent(code, "x.pdf");

    public static PrintFileResult Unknown() => new()
    {
        Outcome = PrintOutcome.Unknown, ErrorCode = PrintErrorCode.Unknown, Message = PrintMessages.CheckPrinter,
    };
}

internal static class T
{
    public static readonly RunSettings Settings = new("Test printer");

    /// <summary>Pretends every file is unchanged (size unknown), so no real files are needed.</summary>
    public static FileStamp? Unchanged(string _) => new FileStamp(-1, default);

    public static List<PrintJobItem> Items(int count, int pages = 1)
    {
        var list = new List<PrintJobItem>();
        for (var i = 1; i <= count; i++)
        {
            var item = new PrintJobItem($@"C:\test\file-{i}.pdf", $"file-{i}.pdf", new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Local), 1000 + i);
            item.Apply(new PdfInfo(pages, Enumerable.Repeat(new PageSize(210, 297), pages).ToList(), PdfProblem.None));
            list.Add(item);
        }
        return list;
    }

    public static JobRunner Runner(IPrintEngine engine, Func<JobRunnerOptions, JobRunnerOptions>? change = null)
    {
        var options = new JobRunnerOptions { Stat = Unchanged, Delay = (_, _) => Task.CompletedTask };
        return new JobRunner(engine, change?.Invoke(options) ?? options);
    }

    public static async Task Until(Func<bool> condition, string what)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(10))
                throw new TimeoutException("Timed out waiting for: " + what);
            await Task.Delay(5);
        }
    }

    public static Task<RunSummary> Within(this Task<RunSummary> run) => run.WaitAsync(TimeSpan.FromSeconds(20));

    public static JobRunnerOptions With(this JobRunnerOptions o, Action<JobRunnerOptionsBuilder> set)
    {
        var b = new JobRunnerOptionsBuilder(o);
        set(b);
        return b.Build();
    }
}

/// <summary>JobRunnerOptions is init-only; this copies it with changes for tests.</summary>
internal sealed class JobRunnerOptionsBuilder(JobRunnerOptions o)
{
    public IPrinterQueueGate Gate = o.Gate;
    public IPowerRequest? Power = o.Power;
    public IRunJournal? Journal = o.Journal;
    public IRunHistory? History = o.History;
    public Func<string, CancellationToken, Task<PdfInfo>>? Inspect = o.Inspect;
    public Func<string, FileStamp?> Stat = o.Stat;
    public Func<TimeSpan, CancellationToken, Task> Delay = o.Delay;

    public JobRunnerOptions Build() => new()
    {
        Gate = Gate, Power = Power, Journal = Journal, History = History, Inspect = Inspect, Stat = Stat, Delay = Delay,
        BusyRetries = o.BusyRetries, BusyRetryDelay = o.BusyRetryDelay,
    };
}

/// <summary>Runs alone: its memory check measures the whole test process, so other tests must not run beside it.</summary>
[CollectionDefinition("alone", DisableParallelization = true)]
public sealed class AloneCollection;

[Collection("alone")]
public class JobRunnerOrderTests
{
    [Fact]
    public async Task Files_print_strictly_in_order_and_never_two_at_once()
    {
        var engine = new ScriptEngine
        {
            Handler = async (n, r, ct) => { await Task.Delay(n % 3, ct); return ScriptEngine.Sent(r); },
        };
        var items = T.Items(40);
        var summary = await T.Runner(engine).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();

        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(items.Select(i => i.Name), engine.Names);
        Assert.Equal(1, engine.MaxConcurrent);
        Assert.All(items, i => Assert.Equal(JobStatus.Sent, i.Status));
    }

    [Fact]
    public async Task Only_ticked_files_are_in_the_run_and_sent_files_are_unticked()
    {
        var items = T.Items(6);
        items[1].IsTicked = false;
        items[4].IsTicked = false;
        var engine = new ScriptEngine();
        await T.Runner(engine).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();

        Assert.Equal(["file-1.pdf", "file-3.pdf", "file-4.pdf", "file-6.pdf"], engine.Names);
        Assert.All(items, i => Assert.False(i.IsTicked)); // sent ones were unticked; the others were never ticked
        Assert.Equal(JobStatus.Waiting, items[1].Status);

        // A second run of the same list prints nothing again.
        var again = RunPlan.FromTicked(items, T.Settings);
        Assert.Empty(again.Items);
    }

    [Fact]
    public async Task Changing_ticks_or_the_list_after_start_does_not_change_the_run()
    {
        var items = T.Items(5);
        var release = new TaskCompletionSource();
        var engine = new ScriptEngine
        {
            Handler = async (n, r, _) => { if (n == 0) await release.Task; return ScriptEngine.Sent(r); },
        };
        var plan = RunPlan.FromTicked(items, T.Settings with { Copies = 2 });
        var run = T.Runner(engine).RunAsync(plan);
        await T.Until(() => engine.Calls.Count == 1, "first file");

        items[3].IsTicked = false;               // unticked on screen during the run
        items.Add(T.Items(1)[0]);                // list changed on screen
        var changed = plan.Settings with { Copies = 9 }; // a copy; the plan keeps its own
        release.SetResult();
        await run.Within();

        Assert.Equal(5, engine.Calls.Count);
        Assert.Contains("file-4.pdf", engine.Names);
        Assert.All(engine.Calls, c => Assert.Equal(2, c.Copies));
        Assert.Equal(2, plan.Settings.Copies);
        Assert.Equal(9, changed.Copies);
    }

    [Fact]
    public async Task Every_request_uses_the_settings_snapshot()
    {
        var settings = new RunSettings("Office")
        {
            Copies = 3, Duplex = DuplexMode.LongEdge, Colour = ColourMode.BlackAndWhite, PaperMode = PaperMode.Fixed,
            FixedPaperName = "A4", Scaling = ScalingMode.ActualSize, Render = RenderMode.Bitmap300,
        };
        var engine = new ScriptEngine();
        await T.Runner(engine).RunAsync(RunPlan.FromTicked(T.Items(2), settings)).Within();
        Assert.All(engine.Calls, c =>
        {
            Assert.Equal("Office", c.PrinterName);
            Assert.Equal(3, c.Copies);
            Assert.Equal(DuplexMode.LongEdge, c.Duplex);
            Assert.Equal(ColourMode.BlackAndWhite, c.Colour);
            Assert.Equal("A4", c.FixedPaperName);
            Assert.Equal(ScalingMode.ActualSize, c.Scaling);
            Assert.Equal(RenderMode.Bitmap300, c.Render);
            Assert.Null(c.OutputFile);
        });
    }

    [Fact]
    public async Task Starting_twice_is_ignored()
    {
        var release = new TaskCompletionSource();
        var engine = new ScriptEngine { Handler = async (_, r, _) => { await release.Task; return ScriptEngine.Sent(r); } };
        var runner = T.Runner(engine);
        var plan = RunPlan.FromTicked(T.Items(3), T.Settings);
        var first = runner.RunAsync(plan);
        var second = runner.RunAsync(RunPlan.FromTicked(T.Items(3), T.Settings));
        Assert.Same(first, second);
        release.SetResult();
        await first.Within();
        Assert.Equal(3, engine.Calls.Count);
        Assert.Equal(1, engine.MaxConcurrent);
    }

    [Fact]
    public async Task Output_file_hook_gives_each_file_its_own_output()
    {
        var engine = new ScriptEngine();
        var runner = new JobRunner(engine, new JobRunnerOptions
        {
            Stat = T.Unchanged, OutputFileFor = f => $@"C:\out\{f.Index + 1:000}-{f.Name}",
        });
        await runner.RunAsync(RunPlan.FromTicked(T.Items(3), T.Settings)).Within();
        Assert.Equal([@"C:\out\001-file-1.pdf", @"C:\out\002-file-2.pdf", @"C:\out\003-file-3.pdf"], engine.Calls.Select(c => c.OutputFile));
    }

    [Fact]
    public async Task Five_hundred_files_finish_quickly_with_flat_memory()
    {
        var engine = new ScriptEngine();
        var runner = T.Runner(engine);
        await runner.RunAsync(RunPlan.FromTicked(T.Items(500), T.Settings)).Within(); // warm-up

        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var before = GC.GetTotalMemory(true);
        var timer = Stopwatch.StartNew();
        for (var round = 0; round < 3; round++)
        {
            var items = T.Items(500);
            var summary = await runner.RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();
            Assert.Equal(500, summary.Counts["Sent"]);
        }
        timer.Stop();
        engine.Calls.Clear();
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var growth = GC.GetTotalMemory(true) - before;

        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), $"1,500 fake files took {timer.ElapsedMilliseconds} ms");
        Assert.True(growth < 2 * 1024 * 1024, $"memory grew {growth / 1024} KB over 1,500 files");
    }
}

public class JobRunnerControlTests
{
    [Fact]
    public async Task Pause_finishes_the_current_file_then_waits_and_resume_continues()
    {
        var release = new TaskCompletionSource();
        var engine = new ScriptEngine
        {
            Handler = async (n, r, _) => { if (n == 1) await release.Task; return ScriptEngine.Sent(r); },
        };
        var runner = T.Runner(engine);
        var items = T.Items(4);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => engine.Calls.Count == 2, "second file printing");

        runner.Pause();
        Assert.Equal(RunState.Pausing, runner.State);
        release.SetResult();
        await T.Until(() => runner.State == RunState.Paused, "paused");
        Assert.Equal(PauseReason.User, runner.PauseReason);
        Assert.Equal(RunMessages.Paused, runner.PauseMessage);
        Assert.Equal(JobStatus.Sent, items[1].Status); // the current file was finished
        await Task.Delay(50);
        Assert.Equal(2, engine.Calls.Count);           // and nothing else started
        Assert.Equal(JobStatus.Waiting, items[2].Status);

        runner.Resume();
        var summary = await run.Within();
        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(4, engine.Calls.Count);
        Assert.Equal(RunState.Finished, runner.State);
    }

    [Fact]
    public async Task Resume_while_pausing_cancels_the_pause()
    {
        var release = new TaskCompletionSource();
        var engine = new ScriptEngine { Handler = async (n, r, _) => { if (n == 0) await release.Task; return ScriptEngine.Sent(r); } };
        var runner = T.Runner(engine);
        var run = runner.RunAsync(RunPlan.FromTicked(T.Items(3), T.Settings));
        await T.Until(() => engine.Calls.Count == 1, "first file");
        runner.Pause();
        runner.Resume();
        Assert.Equal(RunState.Running, runner.State);
        release.SetResult();
        Assert.Equal(RunEnd.Completed, (await run.Within()).End);
    }

    [Fact]
    public async Task Stop_after_this_file_finishes_it_and_leaves_the_rest_waiting()
    {
        var release = new TaskCompletionSource();
        var engine = new ScriptEngine
        {
            Handler = async (n, r, _) => { if (n == 1) await release.Task; return ScriptEngine.Sent(r); },
        };
        var runner = T.Runner(engine);
        var items = T.Items(5);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => engine.Calls.Count == 2, "second file printing");

        runner.StopAfterThisFile();
        Assert.Equal(RunState.Stopping, runner.State);
        release.SetResult();
        var summary = await run.Within();

        Assert.Equal(RunEnd.Stopped, summary.End);
        Assert.Equal(2, engine.Calls.Count);
        Assert.Equal([JobStatus.Sent, JobStatus.Sent, JobStatus.Waiting, JobStatus.Waiting, JobStatus.Waiting], items.Select(i => i.Status));
        Assert.True(items[2].IsTicked); // still ticked: the next run prints them
    }

    [Fact]
    public async Task Stop_now_mid_file_gives_check_the_printer_and_no_retry()
    {
        var engine = new ScriptEngine
        {
            // Simulates the real engine: the job had started, then the cancel came: outcome Unknown.
            Handler = async (n, r, ct) =>
            {
                if (n == 1)
                {
                    try { await Task.Delay(Timeout.Infinite, ct); }
                    catch (OperationCanceledException) { return ScriptEngine.Unknown(); }
                }
                return ScriptEngine.Sent(r);
            },
        };
        var runner = T.Runner(engine);
        var items = T.Items(4);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => engine.Calls.Count == 2, "second file printing");

        runner.StopNow();
        var summary = await run.Within();

        Assert.Equal(RunEnd.Stopped, summary.End); // no pause: the user already chose to stop
        Assert.Equal(2, engine.Calls.Count);
        Assert.Equal(JobStatus.CheckThePrinter, items[1].Status);
        Assert.Equal(PrintMessages.CheckPrinter, items[1].ErrorText);
        Assert.Equal(JobStatus.Waiting, items[2].Status);
    }

    [Fact]
    public async Task Stop_now_before_the_job_started_leaves_the_file_waiting()
    {
        var engine = new ScriptEngine
        {
            Handler = async (n, r, ct) =>
            {
                try { await Task.Delay(Timeout.Infinite, ct); }
                catch (OperationCanceledException) { return ScriptEngine.NotSent(PrintErrorCode.Cancelled); }
                return ScriptEngine.Sent(r);
            },
        };
        var runner = T.Runner(engine);
        var items = T.Items(2);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => engine.Calls.Count == 1, "first file");
        runner.StopNow();
        Assert.Equal(RunEnd.Stopped, (await run.Within()).End);
        Assert.Equal(JobStatus.Waiting, items[0].Status);
        Assert.True(items[0].IsTicked);
    }

    [Fact]
    public async Task Stop_while_paused_ends_the_run()
    {
        var release = new TaskCompletionSource();
        var engine = new ScriptEngine { Handler = async (n, r, _) => { if (n == 0) await release.Task; return ScriptEngine.Sent(r); } };
        var runner = T.Runner(engine);
        var run = runner.RunAsync(RunPlan.FromTicked(T.Items(3), T.Settings));
        await T.Until(() => engine.Calls.Count == 1, "first file");
        runner.Pause();
        release.SetResult();
        await T.Until(() => runner.State == RunState.Paused, "paused");
        runner.StopAfterThisFile();
        Assert.Equal(RunEnd.Stopped, (await run.Within()).End);
        Assert.Single(engine.Calls);
    }
}

public class JobRunnerResultTests
{
    [Fact]
    public async Task Sent_is_marked_sent_unticked_and_the_run_continues()
    {
        var items = T.Items(2);
        await T.Runner(new ScriptEngine()).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();
        Assert.All(items, i => { Assert.Equal(JobStatus.Sent, i.Status); Assert.False(i.IsTicked); Assert.Null(i.ErrorText); });
    }

    [Theory]
    [InlineData(PrintErrorCode.CannotOpenFile, JobStatus.CannotOpen)]
    [InlineData(PrintErrorCode.NeedsPassword, JobStatus.NeedsPassword)]
    [InlineData(PrintErrorCode.PaperNotAvailable, JobStatus.Failed)]
    [InlineData(PrintErrorCode.RenderFailed, JobStatus.Failed)]
    [InlineData(PrintErrorCode.InvalidOptions, JobStatus.Failed)]
    public async Task A_file_problem_marks_that_file_and_the_run_continues(PrintErrorCode code, JobStatus expected)
    {
        var engine = new ScriptEngine { Handler = (n, r, _) => Task.FromResult(n == 1 ? ScriptEngine.NotSent(code) : ScriptEngine.Sent(r)) };
        var items = T.Items(4);
        var summary = await T.Runner(engine).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();

        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(4, engine.Calls.Count); // tried once, never again
        Assert.Equal(expected, items[1].Status);
        Assert.False(string.IsNullOrWhiteSpace(items[1].ErrorText));
        Assert.Equal([JobStatus.Sent, JobStatus.Sent, JobStatus.Sent], new[] { items[0], items[2], items[3] }.Select(i => i.Status));
        Assert.Equal(["file-2.pdf"], summary.NotSent);
    }

    [Fact]
    public async Task One_bad_file_never_stops_the_other_499()
    {
        var engine = new ScriptEngine
        {
            Handler = (n, r, _) => Task.FromResult(n == 0 ? ScriptEngine.NotSent(PrintErrorCode.CannotOpenFile) : ScriptEngine.Sent(r)),
        };
        var summary = await T.Runner(engine).RunAsync(RunPlan.FromTicked(T.Items(500), T.Settings)).Within();
        Assert.Equal(499, summary.Counts["Sent"]);
        Assert.Equal(1, summary.Counts["CannotOpen"]);
    }

    [Fact]
    public async Task A_busy_file_is_tried_twice_more_three_seconds_apart_then_fails()
    {
        var delays = new List<TimeSpan>();
        var engine = new ScriptEngine
        {
            Handler = (n, r, _) => Task.FromResult(r.FilePath.EndsWith("file-1.pdf") ? ScriptEngine.NotSent(PrintErrorCode.FileBusy) : ScriptEngine.Sent(r)),
        };
        var items = T.Items(2);
        var runner = T.Runner(engine, o => o.With(b => b.Delay = (d, _) => { delays.Add(d); return Task.CompletedTask; }));
        await runner.RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();

        Assert.Equal(["file-1.pdf", "file-1.pdf", "file-1.pdf", "file-2.pdf"], engine.Names);
        Assert.Equal([TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3)], delays);
        Assert.Equal(JobStatus.Failed, items[0].Status);
        Assert.Equal(PrintMessages.For(PrintErrorCode.FileBusy), items[0].ErrorText);
        Assert.Equal(JobStatus.Sent, items[1].Status);
    }

    [Fact]
    public async Task A_busy_file_that_becomes_free_is_sent()
    {
        var engine = new ScriptEngine
        {
            Handler = (n, r, _) => Task.FromResult(n == 0 ? ScriptEngine.NotSent(PrintErrorCode.FileBusy) : ScriptEngine.Sent(r)),
        };
        var items = T.Items(1);
        await T.Runner(engine).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();
        Assert.Equal(2, engine.Calls.Count);
        Assert.Equal(JobStatus.Sent, items[0].Status);
    }

    [Fact]
    public async Task The_real_busy_delay_is_three_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), new JobRunnerOptions().BusyRetryDelay);
        Assert.Equal(2, new JobRunnerOptions().BusyRetries);
        // With the real Task.Delay: two retries take at least 6 seconds.
        var engine = new ScriptEngine { Handler = (_, _, _) => Task.FromResult(ScriptEngine.NotSent(PrintErrorCode.FileBusy)) };
        var runner = new JobRunner(engine, new JobRunnerOptions { Stat = T.Unchanged });
        var timer = Stopwatch.StartNew();
        await runner.RunAsync(RunPlan.FromTicked(T.Items(1), T.Settings)).Within();
        Assert.InRange(timer.Elapsed.TotalSeconds, 5.9, 15);
        Assert.Equal(3, engine.Calls.Count);
    }

    [Theory]
    [InlineData(PrintErrorCode.PrinterNotFound)]
    [InlineData(PrintErrorCode.PrinterUnavailable)]
    public async Task A_printer_problem_pauses_the_run_and_the_same_file_is_tried_after_resume(PrintErrorCode code)
    {
        var engine = new ScriptEngine
        {
            Handler = (n, r, _) => Task.FromResult(n == 1 ? ScriptEngine.NotSent(code) : ScriptEngine.Sent(r)),
        };
        var runner = T.Runner(engine);
        var items = T.Items(3);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => runner.State == RunState.Paused, "paused");

        Assert.Equal(PauseReason.PrinterNotAvailable, runner.PauseReason);
        Assert.Equal(RunMessages.PrinterNotAvailable(T.Settings.PrinterName), runner.PauseMessage);
        Assert.Equal(JobStatus.Waiting, items[1].Status); // not failed
        Assert.Equal(JobStatus.Waiting, items[2].Status);
        Assert.Equal(2, engine.Calls.Count);

        runner.Resume();
        var summary = await run.Within();
        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(["file-1.pdf", "file-2.pdf", "file-2.pdf", "file-3.pdf"], engine.Names);
        Assert.All(items, i => Assert.Equal(JobStatus.Sent, i.Status));
    }

    [Fact]
    public async Task A_printer_problem_then_stop_leaves_the_files_waiting()
    {
        var engine = new ScriptEngine { Handler = (_, _, _) => Task.FromResult(ScriptEngine.NotSent(PrintErrorCode.PrinterUnavailable)) };
        var runner = T.Runner(engine);
        var items = T.Items(3);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => runner.State == RunState.Paused, "paused");
        runner.Resume(ResumeDecision.Stop);
        Assert.Equal(RunEnd.Stopped, (await run.Within()).End);
        Assert.All(items, i => { Assert.Equal(JobStatus.Waiting, i.Status); Assert.True(i.IsTicked); });
    }

    [Fact]
    public async Task Unknown_pauses_and_continue_never_prints_that_file_again()
    {
        var engine = new ScriptEngine { Handler = (n, r, _) => Task.FromResult(n == 1 ? ScriptEngine.Unknown() : ScriptEngine.Sent(r)) };
        var runner = T.Runner(engine);
        var items = T.Items(3);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => runner.State == RunState.Paused, "paused");

        Assert.Equal(PauseReason.CheckThePrinter, runner.PauseReason);
        Assert.Equal(JobStatus.CheckThePrinter, items[1].Status);
        Assert.Equal("Check the printer", items[1].StatusText);
        runner.Resume(ResumeDecision.Continue);
        await run.Within();

        Assert.Equal(["file-1.pdf", "file-2.pdf", "file-3.pdf"], engine.Names);
        Assert.Equal(JobStatus.CheckThePrinter, items[1].Status);
        Assert.Equal(JobStatus.Sent, items[2].Status);
    }

    [Fact]
    public async Task Unknown_then_print_again_prints_it_once_more_because_the_user_asked()
    {
        var engine = new ScriptEngine { Handler = (n, r, _) => Task.FromResult(n == 1 ? ScriptEngine.Unknown() : ScriptEngine.Sent(r)) };
        var runner = T.Runner(engine);
        var items = T.Items(3);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => runner.State == RunState.Paused, "paused");
        runner.Resume(ResumeDecision.PrintAgain);
        await run.Within();

        Assert.Equal(["file-1.pdf", "file-2.pdf", "file-2.pdf", "file-3.pdf"], engine.Names);
        Assert.All(items, i => Assert.Equal(JobStatus.Sent, i.Status));
    }

    [Fact]
    public async Task Unknown_then_stop_ends_the_run()
    {
        var engine = new ScriptEngine { Handler = (n, r, _) => Task.FromResult(n == 0 ? ScriptEngine.Unknown() : ScriptEngine.Sent(r)) };
        var runner = T.Runner(engine);
        var items = T.Items(3);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => runner.State == RunState.Paused, "paused");
        runner.Resume(ResumeDecision.Stop);
        Assert.Equal(RunEnd.Stopped, (await run.Within()).End);
        Assert.Single(engine.Calls);
        Assert.Equal(JobStatus.Waiting, items[1].Status);
    }

    [Fact]
    public async Task An_engine_that_throws_is_treated_as_unknown_never_retried()
    {
        var engine = new ScriptEngine { Handler = (n, r, _) => n == 0 ? throw new InvalidOperationException("boom") : Task.FromResult(ScriptEngine.Sent(r)) };
        var runner = T.Runner(engine);
        var items = T.Items(2);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => runner.State == RunState.Paused, "paused");
        Assert.Equal(JobStatus.CheckThePrinter, items[0].Status);
        Assert.DoesNotContain("boom", items[0].ErrorText);
        runner.Resume();
        await run.Within();
        Assert.Equal(2, engine.Calls.Count);
    }

    [Fact]
    public async Task A_deleted_file_fails_with_plain_words_and_is_not_sent()
    {
        var items = T.Items(3);
        var engine = new ScriptEngine();
        var runner = T.Runner(engine, o => o.With(b => b.Stat = p => p.EndsWith("file-2.pdf") ? null : new FileStamp(-1, default)));
        await runner.RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();

        Assert.Equal(["file-1.pdf", "file-3.pdf"], engine.Names);
        Assert.Equal(JobStatus.Failed, items[1].Status);
        Assert.Equal("This file was moved or deleted.", items[1].ErrorText);
    }

    [Fact]
    public async Task A_changed_file_is_inspected_again_and_the_new_values_are_used()
    {
        var items = T.Items(2, pages: 5);
        var inspected = new List<string>();
        var engine = new ScriptEngine();
        var runner = T.Runner(engine, o => o.With(b =>
        {
            // file-1 is unchanged (same size and time); file-2 is now 9 pages and a different size.
            b.Stat = p => p.EndsWith("file-1.pdf")
                ? new FileStamp(1001, new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Local).ToUniversalTime())
                : new FileStamp(5000, DateTime.UtcNow);
            b.Inspect = (p, _) =>
            {
                inspected.Add(Path.GetFileName(p));
                return Task.FromResult(new PdfInfo(9, Enumerable.Repeat(new PageSize(297, 420), 9).ToList(), PdfProblem.None));
            };
        }));
        await runner.RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();

        Assert.Equal(["file-2.pdf"], inspected);
        Assert.Equal(9, items[1].Pages);
        Assert.Equal("A3", items[1].Paper);
        Assert.Equal(5000, items[1].Size);
        Assert.Equal(5, items[0].Pages);
        Assert.Equal(2, engine.Calls.Count);
        Assert.All(items, i => Assert.Equal(JobStatus.Sent, i.Status));
    }

    [Fact]
    public async Task A_file_that_changed_into_a_damaged_file_is_not_sent()
    {
        var items = T.Items(2);
        var engine = new ScriptEngine();
        var runner = T.Runner(engine, o => o.With(b =>
        {
            b.Stat = p => p.EndsWith("file-1.pdf") ? new FileStamp(1, DateTime.UtcNow) : new FileStamp(-1, default);
            b.Inspect = (_, _) => Task.FromResult(PdfInfo.Failed(PdfProblem.Damaged));
        }));
        await runner.RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();
        Assert.Equal(["file-2.pdf"], engine.Names);
        Assert.Equal(JobStatus.CannotOpen, items[0].Status);
        Assert.False(items[0].IsTicked);
    }
}

public class JobRunnerPowerAndProgressTests
{
    [Fact]
    public async Task Power_is_held_while_printing_and_released_when_finished()
    {
        var power = new FakePowerRequest();
        var heldDuringPrint = false;
        var engine = new ScriptEngine { Handler = (_, r, _) => { heldDuringPrint = power.IsHeld; return Task.FromResult(ScriptEngine.Sent(r)); } };
        await T.Runner(engine, o => o.With(b => b.Power = power)).RunAsync(RunPlan.FromTicked(T.Items(3), T.Settings)).Within();
        Assert.True(heldDuringPrint);
        Assert.False(power.IsHeld);
        Assert.Equal(power.Acquired, power.Released);
    }

    [Fact]
    public async Task Power_is_released_when_stopped_and_while_paused()
    {
        var power = new FakePowerRequest();
        var engine = new ScriptEngine { Handler = (n, r, _) => Task.FromResult(n == 0 ? ScriptEngine.Unknown() : ScriptEngine.Sent(r)) };
        var runner = T.Runner(engine, o => o.With(b => b.Power = power));
        var run = runner.RunAsync(RunPlan.FromTicked(T.Items(3), T.Settings));
        await T.Until(() => runner.State == RunState.Paused, "paused");
        Assert.False(power.IsHeld); // a paused run lets the PC sleep
        runner.StopAfterThisFile();
        await run.Within();
        Assert.False(power.IsHeld);
        Assert.Equal(power.Acquired, power.Released);
    }

    [Fact]
    public async Task Power_is_released_after_an_unexpected_error()
    {
        var power = new FakePowerRequest();
        var warnings = new List<RunWarning>();
        var runner = T.Runner(new ScriptEngine(), o => o.With(b => { b.Power = power; b.Gate = new ThrowingGate(); }));
        runner.Warning += (_, w) => warnings.Add(w);
        var summary = await runner.RunAsync(RunPlan.FromTicked(T.Items(2), T.Settings)).Within();
        Assert.Equal(RunEnd.Interrupted, summary.End);
        Assert.False(power.IsHeld);
        Assert.Equal(1, power.Released);
        Assert.Equal(RunMessages.Interrupted, Assert.Single(warnings).Message);
    }

    private sealed class ThrowingGate : IPrinterQueueGate
    {
        public Task WaitUntilReadyAsync(string printerName, CancellationToken ct) => throw new InvalidOperationException("gate broke");
        public Task<QueueWaitResult> ConfirmAsync(string printerName, PrintFileResult result, IProgress<string?>? attention, CancellationToken ct) =>
            Task.FromResult(QueueWaitResult.NotChecked);
    }

    [Fact]
    public async Task Gate_is_asked_before_each_file_and_after_each_sent_file()
    {
        var gate = new RecordingGate();
        var engine = new ScriptEngine { Handler = (n, r, _) => Task.FromResult(n == 1 ? ScriptEngine.NotSent(PrintErrorCode.CannotOpenFile) : ScriptEngine.Sent(r)) };
        await T.Runner(engine, o => o.With(b => b.Gate = gate)).RunAsync(RunPlan.FromTicked(T.Items(3), T.Settings)).Within();
        Assert.Equal(["wait", "confirm", "wait", "wait", "confirm"], gate.Calls);
    }

    private sealed class RecordingGate : IPrinterQueueGate
    {
        public List<string> Calls { get; } = [];
        public Task WaitUntilReadyAsync(string printerName, CancellationToken ct) { Calls.Add("wait"); return Task.CompletedTask; }
        public Task<QueueWaitResult> ConfirmAsync(string printerName, PrintFileResult result, IProgress<string?>? attention, CancellationToken ct)
        {
            Calls.Add("confirm");
            return Task.FromResult(QueueWaitResult.NotChecked);
        }
    }

    [Fact]
    public async Task Progress_counts_files_and_shows_time_left_only_after_five_files()
    {
        var reports = new List<RunProgress>();
        var engine = new ScriptEngine { Handler = async (_, r, ct) => { await Task.Delay(20, ct); return ScriptEngine.Sent(r); } };
        var progress = new SyncProgress(reports.Add);
        await T.Runner(engine).RunAsync(RunPlan.FromTicked(T.Items(8), T.Settings), progress).Within();

        Assert.All(reports.Where(r => r.FilesDone < 5), r => Assert.Null(r.TimeLeft));
        Assert.Contains(reports, r => r.FilesDone is >= 5 and < 8 && r.TimeLeft is not null);
        var last = reports[^1];
        Assert.Equal(8, last.FilesDone);
        Assert.Equal(8, last.FilesTotal);
        Assert.Equal(TimeSpan.Zero, last.TimeLeft);
        Assert.Contains(reports, r => r.CurrentName == "file-3.pdf");
        Assert.Contains(reports, r => r.PagesSent == 1 && r.PagesTotal == 1); // page progress from the engine
        Assert.True(last.Elapsed > TimeSpan.Zero);
    }

    private sealed class SyncProgress(Action<RunProgress> report) : IProgress<RunProgress>
    {
        private readonly object _gate = new();
        public void Report(RunProgress value) { lock (_gate) report(value); }
    }

    [Fact]
    public void Time_left_is_hidden_before_five_files_and_uses_the_last_ten()
    {
        var slow = Enumerable.Repeat(TimeSpan.FromSeconds(100), 5).ToList();
        Assert.Null(TimeLeftWords.Estimate(slow, filesDone: 4, filesLeft: 10));
        Assert.Equal(TimeSpan.FromSeconds(1000), TimeLeftWords.Estimate(slow, 5, 10));

        // 10 old slow files then 10 fast ones: only the last ten count.
        var mixed = Enumerable.Repeat(TimeSpan.FromSeconds(100), 10).Concat(Enumerable.Repeat(TimeSpan.FromSeconds(6), 10)).ToList();
        Assert.Equal(TimeSpan.FromSeconds(60), TimeLeftWords.Estimate(mixed, 20, 10));
    }

    [Theory]
    [InlineData(20, "less than a minute left")]
    [InlineData(61, "about 1 minute left")]
    [InlineData(12 * 60 + 10, "about 12 minutes left")]
    [InlineData(59 * 60 + 40, "about 1 hour left")]
    [InlineData(80 * 60 + 50, "about 1 hour 20 minutes left")]
    [InlineData(2 * 3600 + 58 * 60, "about 3 hours left")]
    public void Time_left_words_never_show_seconds(int seconds, string expected)
    {
        Assert.Equal(expected, TimeLeftWords.Describe(TimeSpan.FromSeconds(seconds)));
    }
}

public class SingleInstanceTests
{
    [Fact]
    public async Task Second_acquire_fails_and_release_allows_again()
    {
        var name = SingleInstance.NameForCurrentUser("FolderToPaper.Test." + Guid.NewGuid().ToString("N")[..8]);
        using (var first = SingleInstance.TryAcquire(name))
        {
            Assert.NotNull(first);
            Assert.Null(SingleInstance.TryAcquire(name));
            // From another thread too (the mutex is held open, not owned by a thread).
            Assert.Null(await Task.Run(() => SingleInstance.TryAcquire(name)));
        }
        using var again = SingleInstance.TryAcquire(name);
        Assert.NotNull(again);
    }

    [Fact]
    public void Name_is_per_user_and_stable()
    {
        Assert.Equal(SingleInstance.NameForCurrentUser(), SingleInstance.NameForCurrentUser());
        Assert.StartsWith(@"Global\FolderToPaper.", SingleInstance.NameForCurrentUser());
        Assert.DoesNotContain(Environment.UserName, SingleInstance.NameForCurrentUser(), StringComparison.OrdinalIgnoreCase);
    }
}
