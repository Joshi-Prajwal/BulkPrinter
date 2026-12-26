using System.Diagnostics;
using FolderToPaper.Core;
using FolderToPaper.Tools;

namespace FolderToPaper.Pdf.Tests;

/// <summary>
/// The PDF reader in worker processes (step 10). The hanging file is a real one from the step 10 corpus: in-process it
/// held PDFium for good and stopped the rest of a scan.
/// </summary>
public sealed class IsolatedInspectorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "isolated-" + Guid.NewGuid().ToString("N")[..8]);
    private string Hanging => Path.Combine(AppContext.BaseDirectory, "hostile", "hangs-pdfium.pdf");

    public IsolatedInspectorTests() => FixtureMaker.MakeAll(_dir);
    public void Dispose() => PrintCommands.TryDelete(_dir);

    [Fact]
    public async Task The_worker_reads_every_fixture_exactly_like_the_in_process_reader()
    {
        using var isolated = new IsolatedPdfInspector();
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, IsolatedPdfInspector.WorkerFileName)));
        var direct = new PdfiumInspector();
        foreach (var file in Directory.GetFiles(_dir, "*.pdf", SearchOption.AllDirectories))
        {
            var a = await direct.InspectAsync(file);
            var b = await isolated.InspectAsync(file);
            Assert.Equal((a.Problem, a.PageCount), (b.Problem, b.PageCount));
            Assert.Equal(a.PageSizes, b.PageSizes);
        }
        Assert.Equal(0, isolated.Restarts);
    }

    [Fact]
    public async Task A_file_that_hangs_pdfium_ends_only_its_worker_and_the_next_files_go_on()
    {
        var before = Process.GetProcessesByName("FolderToPaper.PdfWorker").Select(p => p.Id).ToHashSet(); // workers of other apps
        using var isolated = new IsolatedPdfInspector(timeLimit: TimeSpan.FromSeconds(3));
        var timer = Stopwatch.StartNew();
        var hang = await isolated.InspectAsync(Hanging);
        Assert.Equal(PdfProblem.TimedOut, hang.Problem);
        Assert.InRange(timer.Elapsed.TotalSeconds, 2.5, 8);
        Assert.Equal(1, isolated.Restarts);
        // The very next file is read at once by a fresh worker.
        timer.Restart();
        var next = await isolated.InspectAsync(Path.Combine(_dir, FixtureMaker.Pages5));
        Assert.Equal((PdfProblem.None, 5), (next.Problem, next.PageCount));
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(3), $"took {timer.Elapsed}");
        // No stuck worker is left behind: every worker started by this test is one the reader still uses.
        var started = Process.GetProcessesByName("FolderToPaper.PdfWorker").Select(p => p.Id).Where(id => !before.Contains(id)).ToList();
        Assert.All(started, id => Assert.Contains(id, isolated.WorkerIds));
    }

    [Fact]
    public async Task Three_callers_at_once_with_a_hanging_file_among_them_all_get_answers()
    {
        using var isolated = new IsolatedPdfInspector(timeLimit: TimeSpan.FromSeconds(3));
        var files = new[] { Hanging, FixtureMaker.Pages1, FixtureMaker.Pages20, FixtureMaker.Damaged, FixtureMaker.UserPassword, FixtureMaker.A3 }
            .Select(f => f == Hanging ? f : Path.Combine(_dir, f)).ToList();
        var results = await Task.WhenAll(files.Select(f => isolated.InspectAsync(f))).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal([PdfProblem.TimedOut, PdfProblem.None, PdfProblem.None, PdfProblem.Damaged, PdfProblem.NeedsPassword, PdfProblem.None],
            results.Select(r => r.Problem));
    }

    [Fact]
    public async Task Without_the_worker_file_it_reads_in_process_and_cheap_checks_need_no_worker()
    {
        using var noWorker = new IsolatedPdfInspector(workerPath: Path.Combine(_dir, "missing.exe"));
        Assert.Equal(5, (await noWorker.InspectAsync(Path.Combine(_dir, FixtureMaker.Pages5))).PageCount);
        using var isolated = new IsolatedPdfInspector();
        Assert.Equal(PdfProblem.NotFound, (await isolated.InspectAsync(Path.Combine(_dir, "gone.pdf"))).Problem);
        Assert.Equal(PdfProblem.EmptyFile, (await isolated.InspectAsync(Path.Combine(_dir, FixtureMaker.Empty))).Problem);
        Assert.Empty(isolated.WorkerIds);
    }

    [Fact]
    public async Task Disposing_ends_every_worker()
    {
        var isolated = new IsolatedPdfInspector();
        await isolated.InspectAsync(Path.Combine(_dir, FixtureMaker.Pages5));
        var ids = isolated.WorkerIds;
        Assert.NotEmpty(ids);
        isolated.Dispose();
        foreach (var id in ids)
            Assert.Throws<ArgumentException>(() => Process.GetProcessById(id));
    }
}
