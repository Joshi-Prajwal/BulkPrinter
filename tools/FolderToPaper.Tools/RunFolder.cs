using System.Diagnostics;
using System.Globalization;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Printing;

namespace FolderToPaper.Tools;

/// <summary>
/// Dev and test gate for print-to-file runs: after a Sent file, waits until its job has left the Windows queue
/// (the real <see cref="QueueWatchGate"/>, when given) and then until Microsoft Print to PDF has finished writing
/// its output, so the spooler never holds more than one of our jobs.
/// </summary>
public sealed class PrintToFileGate(IPrinterQueueGate? queue = null) : IPrinterQueueGate
{
    public string? LastOutput { get; set; }
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(120);
    public int Late { get; private set; }
    public List<QueueWaitKind> Results { get; } = [];

    public Task WaitUntilReadyAsync(string printerName, CancellationToken ct) => Task.CompletedTask;

    public async Task<QueueWaitResult> ConfirmAsync(string printerName, PrintFileResult result, IProgress<string?>? attention, CancellationToken ct)
    {
        var wait = queue is null ? QueueWaitResult.NotChecked : await queue.ConfirmAsync(printerName, result, attention, ct);
        lock (Results) Results.Add(wait.Kind);
        if (LastOutput is { } output && !await PrintCheck.WaitForFileAsync(output, Timeout))
            Late++;
        return wait;
    }
}

/// <summary>run-folder: the real JobRunner with the real engine. Prints only to Microsoft Print to PDF as files,
/// unless --confirm-real is given (same rule as print-one).</summary>
public static class RunFolder
{
    public static string OutputName(int folderIndex, string name) => $"{folderIndex + 1:0000}-{name}";

