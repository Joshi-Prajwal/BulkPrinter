using System.Text;
using System.Text.Json;
using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

public sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FolderToPaper.Tests", "journal-" + Guid.NewGuid().ToString("N")[..8]);
    public TempFolder() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public class JournalTests : IDisposable
{
    private readonly TempFolder _dir = new();
    public void Dispose() => _dir.Dispose();

    private string JournalPath => _dir.File("journal.jsonl");

    private static string ReadShared(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    [Fact]
    public async Task ItemStarting_and_ItemPrinting_are_on_disk_before_the_engine_is_called()
    {
        using var journal = new FileRunJournal(JournalPath);
        var seen = new List<(int Call, bool StartingOnDisk, int SentResultsOnDisk)>();
        var engine = new ScriptEngine
        {
            Handler = (n, r, _) =>
            {
                // Read the file as another program would, while the runner still has it open.
                var lines = ReadShared(JournalPath).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => JsonSerializer.Deserialize<JournalLine>(l, JournalJson.Options)!).ToList();
                // Step 08: ItemPrinting is the line just before the engine call; for a PDF ItemStarting comes right before it.
                var last = lines[^1];
                var before = lines[^2];
                seen.Add((n, last.Type == JournalTypes.ItemPrinting && last.Index == n && before.Type == JournalTypes.ItemStarting && before.Index == n,
                    lines.Count(l => l.Type == JournalTypes.ItemResult && l.Outcome == PrintOutcome.Sent)));
                return Task.FromResult(ScriptEngine.Sent(r));
            },
        };
        await T.Runner(engine, o => o.With(b => b.Journal = journal)).RunAsync(RunPlan.FromTicked(T.Items(4), T.Settings)).Within();

        Assert.Equal(4, seen.Count);
        Assert.All(seen, s => Assert.True(s.StartingOnDisk, $"ItemStarting and ItemPrinting for call {s.Call} were not on disk"));
        Assert.Equal([0, 1, 2, 3], seen.Select(s => s.SentResultsOnDisk));
    }

    [Fact]
    public async Task A_full_run_writes_every_event_and_is_archived()
    {
        using var journal = new FileRunJournal(JournalPath);
        var engine = new ScriptEngine { Handler = (n, r, _) => Task.FromResult(n == 1 ? ScriptEngine.Unknown() : ScriptEngine.Sent(r)) };
        var runner = T.Runner(engine, o => o.With(b => b.Journal = journal));
        var run = runner.RunAsync(RunPlan.FromTicked(T.Items(3), T.Settings with { Copies = 2 }));
        await T.Until(() => runner.State == RunState.Paused, "paused");
        runner.Resume();
        await run.Within();

        Assert.False(File.Exists(JournalPath));
        var lines = FileRunJournal.Read(journal.LastPath);
        Assert.Equal(
            ["RunStarted", "ItemStarting", "ItemPrinting", "ItemResult", "QueueResult", "ItemStarting", "ItemPrinting", "ItemResult",
             "RunPaused", "RunResumed", "ItemStarting", "ItemPrinting", "ItemResult", "QueueResult", "RunFinished"],
            lines.Select(l => l.Type));
        Assert.Equal(QueueWaitKind.NotChecked, lines[4].Queue); // the gate result is written for every Sent file
        var start = lines[0];
        Assert.Equal("Test printer", start.Printer);
        Assert.Equal(2, start.Settings!.Copies);
        Assert.Equal(3, start.Items!.Count);
        Assert.Equal(@"C:\test\file-2.pdf", start.Items[1].Path);
        Assert.Equal(1002, start.Items[1].Size);
        Assert.Equal(1, start.Items[1].Pages);
        Assert.Equal(PrintOutcome.Unknown, lines[7].Outcome);
        Assert.Equal("CheckThePrinter", lines[8].Reason);
        Assert.Equal(2, start.Format); // step 08 journals: ItemStarting alone means nothing was sent
        Assert.Equal(RunEnd.Completed, lines[^1].State);
        Assert.All(lines, l => Assert.NotEqual(default, l.Time));
    }

    [Fact]
    public void A_truncated_last_line_is_ignored_and_earlier_lines_count()
    {
        using (var journal = new FileRunJournal(JournalPath))
        {
            journal.Append(Started(3));
            journal.Append(new JournalLine { Type = JournalTypes.ItemStarting, Index = 0 });
            journal.Append(new JournalLine { Type = JournalTypes.ItemResult, Index = 0, Outcome = PrintOutcome.Sent });
        }
        // Power cut in the middle of writing the next line.
        File.AppendAllText(JournalPath, "{\"type\":\"ItemStarting\",\"index\":1,\"pa");

        var report = new RecoveryService(JournalPath).Inspect()!;
        Assert.Equal([RecoveredStatus.Sent, RecoveredStatus.Waiting, RecoveredStatus.Waiting], report.Files.Select(f => f.Status));
    }

    [Fact]
    public void A_garbage_journal_never_throws()
    {
        File.WriteAllBytes(JournalPath, [0xFF, 0xFE, 0x00, 0x13, 0x37, (byte)'\n', (byte)'{', (byte)'}', (byte)'\n']);
        Assert.Null(new RecoveryService(JournalPath).Inspect());
        File.WriteAllText(JournalPath, "not json at all\n[1,2,3]\n{\"type\":5}\n\"text\"\n");
        Assert.Null(new RecoveryService(JournalPath).Inspect());
        Assert.Null(new RecoveryService(_dir.File("missing.jsonl")).Inspect());
    }

    [Fact]
    public void Garbage_between_good_lines_is_skipped()
    {
        using (var journal = new FileRunJournal(JournalPath))
            journal.Append(Started(2));
        File.AppendAllText(JournalPath, "@@@@ garbage @@@@\n");
        using (var journal = new FileRunJournal(JournalPath))
            journal.Append(new JournalLine { Type = JournalTypes.ItemResult, Index = 1, Outcome = PrintOutcome.Sent });
        var report = new RecoveryService(JournalPath).Inspect()!;
        Assert.Equal([RecoveredStatus.Waiting, RecoveredStatus.Sent], report.Files.Select(f => f.Status));
    }

    public static IEnumerable<object[]> CrashPoints() =>
    [
        // lines written before the crash, expected status of files 0, 1, 2 (null = nothing to recover)
        [new[] { "start" }, "Waiting,Waiting,Waiting"],
        [new[] { "start", "starting 0" }, "Unknown,Waiting,Waiting"],
        [new[] { "start", "starting 0", "sent 0" }, "Sent,Waiting,Waiting"],
        [new[] { "start", "starting 0", "sent 0", "starting 1" }, "Sent,Unknown,Waiting"],
        [new[] { "start", "starting 0", "notsent 0", "starting 1", "sent 1" }, "Waiting,Sent,Waiting"],
        [new[] { "start", "starting 0", "unknown 0", "paused" }, "Unknown,Waiting,Waiting"],
        [new[] { "start", "starting 0", "unknown 0", "paused", "resumed", "starting 0", "sent 0" }, "Sent,Waiting,Waiting"],
        [new[] { "start", "starting 0", "sent 0", "starting 1", "sent 1", "starting 2", "sent 2", "finished" }, null!],
    ];

    [Theory]
    [MemberData(nameof(CrashPoints))]
    public void Recovery_classifies_a_crash_at_each_point(string[] events, string? expected)
    {
        using (var journal = new FileRunJournal(JournalPath))
        {
            foreach (var e in events)
            {
                var parts = e.Split(' ');
                int? index = parts.Length > 1 ? int.Parse(parts[1]) : null;
                journal.Append(parts[0] switch
                {
                    "start" => Started(3),
                    "starting" => new JournalLine { Type = JournalTypes.ItemStarting, Index = index },
                    "sent" => new JournalLine { Type = JournalTypes.ItemResult, Index = index, Outcome = PrintOutcome.Sent },
                    "notsent" => new JournalLine { Type = JournalTypes.ItemResult, Index = index, Outcome = PrintOutcome.NotSent, ErrorCode = PrintErrorCode.CannotOpenFile },
                    "unknown" => new JournalLine { Type = JournalTypes.ItemResult, Index = index, Outcome = PrintOutcome.Unknown },
                    "paused" => new JournalLine { Type = JournalTypes.RunPaused, Reason = "CheckThePrinter" },
                    "resumed" => new JournalLine { Type = JournalTypes.RunResumed },
                    _ => new JournalLine { Type = JournalTypes.RunFinished, State = RunEnd.Completed },
                });
            }
        }
        var report = new RecoveryService(JournalPath).Inspect();
        if (expected is null)
        {
            Assert.Null(report);
            return;
        }
        Assert.NotNull(report);
        Assert.Equal(expected, string.Join(",", report.Files.Select(f => f.Status)));
    }

    [Fact]
    public async Task Recovery_from_a_crash_inside_a_real_run()
    {
        // At the moment the engine is called for file 4 (index 3), copy the journal as it is on disk: that is what a
        // crash at this exact point would leave behind.
        using var journal = new FileRunJournal(JournalPath);
        var crashCopy = _dir.File("crash.jsonl");
        var engine = new ScriptEngine
        {
            Handler = (n, r, _) =>
            {
                if (n == 3) File.WriteAllText(crashCopy, ReadShared(JournalPath));
                return Task.FromResult(n == 1 ? ScriptEngine.NotSent(PrintErrorCode.CannotOpenFile) : ScriptEngine.Sent(r));
            },
        };
        await T.Runner(engine, o => o.With(b => b.Journal = journal)).RunAsync(RunPlan.FromTicked(T.Items(6), T.Settings)).Within();

        var report = new RecoveryService(crashCopy).Inspect()!;
        Assert.Equal("Sent,Waiting,Sent,Unknown,Waiting,Waiting", string.Join(",", report.Files.Select(f => f.Status)));
        Assert.Equal("FolderToPaper closed while printing. 2 files were printed or sent. 1 file needs checking. 3 files are waiting.", report.Message);
        Assert.Equal("Continue with the 3 files", report.ContinueText);
        Assert.Contains("file-4.pdf", report.CheckText);

        // Resume: only the Waiting files, in order, with the same settings; then nothing is printed twice.
        var resume = report.ResumePlan();
        Assert.Equal(["file-2.pdf", "file-5.pdf", "file-6.pdf"], resume.Items.Select(i => i.Name));
        Assert.Equal(T.Settings, resume.Settings);
        Assert.NotEqual(report.RunId, resume.RunId);
    }

    [Fact]
    public void Recovery_message_matches_the_example()
    {
        var files = Enumerable.Range(0, 500).Select(i => new RecoveredFile(
            new JournalItem(i, $@"C:\f\{i}.pdf", $"{i}.pdf", 1, default, 1),
            i < 37 ? RecoveredStatus.Sent : i == 37 ? RecoveredStatus.Unknown : RecoveredStatus.Waiting)).ToList();
        var report = new RecoveryReport("r", default, T.Settings, files);
        Assert.Equal("FolderToPaper closed while printing. 37 files were printed or sent. 1 file needs checking. 462 files are waiting.", report.Message);
        Assert.Equal("Continue with the 462 files", report.ContinueText);
        Assert.Equal("Start over", RecoveryReport.StartOverText);
        Assert.Equal("Close", RecoveryReport.CloseText);
        Assert.Equal(462, report.ResumePlan().Items.Count);
    }

    [Fact]
    public void Nothing_waiting_offers_no_continue()
    {
        var files = new[] { new RecoveredFile(new JournalItem(0, @"C:\a.pdf", "a.pdf", 1, default, 1), RecoveredStatus.Sent) };
        var report = new RecoveryReport("r", default, T.Settings, files);
        Assert.Equal("FolderToPaper closed while printing. 1 file was printed or sent. No files are waiting.", report.Message);
        Assert.Null(report.ContinueText);
        Assert.Null(report.CheckText);
    }

    [Fact]
    public async Task An_interrupted_run_leaves_the_journal_for_recovery_and_discard_puts_it_aside()
    {
        using var journal = new FileRunJournal(JournalPath);
        using var cts = new CancellationTokenSource();
        var engine = new ScriptEngine
        {
            Handler = async (n, r, ct) =>
            {
                if (n == 1)
                {
                    cts.Cancel(); // the app is closing
                    try { await Task.Delay(Timeout.Infinite, ct); } catch (OperationCanceledException) { return ScriptEngine.Unknown(); }
                }
                return ScriptEngine.Sent(r);
            },
        };
        var summary = await T.Runner(engine, o => o.With(b => b.Journal = journal))
            .RunAsync(RunPlan.FromTicked(T.Items(3), T.Settings), null, cts.Token).Within();
        Assert.Equal(RunEnd.Interrupted, summary.End);

        var service = new RecoveryService(JournalPath);
        Assert.Equal("Sent,Unknown,Waiting", string.Join(",", service.Inspect()!.Files.Select(f => f.Status)));
        service.Discard();
        Assert.Null(service.Inspect());
        Assert.True(File.Exists(journal.LastPath));
    }

    [Fact]
    public void A_new_run_moves_an_old_journal_aside()
    {
        File.WriteAllText(JournalPath, "old\n");
        using var journal = new FileRunJournal(JournalPath);
        Assert.True(journal.Append(Started(1)));
        Assert.Equal("old\n", File.ReadAllText(journal.LastPath));
        Assert.Single(FileRunJournal.Read(JournalPath));
    }

    [Fact]
    public async Task A_folder_we_cannot_write_to_never_stops_printing_and_warns_once()
    {
        // A file where the folder should be: every write to journal and history fails.
        var blocker = _dir.File("blocked");
        File.WriteAllText(blocker, "x");
        using var journal = new FileRunJournal(Path.Combine(blocker, "journal.jsonl"));
        var history = new FileRunHistory(Path.Combine(blocker, "history.jsonl"));
        var warnings = new List<RunWarning>();
        var engine = new ScriptEngine();
        var runner = T.Runner(engine, o => o.With(b => { b.Journal = journal; b.History = history; }));
        runner.Warning += (_, w) => warnings.Add(w);

        var summary = await runner.RunAsync(RunPlan.FromTicked(T.Items(5), T.Settings)).Within();

        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(5, engine.Calls.Count);
        Assert.Equal(RunMessages.JournalFailed, Assert.Single(warnings).Message);
        Assert.DoesNotContain(":\\", warnings[0].Message);
    }

    [Fact]
    public void A_read_only_journal_file_does_not_throw()
    {
        var path = _dir.File("ro.jsonl");
        using (var j = new FileRunJournal(path)) j.Append(Started(1));
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            using var journal = new FileRunJournal(path);
            Assert.False(journal.Append(new JournalLine { Type = JournalTypes.ItemStarting, Index = 0 }));
            Assert.NotNull(new RecoveryService(path).Inspect()); // still readable
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    internal static JournalLine Started(int count) => new()
    {
        Type = JournalTypes.RunStarted, RunId = "run-1", Printer = T.Settings.PrinterName, Settings = T.Settings,
        Items = Enumerable.Range(0, count).Select(i => new JournalItem(i, $@"C:\test\file-{i + 1}.pdf", $"file-{i + 1}.pdf", 1000 + i, new DateTime(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc), 1)).ToList(),
    };
}

public class HistoryTests : IDisposable
{
    private readonly TempFolder _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task A_finished_run_adds_one_summary_line()
    {
        var history = new FileRunHistory(_dir.File("history.jsonl"));
        var engine = new ScriptEngine
        {
            Handler = (n, r, _) => Task.FromResult(n switch
            {
                1 => ScriptEngine.NotSent(PrintErrorCode.CannotOpenFile),
                2 => ScriptEngine.NotSent(PrintErrorCode.PaperNotAvailable),
                _ => ScriptEngine.Sent(r),
            }),
        };
        var plan = RunPlan.FromTicked(T.Items(5), T.Settings);
        await T.Runner(engine, o => o.With(b => b.History = history)).RunAsync(plan).Within();

        var line = Assert.Single(File.ReadAllLines(_dir.File("history.jsonl")));
        Assert.Contains("\"runId\"", line);
        var s = Assert.Single(history.Read());
        Assert.Equal(plan.RunId, s.RunId);
        Assert.Equal("Test printer", s.Printer);
        Assert.Equal(RunEnd.Completed, s.End);
        Assert.Equal(5, s.FilesTotal);
        Assert.Equal(3, s.Counts["Sent"]);
        Assert.Equal(1, s.Counts["CannotOpen"]);
        Assert.Equal(1, s.Counts["Failed"]);
        Assert.Equal(["file-2.pdf", "file-3.pdf"], s.NotSent);
        Assert.True(s.EndedUtc >= s.StartedUtc);
        Assert.DoesNotContain(@"C:\test", line); // names only, no paths
    }

    [Fact]
    public void At_most_fifty_names_are_listed()
    {
        var items = T.Items(120);
        var plan = RunPlan.FromTicked(items, T.Settings);
        var s = RunSummary.From(plan, DateTime.UtcNow, DateTime.UtcNow, RunEnd.Stopped);
        Assert.Equal(50, s.NotSent.Count);
        Assert.Equal(120, s.NotSentTotal);
    }

    [Fact]
    public void History_rotates_past_the_limit_and_keeps_one_old_file()
    {
        var path = _dir.File("history.jsonl");
        var history = new FileRunHistory(path, maxBytes: 2000);
        var summary = RunSummary.From(RunPlan.FromTicked(T.Items(3), T.Settings), DateTime.UtcNow, DateTime.UtcNow, RunEnd.Completed);
        for (var i = 0; i < 40; i++)
            Assert.True(history.Append(summary));

        Assert.True(new FileInfo(path).Length < 2000 + 1000);
        Assert.True(File.Exists(history.OldPath));
        Assert.Equal(2, Directory.GetFiles(_dir.Path, "history*").Length);
        Assert.Equal(5 * 1024 * 1024, FileRunHistory.DefaultMaxBytes);
    }

    [Fact]
    public void A_history_we_cannot_write_returns_false_and_does_not_throw()
    {
        var blocker = _dir.File("blocked");
        File.WriteAllText(blocker, "x");
        var history = new FileRunHistory(Path.Combine(blocker, "history.jsonl"));
        var summary = RunSummary.From(RunPlan.FromTicked(T.Items(1), T.Settings), DateTime.UtcNow, DateTime.UtcNow, RunEnd.Completed);
        Assert.False(history.Append(summary));
        Assert.Empty(history.Read());
    }

    [Fact]
    public async Task A_stopped_run_is_in_history_too_but_an_interrupted_one_is_not()
    {
        var history = new FileRunHistory(_dir.File("h.jsonl"));
        var release = new TaskCompletionSource();
        var engine = new ScriptEngine { Handler = async (n, r, _) => { if (n == 0) await release.Task; return ScriptEngine.Sent(r); } };
        var runner = T.Runner(engine, o => o.With(b => b.History = history));
        var run = runner.RunAsync(RunPlan.FromTicked(T.Items(3), T.Settings));
        await T.Until(() => engine.Calls.Count == 1, "first");
        runner.StopAfterThisFile();
        release.SetResult();
        await run.Within();
        Assert.Equal(RunEnd.Stopped, Assert.Single(history.Read()).End);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await T.Runner(new ScriptEngine(), o => o.With(b => b.History = history)).RunAsync(RunPlan.FromTicked(T.Items(1), T.Settings), null, cts.Token).Within();
        Assert.Single(history.Read());
    }
}
