using System.Diagnostics;
using FolderToPaper.Core;

namespace FolderToPaper.Tools;

/// <summary>
/// Step 10, scale: the real job runner, journal, history and printed-files index with N pretend files (a pretend engine
/// and queue: nothing is printed). Run 1 is "crashed" just before its last file; recovery is timed. Run 2 completes.
/// </summary>
public static class RunnerSoak
{
    private sealed class Engine(Action<int> onCall) : IPrintEngine
    {
        private int _n;
        public Task<PrintFileResult> PrintFileAsync(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct)
        {
            onCall(Interlocked.Increment(ref _n));
            return Task.FromResult(new PrintFileResult
            {
                Outcome = PrintOutcome.Sent, PagesSent = 3, Jobs = 1, DocumentName = Path.GetFileName(request.FilePath), SubmittedAtUtc = DateTime.UtcNow,
            });
        }
    }

    private sealed class Gate : IPrinterQueueGate
    {
        public Task WaitUntilReadyAsync(string printerName, CancellationToken ct) => Task.CompletedTask;
        public Task<QueueWaitResult> ConfirmAsync(string printerName, PrintFileResult result, IProgress<string?>? attention, CancellationToken ct) =>
            Task.FromResult(QueueWaitResult.LeftNormally);
    }

    public static async Task<int> Run(int n, string folder)
    {
        Directory.CreateDirectory(folder);
        using var self = Process.GetCurrentProcess();
        List<PrintJobItem> Items() => Enumerable.Range(1, n).Select(i =>
        {
            var item = new PrintJobItem($@"C:\soak\folder {i / 1000}\file-{i:00000}.pdf", $"file-{i:00000}.pdf", new DateTime(2026, 1, 1).AddMinutes(i), 10_000 + i);
            item.Apply(new PdfInfo(3, Enumerable.Repeat(new PageSize(210, 297), 3).ToList(), PdfProblem.None));
            return item;
        }).ToList();
        double Mb() { self.Refresh(); return self.PrivateMemorySize64 / 1048576.0; }

        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var startManaged = GC.GetTotalMemory(true) / 1048576.0;
        var startPrivate = Mb();

        // Run 1: crashed just before the last file (the runner is cancelled from inside the engine call n - 1).
        var journalPath = Path.Combine(folder, "journal.jsonl");
        var history = new FileRunHistory(Path.Combine(folder, "history.jsonl"));
        var printed = new PrintedFilesIndex(Path.Combine(folder, "printed-files.jsonl"));
        using var cts = new CancellationTokenSource();
        var timer = Stopwatch.StartNew();
        using (var journal = new FileRunJournal(journalPath))
        {
            var runner = new JobRunner(new Engine(c => { if (c == n - 1) cts.Cancel(); }), new JobRunnerOptions
            {
                Journal = journal, History = history, PrintedFiles = printed, Gate = new Gate(), Stat = _ => new FileStamp(-1, default),
            });
            var summary = await runner.RunAsync(RunPlan.FromTicked(Items(), new RunSettings("Soak printer")), null, cts.Token);
            Console.WriteLine($"run 1 (crash at the end): {summary.End}, {timer.Elapsed.TotalSeconds:0.0} s, {n / timer.Elapsed.TotalSeconds:0} files/s");
        }
        var journalBytes = new FileInfo(journalPath).Length;
        var peakPrivate = Mb();

        // Recovery: what the app does at start.
        timer.Restart();
        var report = new RecoveryService(journalPath).Inspect()!;
        var message = report.Message;
        var resume = report.ResumePlan();
        var recoveryMs = timer.ElapsedMilliseconds;
        Console.WriteLine($"journal {journalBytes / 1048576.0:0.0} MB ({journalBytes / n} bytes per file); recovery {recoveryMs} ms: \"{message}\"; resume plan {resume.Items.Count} file(s)");

        // Run 2: complete, all files.
        timer.Restart();
        using (var journal = new FileRunJournal(journalPath))
        {
            var runner = new JobRunner(new Engine(_ => { }), new JobRunnerOptions
            {
                Journal = journal, History = history, PrintedFiles = printed, Gate = new Gate(), Stat = _ => new FileStamp(-1, default),
            });
            var summary = await runner.RunAsync(RunPlan.FromTicked(Items(), new RunSettings("Soak printer")));
            Console.WriteLine($"run 2 (complete): {summary.End}, {timer.Elapsed.TotalSeconds:0.0} s");
        }
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var endManaged = GC.GetTotalMemory(true) / 1048576.0;
        var historyBytes = new FileInfo(Path.Combine(folder, "history.jsonl")).Length;
        var printedBytes = new FileInfo(Path.Combine(folder, "printed-files.jsonl")).Length;
        timer.Restart();
        var index = new PrintedFilesIndex(Path.Combine(folder, "printed-files.jsonl"));
        index.Load();
        var loadMs = timer.ElapsedMilliseconds;
        Console.WriteLine($"memory: managed {startManaged:0.0} -> {endManaged:0.0} MB after both runs; private {startPrivate:0} -> peak {peakPrivate:0} -> {Mb():0} MB");
        Console.WriteLine($"history.jsonl {historyBytes / 1024.0:0.0} KB for 2 runs ({historyBytes / 2} bytes per run); printed-files.jsonl {printedBytes / 1048576.0:0.00} MB for {n * 2 - 1:N0} entries ({printedBytes / Math.Max(1, n * 2 - 1)} bytes each), loaded in {loadMs} ms");
        return 0;
    }
}
