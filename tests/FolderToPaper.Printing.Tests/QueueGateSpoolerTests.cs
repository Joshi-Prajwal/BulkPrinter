using System.Diagnostics;
using FolderToPaper.Core;
using FolderToPaper.Tools;
using Xunit.Abstractions;

namespace FolderToPaper.Printing.Tests;

/// <summary>
/// The real queue wait (QueueWatchGate + WindowsPrintQueueReader) with the real engine. Prints ONLY to Microsoft Print
/// to PDF (found by driver name), ALWAYS to files in the temp folder. Runs only with tools\run-tests.ps1 -Spooler.
/// Real printers and network queues are NOT tested here.
/// </summary>
[Trait("Category", "Spooler")]
[Collection("spooler")]
public class QueueGateSpoolerTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _printer = WindowsPrinterCatalog.FindPrintToPdf() ?? "";
    private readonly string _work = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "queue-" + Guid.NewGuid().ToString("N")[..8]);

    public QueueGateSpoolerTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => PrintCommands.TryDelete(_work);

    /// <summary>Reads the real queue and records the most of OUR jobs it ever saw at once.</summary>
    private sealed class CountingReader(IPrintQueueReader inner, Func<QueueJob, bool> ours) : IPrintQueueReader
    {
        public int MaxOurs;
        public int Reads;
        public int SawOurJob;
        public IReadOnlyList<QueueJob>? ReadJobs(string printerName)
        {
            var jobs = inner.ReadJobs(printerName);
            Reads++;
            var n = jobs?.Count(ours) ?? 0;
            if (n > 0) SawOurJob++;
            MaxOurs = Math.Max(MaxOurs, n);
            return jobs;
        }
    }

    [SpoolerFact]
    public async Task Real_queue_wait_sends_each_file_only_after_the_previous_job_left_the_queue()
    {
        var counts = new[] { 20, 1, 12, 3, 8, 1 };
        var sources = FixtureMaker.MakePages(Path.Combine(_work, "in"), counts);
        var outDir = Directory.CreateDirectory(Path.Combine(_work, "out")).FullName;
        var names = sources.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var reader = new CountingReader(new WindowsPrintQueueReader(), j => names.Contains(j.Document));
        var gate = new QueueWatchGate(reader);
        var items = sources.Select(p => new PrintJobItem(p, Path.GetFileName(p), File.GetLastWriteTime(p), new FileInfo(p).Length)).ToList();
        for (var i = 0; i < items.Count; i++) items[i].Apply(new PdfInfo(counts[i], [], PdfProblem.None));

        var jobsWhenSending = new List<int>();
        var seenWhileSending = new List<QueueJob>(); // our job, read from the real queue while its pages were being sent
        var started = DateTime.UtcNow;
        var engine = new SpyEngine(new WindowsPrintEngine(new WindowsPrinterCatalog()),
            () => jobsWhenSending.Add(new WindowsPrintQueueReader().ReadJobs(_printer)?.Count(j => names.Contains(j.Document)) ?? -1),
            name =>
            {
                var job = new WindowsPrintQueueReader().ReadJobs(_printer)?.FirstOrDefault(j => j.Document == name);
                if (job is not null) lock (seenWhileSending) seenWhileSending.Add(job);
            });
        using var journal = new FileRunJournal(Path.Combine(_work, "journal.jsonl"));
        var runner = new JobRunner(engine, new JobRunnerOptions
        {
            Gate = gate, Journal = journal,
            OutputFileFor = f => Path.Combine(outDir, Path.GetFileName(f.Path)),
        });
        var timer = Stopwatch.StartNew();
        var summary = await runner.RunAsync(RunPlan.FromTicked(items, new RunSettings(_printer))).WaitAsync(TimeSpan.FromMinutes(5));

        var results = FileRunJournal.Read(journal.LastPath).Where(l => l.Type == JournalTypes.QueueResult).Select(l => l.Queue!.Value).ToList();
        _out.WriteLine($"{items.Count} files in {timer.Elapsed.TotalSeconds:0.0} s; queue reads {reader.Reads}, reads that saw our job {reader.SawOurJob}, " +
                       $"most of our jobs at once {reader.MaxOurs}; our jobs in the queue when each file was sent: {string.Join(",", jobsWhenSending)}; " +
                       $"results: {string.Join(",", results)}; samples of our job while sending: {seenWhileSending.Count} " +
                       $"({string.Join("; ", seenWhileSending.Take(3).Select(j => $"{j.Document} user={j.User} flags={j.Flags} submitted={j.SubmittedUtc:HH:mm:ss.fff}"))})");
        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.All(jobsWhenSending, n => Assert.Equal(0, n)); // never a second job while the first was in the queue
        Assert.True(reader.MaxOurs <= 1, $"saw {reader.MaxOurs} of our jobs at once");
        Assert.Equal(Enumerable.Repeat(QueueWaitKind.LeftQueueNormally, items.Count), results);
        // When the wait ends the job has left the queue, so the PDF must already be complete.
        foreach (var (source, pages) in sources.Zip(counts))
        {
            using var pdf = FolderToPaper.Pdf.PdfFile.Open(Path.Combine(outDir, Path.GetFileName(source)), out _);
            Assert.Equal(pages, pdf?.PageCount ?? -1);
        }
        Assert.Equal(0, WindowsPrinterCatalog.JobCount(_printer));
        // The real queue shows our job the way QueueWatchGate looks for it: our file name, our Windows user, a
        // submitted time after the run started.
        Assert.NotEmpty(seenWhileSending);
        Assert.All(seenWhileSending, j =>
        {
            Assert.True(string.Equals(j.User, Environment.UserName, StringComparison.OrdinalIgnoreCase), $"user {j.User}");
            Assert.True(j.SubmittedUtc >= started - QueueWatchGate.ClockSlack, $"submitted {j.SubmittedUtc:O}, run started {started:O}");
        });
    }

    [SpoolerFact]
    public void Reader_sees_the_queue_and_never_changes_it()
    {
        var before = WindowsPrinterCatalog.JobCount(_printer);
        var jobs = new WindowsPrintQueueReader().ReadJobs(_printer);
        Assert.NotNull(jobs);
        Assert.Equal(before, jobs!.Count);
        Assert.Null(new WindowsPrintQueueReader().ReadJobs("No such printer " + Guid.NewGuid())); // unreadable: null, no exception
    }

    private sealed class SpyEngine(IPrintEngine inner, Action beforeEach, Action<string> onPage) : IPrintEngine
    {
        public Task<PrintFileResult> PrintFileAsync(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct)
        {
            beforeEach();
            var name = Path.GetFileName(request.FilePath);
            var pages = new PageSpy(p => { if (p.PagesSent >= 2) onPage(name); progress?.Report(p); });
            return inner.PrintFileAsync(request, pages, ct);
        }
    }

    private sealed class PageSpy(Action<PrintProgress> report) : IProgress<PrintProgress>
    {
        public void Report(PrintProgress value) => report(value);
    }
}
