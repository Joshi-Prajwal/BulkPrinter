using FolderToPaper.Core;
using FolderToPaper.Tools;
using F = FolderToPaper.Tools.FixtureMaker;

namespace FolderToPaper.Pdf.Tests;

/// <summary>Creates all fixtures once in a temp folder for the whole test class.</summary>
public sealed class FixtureFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FolderToPaper.Tests", "fixtures-" + Guid.NewGuid().ToString("N")[..8]);

    public FixtureFolder() => FixtureMaker.MakeAll(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(Path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            System.IO.File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(Path, recursive: true);
    }
}

[Collection("pdfium-memory")] // shares the process-wide PDFium counters with PdfFileTests: never in parallel
public class PdfInspectorTests : IClassFixture<FixtureFolder>
{
    private const double Tolerance = 0.6; // mm; drivers and PDF writers round to whole points
    private readonly FixtureFolder _fx;
    private readonly PdfiumInspector _inspector = new();

    public PdfInspectorTests(FixtureFolder fx) => _fx = fx;

    private Task<PdfInfo> Inspect(string name) => _inspector.InspectAsync(_fx.File(name));

    private static void AssertSize(PageSize actual, double w, double h)
    {
        Assert.InRange(actual.WidthMm, w - Tolerance, w + Tolerance);
        Assert.InRange(actual.HeightMm, h - Tolerance, h + Tolerance);
    }

    private async Task AssertPages(string name, int count, double w, double h)
    {
        var info = await Inspect(name);
        Assert.Equal(PdfProblem.None, info.Problem);
        Assert.Equal(count, info.PageCount);
        Assert.Equal(count, info.PageSizes.Count);
        foreach (var size in info.PageSizes)
            AssertSize(size, w, h);
    }

    [Fact] public Task Five_pages() => AssertPages(F.Pages5, 5, 210, 297);
    [Fact] public Task Twenty_pages() => AssertPages(F.Pages20, 20, 210, 297);
    [Fact] public Task One_page() => AssertPages(F.Pages1, 1, 210, 297);
    [Fact] public Task A4_is_210_by_297() => AssertPages(F.A4, 1, 210, 297);
    [Fact] public Task A3_is_297_by_420() => AssertPages(F.A3, 1, 297, 420);
    [Fact] public Task Letter_is_216_by_279() => AssertPages(F.Letter, 1, 215.9, 279.4);
    [Fact] public Task Landscape_is_297_by_210() => AssertPages(F.Landscape, 1, 297, 210);
    [Fact] public Task Rotate_90_swaps_width_and_height() => AssertPages(F.Rotate90, 1, 297, 210);
    [Fact] public Task CropBox_is_used_instead_of_MediaBox() => AssertPages(F.CropBox, 1, 150, 200);
    [Fact] public Task Unicode_name_opens() => AssertPages(F.Unicode, 1, 210, 297);
    [Fact] public Task Upper_case_extension_opens() => AssertPages(F.UpperCaseExtension, 1, 210, 297);
    [Fact] public Task Nested_file_opens() => AssertPages(F.NestedB, 3, 210, 297);
    [Fact] public Task Hidden_file_still_inspects_if_asked() => AssertPages(F.Hidden, 1, 210, 297);
    [Fact] public Task Owner_password_only_is_a_normal_file() => AssertPages(F.OwnerPasswordOnly, 2, 210, 297);

    [Fact]
    public async Task Path_longer_than_260_characters_opens()
    {
        Assert.True(_fx.File(F.LongPath).Length > 260, "fixture path should be longer than 260 characters");
        await AssertPages(F.LongPath, 2, 210, 297);
    }

    [Fact]
    public async Task Mixed_sizes_are_read_per_page()
    {
        var info = await Inspect(F.MixedA4A3);
        Assert.Equal(2, info.PageCount);
        AssertSize(info.PageSizes[0], 210, 297);
        AssertSize(info.PageSizes[1], 297, 420);
        Assert.Equal("Mixed", PaperNames.DescribeFile(info.PageSizes));
    }

    [Fact]
    public async Task User_password_needs_a_password()
    {
        var info = await Inspect(F.UserPassword);
        Assert.Equal(PdfProblem.NeedsPassword, info.Problem);
        Assert.True(info.NeedsUserPassword);
        Assert.False(info.IsDamaged);
        Assert.Equal(0, info.PageCount);
    }

    [Theory]
    [InlineData(F.Damaged, PdfProblem.Damaged)]
    [InlineData(F.NotAPdf, PdfProblem.Damaged)]
    [InlineData(F.Empty, PdfProblem.EmptyFile)]
    public async Task Broken_files_are_reported_not_thrown(string name, PdfProblem expected)
    {
        var info = await Inspect(name);
        Assert.Equal(expected, info.Problem);
        Assert.True(info.IsDamaged);
    }

    [Fact]
    public async Task Missing_file_is_not_found()
    {
        Assert.Equal(PdfProblem.NotFound, (await Inspect("no-such-file.pdf")).Problem);
    }

