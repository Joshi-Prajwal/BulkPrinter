using System.Diagnostics;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Tools;
using Xunit.Abstractions;

namespace FolderToPaper.Printing.Tests;

/// <summary>
/// The real JobRunner with the real engine. Prints ONLY to Microsoft Print to PDF (found by driver name), ALWAYS to
/// files in the temp folder. Runs only with tools\run-tests.ps1 -Spooler.
/// </summary>
[Trait("Category", "Spooler")]
[Collection("spooler")]
public class RunnerSpoolerTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _printer = WindowsPrinterCatalog.FindPrintToPdf() ?? "";
    private readonly string _work = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "runner-" + Guid.NewGuid().ToString("N")[..8]);

    public RunnerSpoolerTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => PrintCommands.TryDelete(_work);

    private static int Pages(string pdf)
    {
        using var file = PdfFile.Open(pdf, out _);
        return file?.PageCount ?? -1;
    }

    private async Task WaitForEmptyQueue()
    {
        var timer = Stopwatch.StartNew();
        while (WindowsPrinterCatalog.JobCount(_printer) > 0 && timer.Elapsed < TimeSpan.FromSeconds(60))
            await Task.Delay(200);
        Assert.Equal(0, WindowsPrinterCatalog.JobCount(_printer));
    }

    [SpoolerFact]
    public async Task Thirty_files_print_in_order_and_completely()
    {
        var pattern = new[] { 1, 5, 20 };
        var counts = Enumerable.Range(0, 30).Select(i => pattern[i % 3]).ToList();
        var sources = FixtureMaker.MakePages(Path.Combine(_work, "in"), counts);
        var outDir = Directory.CreateDirectory(Path.Combine(_work, "out")).FullName;
        var items = sources.Select(p => new PrintJobItem(p, Path.GetFileName(p), File.GetLastWriteTime(p), new FileInfo(p).Length)).ToList();
        for (var i = 0; i < items.Count; i++)
            items[i].Apply(new PdfInfo(counts[i], [], PdfProblem.None));

        var gate = new PrintToFileGate();
        using var journal = new FileRunJournal(Path.Combine(_work, "journal.jsonl"));
        var runner = new JobRunner(new WindowsPrintEngine(new WindowsPrinterCatalog()), new JobRunnerOptions
        {
            Gate = gate, Journal = journal,
            OutputFileFor = f => gate.LastOutput = Path.Combine(outDir, RunFolder.OutputName(f.Index, f.Name)),
        });
        var timer = Stopwatch.StartNew();
        var summary = await runner.RunAsync(RunPlan.FromTicked(items, new RunSettings(_printer))).WaitAsync(TimeSpan.FromMinutes(10));
        await PrintCheck.WaitForFileAsync(gate.LastOutput!, TimeSpan.FromSeconds(60));
        _out.WriteLine($"30 files, {counts.Sum()} pages in {timer.Elapsed.TotalSeconds:0.0} s ({timer.Elapsed.TotalMilliseconds / 30:0} ms per file)");

        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(30, summary.Counts["Sent"]);
        var outputs = Directory.GetFiles(outDir).OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.Equal(30, outputs.Count);
        var total = 0;
        for (var i = 0; i < 30; i++)
        {
            Assert.Equal(RunFolder.OutputName(i, Path.GetFileName(sources[i])), Path.GetFileName(outputs[i]));
            var pages = Pages(outputs[i]);
            Assert.Equal(counts[i], pages);
            total += pages;
        }
        Assert.Equal(counts.Sum(), total);

        // Order: the journal started the files 0..29 in order, and the outputs were written in that order.
        var starting = FileRunJournal.Read(journal.LastPath).Where(l => l.Type == JournalTypes.ItemStarting).Select(l => l.Index!.Value).ToList();
        Assert.Equal(Enumerable.Range(0, 30), starting);
        var written = outputs.Select(File.GetLastWriteTimeUtc).ToList();
        Assert.Equal(written.OrderBy(t => t), written);
        Assert.All(items, i => Assert.False(i.IsTicked));
        await WaitForEmptyQueue();
    }

    [SpoolerFact]
    public async Task Killed_mid_run_three_times_recovery_is_right_and_resume_prints_each_file_once()
    {
        var counts = Enumerable.Range(0, 12).Select(i => i % 2 == 0 ? 5 : 1).ToList();
        var inDir = Path.Combine(_work, "in");
        var sources = FixtureMaker.MakePages(inDir, counts);
        var tool = Path.Combine(AppContext.BaseDirectory, "FolderToPaper.Tools.exe");
        Assert.True(File.Exists(tool), "FolderToPaper.Tools.exe is not next to the tests");

        foreach (var killAfter in new[] { 2, 5, 8 })
        {
            var outDir = Path.Combine(_work, $"out-{killAfter}");
            var journalPath = Path.Combine(_work, $"journal-{killAfter}.jsonl");
            var args = $"run-folder \"{inDir}\" --printer \"{_printer}\" --out-dir \"{outDir}\" --journal \"{journalPath}\" --history \"{Path.Combine(_work, "history.jsonl")}\"";

            // 1. Start the real tool as its own process and force-kill it after some files were sent.
            var sentSeen = 0;
            var killed = new TaskCompletionSource();
            using var process = new Process { StartInfo = new ProcessStartInfo(tool, args) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true } };
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not { } line || !line.StartsWith("SENT ", StringComparison.Ordinal) || !(line.Contains(" Sent ") || line.Contains(" Printed "))) return;
                if (Interlocked.Increment(ref sentSeen) == killAfter)
                {
                    using var kill = Process.Start(new ProcessStartInfo("taskkill", $"/F /PID {process.Id}") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
                    kill.WaitForExit();
                    killed.TrySetResult();
                }
            };
            process.Start();
            process.BeginOutputReadLine();
            await killed.Task.WaitAsync(TimeSpan.FromMinutes(5));
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            Assert.NotEqual(0, process.ExitCode);
            await WaitForEmptyQueue();

            // 2. Recovery from the real journal.
            var report = new RecoveryService(journalPath).Inspect();
            Assert.NotNull(report);
            // Printed (the queue confirmed it, step 07) and Sent are both "sent": neither is printed again.
            var statuses = report.Files.Select(f => f.Status == RecoveredStatus.Printed ? RecoveredStatus.Sent : f.Status).ToList();
            var sent = statuses.Count(s => s == RecoveredStatus.Sent);
            var unknown = statuses.Count(s => s == RecoveredStatus.Unknown);
            var waiting = statuses.Count(s => s == RecoveredStatus.Waiting);
            var unknownIndex = statuses.IndexOf(RecoveredStatus.Unknown);
            string? unknownOutput = unknownIndex < 0 ? null : Path.Combine(outDir, RunFolder.OutputName(unknownIndex, Path.GetFileName(sources[unknownIndex])));
            _out.WriteLine($"Kill after {killAfter} sent: found {sent} Sent, {unknown} Unknown, {waiting} Waiting. " +
                           (unknownOutput is null ? "No file was mid-print."
                               : $"Unknown file #{unknownIndex + 1}: output {(File.Exists(unknownOutput) ? $"exists, {new FileInfo(unknownOutput).Length} bytes, {Pages(unknownOutput)} pages" : "does not exist")}.") +
                           $" Message: {report.Message}");

            // The rule, not a fixed number: at least what the tool reported, at most one in doubt, the rest waiting,
            // and in order (Sent ... then maybe one Unknown ... then Waiting).
            Assert.InRange(sent, killAfter, killAfter + 1);
            Assert.InRange(unknown, 0, 1);
            Assert.Equal(12, sent + unknown + waiting);
            Assert.Equal(Enumerable.Repeat(RecoveredStatus.Sent, sent).Concat(Enumerable.Repeat(RecoveredStatus.Unknown, unknown)).Concat(Enumerable.Repeat(RecoveredStatus.Waiting, waiting)), statuses);

            // Nothing marked Sent that was not sent: every Sent file has a complete output with the right pages.
            var before = new Dictionary<string, (DateTime Time, long Size)>();
            for (var i = 0; i < 12; i++)
            {
                var output = Path.Combine(outDir, RunFolder.OutputName(i, Path.GetFileName(sources[i])));
                if (statuses[i] == RecoveredStatus.Sent)
                {
                    Assert.True(await PrintCheck.WaitForFileAsync(output, TimeSpan.FromSeconds(30)), $"Sent file {i + 1} has no output");
                    Assert.Equal(counts[i], Pages(output));
                }
                else if (statuses[i] == RecoveredStatus.Waiting)
                {
                    Assert.False(File.Exists(output), $"Waiting file {i + 1} already has an output");
                }
                if (File.Exists(output))
                    before[output] = (File.GetLastWriteTimeUtc(output), new FileInfo(output).Length);
            }

            // 3. Resume from the report (the tool's --resume uses RecoveryService.ResumePlan) and run to the end.
            using var resume = Process.Start(new ProcessStartInfo(tool, args + " --resume") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
            var resumeText = await resume.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromMinutes(5));
            await resume.WaitForExitAsync();
            Assert.True(resume.ExitCode == 0, resumeText);
            await WaitForEmptyQueue();

            // No file printed twice: outputs from before the kill are untouched. None skipped: every Waiting file now has
            // its output. The file in doubt is not printed again by itself.
            var resumeJournal = FileRunJournal.Read(FileRunJournal.LastPathFor(journalPath));
            var resumed = resumeJournal.Where(l => l.Type == JournalTypes.ItemStarting).Select(l => l.Path!).ToList();
            var expected = Enumerable.Range(0, 12).Where(i => statuses[i] == RecoveredStatus.Waiting).Select(i => sources[i]).ToList();
            Assert.Equal(expected, resumed);
            foreach (var (output, old) in before)
                Assert.Equal(old, (File.GetLastWriteTimeUtc(output), new FileInfo(output).Length));
            for (var i = 0; i < 12; i++)
            {
                var output = Path.Combine(outDir, RunFolder.OutputName(i, Path.GetFileName(sources[i])));
                if (statuses[i] != RecoveredStatus.Unknown)
                {
                    Assert.True(await PrintCheck.WaitForFileAsync(output, TimeSpan.FromSeconds(30)), $"file {i + 1} has no output after resume");
                    Assert.Equal(counts[i], Pages(output));
                }
            }
            Assert.Null(new RecoveryService(journalPath).Inspect()); // the resumed run finished
            _out.WriteLine($"  Resume printed {resumed.Count} files; {before.Count} earlier outputs unchanged.");
        }
    }

    /// <summary>Printer reported as offline after 2 files, through the real engine's own printer check.</summary>
    private sealed class SwitchableCatalog(IPrinterCatalog inner) : IPrinterCatalog
    {
        public volatile bool Offline;
        public IReadOnlyList<PrinterInfo> GetPrinters() => inner.GetPrinters();
        public string? GetDefaultPrinterName() => inner.GetDefaultPrinterName();
        public PrinterStatus GetStatus(string name) => Offline ? PrinterStatus.Offline : inner.GetStatus(name);
        public Task<PrinterCapabilities> GetCapabilitiesAsync(string name, CancellationToken ct = default) => inner.GetCapabilitiesAsync(name, ct);
        public void Refresh() => inner.Refresh();
        public bool PrintTestPage(string name) => false;
        public bool OpenPrinterSettings(string name) => false;
    }

    [SpoolerFact]
    public async Task Printer_going_offline_mid_run_pauses_and_continue_finishes()
    {
        var sources = FixtureMaker.MakePages(Path.Combine(_work, "in"), [1, 1, 1, 1]);
        var outDir = Directory.CreateDirectory(Path.Combine(_work, "out")).FullName;
        var items = sources.Select(p => new PrintJobItem(p, Path.GetFileName(p), File.GetLastWriteTime(p), new FileInfo(p).Length)).ToList();
        foreach (var item in items) item.Apply(new PdfInfo(1, [], PdfProblem.None));

        var catalog = new SwitchableCatalog(new WindowsPrinterCatalog());
        var gate = new PrintToFileGate();
        var sent = 0;
        var runner = new JobRunner(new WindowsPrintEngine(catalog), new JobRunnerOptions
        {
            Gate = new CallbackGate(gate, () => { if (++sent == 2) catalog.Offline = true; }),
            OutputFileFor = f => gate.LastOutput = Path.Combine(outDir, RunFolder.OutputName(f.Index, f.Name)),
        });
        var run = runner.RunAsync(RunPlan.FromTicked(items, new RunSettings(_printer)));
        var timer = Stopwatch.StartNew();
        while (runner.State != RunState.Paused && timer.Elapsed < TimeSpan.FromMinutes(2)) await Task.Delay(50);

        Assert.Equal(RunState.Paused, runner.State);
        Assert.Equal(PauseReason.PrinterNotAvailable, runner.PauseReason);
        Assert.Equal([JobStatus.Sent, JobStatus.Sent, JobStatus.Waiting, JobStatus.Waiting], items.Select(i => i.Status));
        Assert.Equal(2, Directory.GetFiles(outDir).Length);

        catalog.Offline = false; // the printer is back
        runner.Resume();
        Assert.Equal(RunEnd.Completed, (await run.WaitAsync(TimeSpan.FromMinutes(2))).End);
        await PrintCheck.WaitForFileAsync(gate.LastOutput!, TimeSpan.FromSeconds(60));
        Assert.Equal(4, Directory.GetFiles(outDir).Length);
        Assert.All(items, i => Assert.Equal(JobStatus.Sent, i.Status));
        await WaitForEmptyQueue();
    }

    private sealed class CallbackGate(IPrinterQueueGate inner, Action afterSent) : IPrinterQueueGate
    {
        public Task WaitUntilReadyAsync(string printerName, CancellationToken ct) => inner.WaitUntilReadyAsync(printerName, ct);
        public async Task<QueueWaitResult> ConfirmAsync(string printerName, PrintFileResult result, IProgress<string?>? attention, CancellationToken ct)
        {
            var wait = await inner.ConfirmAsync(printerName, result, attention, ct);
            afterSent();
            return wait;
        }
    }
}