    public static async Task<int> Run(string[] args)
    {
        string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        int? IntArg(string name) => int.TryParse(Arg(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

        if (args.Length < 2 || Arg("--printer") is not { } printer)
        {
            Console.WriteLine("Usage: run-folder <folder> --printer \"<name>\" --out-dir <dir> [--limit N] [--pause-after N] " +
                              "[--journal <file>] [--history <file>] [--resume] [--mem-every N] [--confirm-real]");
            return 1;
        }
        var folder = Path.GetFullPath(args[1]);
        var outDir = Arg("--out-dir") is { } o ? Path.GetFullPath(o) : null;
        var isPdfPrinter = WindowsPrinterCatalog.IsPrintToPdf(printer);
        if (!args.Contains("--confirm-real") && !(isPdfPrinter && outDir is not null))
        {
            Console.WriteLine("Refused: without --confirm-real only Microsoft Print to PDF with --out-dir <folder> is allowed.");
            return 2;
        }
        if (isPdfPrinter && outDir is null)
        {
            Console.WriteLine("Refused: Microsoft Print to PDF needs --out-dir (otherwise Windows would ask where to save).");
            return 2;
        }

        // Never the app's own journal or history: a dev run must not show up in the user's recovery screen.
        // With FOLDERTOPAPER_DATA_DIR set, everything goes there instead.
        var work = Path.Combine(ToolPaths.DataFolder(), "run-folder");
        var journalPath = Path.GetFullPath(Arg("--journal") ?? Path.Combine(work, "journal.jsonl"));
        var historyPath = Path.GetFullPath(Arg("--history") ?? Path.Combine(work, "history.jsonl"));
        var log = new FileLogger(Path.Combine(work, "run-folder.log"));
        var proc = Process.GetCurrentProcess();
        var total = Stopwatch.StartNew();

        // Folder order (natural sort), as the screen shows it. Output names use this index, so a resumed run
        // writes the same names and a second print of a file would be visible.
        var found = FolderScanner.Find(folder, includeSubfolders: false).Files
            .OrderBy(f => f.RelativeName, NaturalComparer.Instance).ToList();
        var folderIndex = found.Select((f, i) => (f.Path, i)).ToDictionary(x => x.Path, x => x.i, StringComparer.OrdinalIgnoreCase);

        RunPlan plan;
        if (args.Contains("--resume"))
        {
            var report = new RecoveryService(journalPath, log).Inspect();
            if (report is null)
            {
                Console.WriteLine("Nothing to resume.");
                return 3;
            }
            Console.WriteLine($"RECOVERY {report.Message}");
            plan = report.ResumePlan();
        }
        else
        {
            var items = found.Select(f => new PrintJobItem(f.Path, f.RelativeName, f.LastWriteTime, f.Size)).ToList();
            var inspector = new PdfiumInspector(log);
            await PdfBatch.InspectAllAsync(items.Select(i => i.Path).ToList(), inspector, (i, info) => items[i].Apply(info), default);
            var limit = IntArg("--limit") ?? int.MaxValue;
            var ticked = items.Where(i => i.IsTicked).Take(limit).ToList();
            Console.WriteLine($"Found {items.Count} PDFs; printing {ticked.Count} ({ticked.Sum(i => i.Pages ?? 0)} pages). Checked in {total.ElapsedMilliseconds} ms.");
            plan = RunPlan.FromTicked(ticked, new RunSettings(printer));
        }

        var gate = new PrintToFileGate(new QueueWatchGate(new WindowsPrintQueueReader(log), log));
        using var journal = new FileRunJournal(journalPath, log);
        using var power = new WindowsPowerRequest(log);
        var engine = new WindowsPrintEngine(new WindowsPrinterCatalog(log), log);
        var runner = new JobRunner(engine, new JobRunnerOptions
        {
            Gate = gate, Power = power, Journal = journal, History = new FileRunHistory(historyPath, log), Log = log,
            Inspect = (p, ct) => new PdfiumInspector(log).InspectAsync(p, ct),
            OutputFileFor = outDir is null ? null : f =>
            {
                var index = folderIndex.TryGetValue(f.Path, out var x) ? x : f.Index;
                return gate.LastOutput = Path.Combine(outDir, OutputName(index, Path.GetFileName(f.Path)));
            },
        });
        if (outDir is not null)
            Directory.CreateDirectory(outDir);

        var pauseAfter = IntArg("--pause-after");
        var memEvery = IntArg("--mem-every") ?? 0;
        var lastDone = 0;
        string Mem()
        {
            proc.Refresh();
            return $"private {proc.PrivateMemorySize64 / 1048576.0:0.0} MB, working set {proc.WorkingSet64 / 1048576.0:0.0} MB";
        }
        if (memEvery > 0) Console.WriteLine($"MEM after 0 files: {Mem()}");

        runner.Warning += (_, w) => Console.WriteLine("WARNING " + w.Message);
        runner.StateChanged += (_, _) =>
        {
            if (runner.State == RunState.Paused)
                Console.WriteLine($"PAUSED {runner.PauseReason}: {runner.PauseMessage}");
        };
        var progress = new ConsoleProgress(p =>
        {
            if (p.FilesDone == lastDone) return;
            lastDone = p.FilesDone;
            var item = plan.Items[p.FilesDone - 1];
            // Lines start with a fixed word so tests can read them: SENT <index in plan> <status>.
            Console.WriteLine($"SENT {p.FilesDone - 1} {item.Status} {item.Name} | {p.FilesDone}/{p.FilesTotal} {p.Elapsed:hh\\:mm\\:ss} {p.TimeLeftText}");
            if (memEvery > 0 && p.FilesDone % memEvery == 0) Console.WriteLine($"MEM after {p.FilesDone} files: {Mem()}");
            if (pauseAfter == p.FilesDone) runner.Pause();
        });

        // Any pause (--pause-after, printer not responding, check the printer) asks on the console.
        var paused = new SemaphoreSlim(0);
        runner.StateChanged += (_, _) => { if (runner.State == RunState.Paused) paused.Release(); };
        var run = runner.RunAsync(plan, progress);
        _ = Task.Run(async () =>
        {
            while (!run.IsCompleted)
            {
                await paused.WaitAsync(); // no polling; the process ends when the run ends
                if (runner.State != RunState.Paused) continue;
                var again = runner.PauseReason == PauseReason.CheckThePrinter ? ", 'again' to print that file again" : "";
                Console.WriteLine($"Press Enter to continue{again}, or type 'stop'.");
                var answer = Console.ReadLine()?.Trim().ToLowerInvariant();
                runner.Resume(answer switch
                {
                    null or "stop" => ResumeDecision.Stop, // no console: never wait forever
                    "again" => ResumeDecision.PrintAgain,
                    _ => ResumeDecision.Continue,
                });
            }
        });
        var summary = await run;

        // The last file's output may still be being written.
        if (gate.LastOutput is { } last) await PrintCheck.WaitForFileAsync(last, TimeSpan.FromSeconds(60));
        Console.WriteLine($"DONE {summary.End} in {total.Elapsed.TotalSeconds:0.0} s: " +
                          string.Join(", ", summary.Counts.Select(c => $"{c.Key} {c.Value}")));
        if (plan.Items.Count > 0)
            Console.WriteLine($"Per file: {total.Elapsed.TotalMilliseconds / plan.Items.Count:0} ms average (whole run incl. checking).");
        if (memEvery > 0) Console.WriteLine($"MEM at end: {Mem()}");
        Console.WriteLine($"Late outputs: {gate.Late}. Queue jobs now: {WindowsPrinterCatalog.JobCount(printer)}. " +
                          "Queue waits: " + string.Join(", ", gate.Results.GroupBy(k => k).Select(g => $"{g.Key} {g.Count()}")) + ".");
        return summary.End == RunEnd.Completed ? 0 : 5;
    }

    private sealed class ConsoleProgress(Action<RunProgress> report) : IProgress<RunProgress>
    {
        private readonly object _gate = new();
        public void Report(RunProgress value) { lock (_gate) report(value); }
    }
}

/// <summary>Where the tools write logs, journals and history: FOLDERTOPAPER_DATA_DIR when set, else %TEMP%\FolderToPaper
/// (never %APPDATA%\FolderToPaper, so a developer run never shows up in the real app).</summary>
public static class ToolPaths
{
    public static string DataFolder() =>
        string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(AppPaths.DataDirVariable))
            ? Path.Combine(Path.GetTempPath(), "FolderToPaper")
            : AppPaths.DataFolder;
}