    [Fact]
    public async Task Original_file_is_not_changed()
    {
        var path = _fx.File(F.Pages5);
        var before = await File.ReadAllBytesAsync(path);
        var written = File.GetLastWriteTimeUtc(path);
        await _inspector.InspectAsync(path);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task File_locked_by_another_program_is_busy()
    {
        var path = _fx.File(F.A3);
        await using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(PdfProblem.Busy, (await _inspector.InspectAsync(path)).Problem);
        Assert.Equal(PdfProblem.None, (await _inspector.InspectAsync(path)).Problem);
    }

    [Fact]
    public async Task Time_limit_gives_timed_out_and_the_next_file_still_works()
    {
        var instant = new PdfiumInspector(timeLimit: TimeSpan.Zero);
        Assert.Equal(PdfProblem.TimedOut, (await instant.InspectAsync(_fx.File(F.Pages20))).Problem);
        Assert.Equal(PdfProblem.None, (await _inspector.InspectAsync(_fx.File(F.Pages20))).Problem);
    }

    [Fact]
    public async Task Cancelled_request_returns_cancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Equal(PdfProblem.Cancelled, (await _inspector.InspectAsync(_fx.File(F.A4), cts.Token)).Problem);
    }

    [Fact]
    public async Task Garbage_input_never_throws()
    {
        var dir = Path.Combine(_fx.Path, "garbage");
        Directory.CreateDirectory(dir);
        var random = new Random(1);
        var headers = new[] { "", "%PDF-1.4\n", "%PDF-1.7\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n", "%PDF-2.0\nxref\n0 1\ntrailer\n<<>>\n%%EOF" };
        for (var i = 0; i < 60; i++)
        {
            var body = new byte[random.Next(1, 20_000)];
            random.NextBytes(body);
            var path = Path.Combine(dir, $"g{i}.pdf");
            await File.WriteAllBytesAsync(path, [.. System.Text.Encoding.ASCII.GetBytes(headers[i % headers.Length]), .. body]);
            var info = await _inspector.InspectAsync(path);
            Assert.NotNull(info);
        }

        // A truncated real PDF, a folder instead of a file, and invalid paths.
        var valid = await File.ReadAllBytesAsync(_fx.File(F.Pages20));
        var truncated = Path.Combine(dir, "truncated.pdf");
        await File.WriteAllBytesAsync(truncated, valid[..(valid.Length / 2)]);
        Assert.NotNull(await _inspector.InspectAsync(truncated));
        Assert.Equal(PdfProblem.NotFound, (await _inspector.InspectAsync(dir)).Problem);
        Assert.NotEqual(PdfProblem.None, (await _inspector.InspectAsync("")).Problem);
        Assert.NotEqual(PdfProblem.None, (await _inspector.InspectAsync("C:\\bad|name?.pdf")).Problem);
    }

    [Fact]
    public async Task Several_callers_at_once_get_correct_answers()
    {
        var names = new[] { F.Pages1, F.Pages5, F.Pages20, F.A3, F.UserPassword, F.Damaged };
        var expected = new[] { 1, 5, 20, 1, 0, 0 };
        for (var round = 0; round < 5; round++)
        {
            var results = await Task.WhenAll(names.Select(n => _inspector.InspectAsync(_fx.File(n))));
            Assert.Equal(expected, results.Select(r => r.PageCount));
        }
    }
}

[Collection("pdfium-memory")]
public class PdfBatchTests
{
    private sealed class SlowInspector : IPdfInspector
    {
        public int Running;
        public int MaxRunning;
        public int Calls;

        public async Task<PdfInfo> InspectAsync(string path, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Calls);
            var now = Interlocked.Increment(ref Running);
            lock (this) MaxRunning = Math.Max(MaxRunning, now);
            try
            {
                await Task.Delay(20, ct);
                return new PdfInfo(int.Parse(Path.GetFileNameWithoutExtension(path)), [], PdfProblem.None);
            }
            catch (OperationCanceledException)
            {
                return PdfInfo.Failed(PdfProblem.Cancelled);
            }
            finally
            {
                Interlocked.Decrement(ref Running);
            }
        }
    }

    [Fact]
    public async Task Reports_every_file_with_at_most_three_at_once()
    {
        var inspector = new SlowInspector();
        var paths = Enumerable.Range(0, 30).Select(i => $"{i}.pdf").ToList();
        var results = new int[30];
        await PdfBatch.InspectAllAsync(paths, inspector, (i, info) => results[i] = info.PageCount, CancellationToken.None);
        Assert.Equal(Enumerable.Range(0, 30), results);
        Assert.Equal(3, inspector.MaxRunning);
    }

    [Fact]
    public async Task Cancel_stops_the_batch_quickly()
    {
        var inspector = new SlowInspector();
        var paths = Enumerable.Range(0, 1000).Select(i => $"{i}.pdf").ToList();
        using var cts = new CancellationTokenSource();
        var reported = 0;
        var timer = new System.Diagnostics.Stopwatch();
        await PdfBatch.InspectAllAsync(paths, inspector, (_, _) =>
        {
            if (Interlocked.Increment(ref reported) != 5) return;
            timer.Start(); // only the time after cancelling counts, not how fast this PC starts the work
            cts.Cancel(); // like choosing another folder while reading
        }, cts.Token);
        Assert.True(timer.ElapsedMilliseconds < 2000, $"took {timer.ElapsedMilliseconds} ms");
        Assert.InRange(reported, 5, 7); // at most the files already being read finish
        Assert.True(inspector.Calls < 1000);
    }
}
