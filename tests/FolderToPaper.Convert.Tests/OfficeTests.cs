using System.Diagnostics;
using System.Runtime.InteropServices;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Tools;

namespace FolderToPaper.Convert.Tests;

/// <summary>Pretend Office installs and processes: nothing here ever starts Office.</summary>
internal sealed class FakeProcesses : IOfficeProcesses
{
    public HashSet<OfficeApp> Installed { get; } = [OfficeApp.Word, OfficeApp.Excel, OfficeApp.PowerPoint];
    public Dictionary<OfficeApp, List<int>> Running { get; } = [];
    public bool IsInstalled(OfficeApp app) => Installed.Contains(app);
    IReadOnlyList<int> IOfficeProcesses.Running(OfficeApp app) => Running.TryGetValue(app, out var l) ? l : [];
}

public sealed class OfficeRulesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "officerules-" + Guid.NewGuid().ToString("N")[..8]);

    public OfficeRulesTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => PrintCommands.TryDelete(_dir);

    private string F(string name) => Path.Combine(_dir, name);

    [Fact]
    public async Task An_office_program_the_user_has_open_is_never_used()
    {
        var processes = new FakeProcesses();
        processes.Running[OfficeApp.Word] = [4242];
        using var converter = new OfficeConverter(processes: processes);
        File.WriteAllText(F("a.docx"), "x");
        Assert.Equal([OfficeApp.Word], converter.OpenByUser());
        var r = await converter.ConvertAsync(F("a.docx"), F("a.pdf"), default);
        Assert.Equal(new ConvertResult(ConvertOutcome.OfficeOpen, OfficeApp.Word), r);
        Assert.Empty(converter.OurProcesses());
        Assert.False(File.Exists(F("a.pdf")));
    }

    [Fact]
    public async Task A_missing_office_program_gives_no_office_and_installed_means_any_of_the_three()
    {
        var processes = new FakeProcesses();
        processes.Installed.Remove(OfficeApp.PowerPoint);
        using var converter = new OfficeConverter(processes: processes);
        File.WriteAllText(F("talk.pptx"), "x");
        Assert.True(converter.IsInstalled);
        Assert.Equal(ConvertOutcome.NoOffice, (await converter.ConvertAsync(F("talk.pptx"), F("t.pdf"), default)).Outcome);
        processes.Installed.Clear();
        Assert.False(converter.IsInstalled);
    }

    [Fact]
    public async Task Not_an_office_file_and_cancelled_before_start_send_nothing_to_office()
    {
        using var converter = new OfficeConverter(processes: new FakeProcesses());
        Assert.Equal(ConvertOutcome.Failed, (await converter.ConvertAsync(F("a.pdf"), F("b.pdf"), default)).Outcome);
        File.WriteAllText(F("c.xlsx"), "x");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Equal(ConvertOutcome.Cancelled, (await converter.ConvertAsync(F("c.xlsx"), F("c.pdf"), cts.Token)).Outcome);
        Assert.Empty(converter.OurProcesses());
    }

    [Fact]
    public async Task A_password_protected_package_is_found_without_office()
    {
        // An encrypted .docx is an OLE compound file with an EncryptionInfo stream (not a ZIP).
        var bytes = new byte[4096];
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(bytes, 0);
        System.Text.Encoding.Unicode.GetBytes("EncryptionInfo").CopyTo(bytes, 1200);
        File.WriteAllBytes(F("locked.docx"), bytes);
        OfficeFixtures.Docx(F("open.docx"), 1);
        File.WriteAllBytes(F("old.doc"), bytes); // old formats are compound files anyway: Office's own error tells

        Assert.True(OfficeFiles.IsEncryptedPackage(F("locked.docx")));
        Assert.False(OfficeFiles.IsEncryptedPackage(F("open.docx")));
        Assert.False(OfficeFiles.IsEncryptedPackage(F("old.doc")));
        using var converter = new OfficeConverter(processes: new FakeProcesses());
        Assert.Equal(ConvertOutcome.NeedsPassword, (await converter.ConvertAsync(F("locked.docx"), F("l.pdf"), default)).Outcome);
    }

    [Fact]
    public void Office_errors_are_turned_into_plain_outcomes()
    {
        Assert.Equal(ConvertOutcome.NeedsPassword, OfficeFiles.Classify(new COMException("The password is incorrect. Word cannot open the document."), "open"));
        Assert.Equal(ConvertOutcome.CannotOpen, OfficeFiles.Classify(new COMException("The file appears to be corrupted."), "open"));
        Assert.Equal(ConvertOutcome.Failed, OfficeFiles.Classify(new COMException("The export failed."), "save"));
    }

    [Fact]
    public void OpenXml_fixtures_are_valid_packages()
    {
        OfficeFixtures.MakeBasic(_dir);
        foreach (var name in (string[])["letter.docx", "figures.xlsx", "slides.pptx"])
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(F(name));
            Assert.Contains(zip.Entries, e => e.FullName == "[Content_Types].xml");
        }
    }
}

/// <summary>
/// Real Microsoft Office. Runs only with FOLDERTOPAPER_OFFICE_TESTS=1 (tools\run-tests.ps1 -Office), only when Office is
/// installed and none of Word, Excel and PowerPoint is open (the tests must never touch the user's Office).
/// </summary>
public sealed class OfficeFactAttribute : FactAttribute
{
    public OfficeFactAttribute()
    {
        var processes = new WindowsOfficeProcesses();
        if (Environment.GetEnvironmentVariable("FOLDERTOPAPER_OFFICE_TESTS") != "1")
            Skip = "Office test: run tools\\run-tests.ps1 -Office on a PC with Microsoft Office.";
        else if (!Enum.GetValues<OfficeApp>().All(processes.IsInstalled))
            Skip = "Word, Excel and PowerPoint are not all installed on this PC.";
        else if (Enum.GetValues<OfficeApp>().Any(a => processes.Running(a).Count > 0))
            Skip = "Word, Excel or PowerPoint is open; close them to run the Office tests.";
    }
}

public sealed class OfficeFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FolderToPaper.Tests", "office-" + Guid.NewGuid().ToString("N")[..8]);

    public OfficeFolder()
    {
        if (Environment.GetEnvironmentVariable("FOLDERTOPAPER_OFFICE_TESTS") != "1"
            || Enum.GetValues<OfficeApp>().Any(a => new WindowsOfficeProcesses().Running(a).Count > 0))
            return; // the tests skip themselves
        var t = new Thread(() => OfficeFixtures.MakeWithOffice(Path));
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
    }

    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => PrintCommands.TryDelete(Path);
}

[Trait("Category", "Office")]
[Collection("office")]
public class RealOfficeTests : IClassFixture<OfficeFolder>
{
    private readonly OfficeFolder _fx;
    public RealOfficeTests(OfficeFolder fx) => _fx = fx;

    private static int OfficeProcessCount() => Enum.GetValues<OfficeApp>().Sum(a => new WindowsOfficeProcesses().Running(a).Count);

    private static async Task AssertNoOfficeLeftAsync()
    {
        // Office can take several seconds to go after Quit (seen: more than 10 s for Word).
        var timer = Stopwatch.StartNew();
        while (OfficeProcessCount() > 0 && timer.Elapsed < TimeSpan.FromSeconds(30))
            await Task.Delay(250);
        Assert.Equal(0, OfficeProcessCount());
    }

    /// <summary>A test's own Office process (never the user's: the tests do not run while Office is open).</summary>
    private static void EndTestProcess(int pid, TimeSpan wait)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (!p.WaitForExit(wait)) p.Kill();
        }
        catch (ArgumentException) { }
    }

    private static int Pages(string pdf)
    {
        using var doc = PdfFile.Open(pdf, out _);
        return doc?.PageCount ?? -1;
    }

    [OfficeFact]
    public async Task Every_kind_converts_and_bad_files_give_plain_outcomes()
    {
        using (var converter = new OfficeConverter())
        {
            foreach (var (name, outcome, pages) in new[]
                     {
                         ("letter.docx", ConvertOutcome.Converted, 3), ("figures.xlsx", ConvertOutcome.Converted, 2), ("slides.pptx", ConvertOutcome.Converted, 4),
                         ("letter.doc", ConvertOutcome.Converted, 3), ("figures.xls", ConvertOutcome.Converted, 2), ("slides.ppt", ConvertOutcome.Converted, 4),
                         ("password.docx", ConvertOutcome.NeedsPassword, 0), ("password.xlsx", ConvertOutcome.NeedsPassword, 0),
                         ("password.pptx", ConvertOutcome.NeedsPassword, 0), ("password.doc", ConvertOutcome.NeedsPassword, 0),
                         ("corrupt.docx", ConvertOutcome.CannotOpen, 0), ("not-really.xlsx", ConvertOutcome.CannotOpen, 0),
                     })
            {
                var target = _fx.File(name + ".pdf");
                var r = await converter.ConvertAsync(_fx.File(name), target, default).WaitAsync(TimeSpan.FromSeconds(150));
                Assert.True(outcome == r.Outcome, $"{name}: {r.Outcome}");
                if (pages > 0) Assert.Equal(pages, Pages(target));
                else Assert.False(File.Exists(target));
            }
            converter.EndSession();
            Assert.Empty(converter.OurProcesses());
        }
        await AssertNoOfficeLeftAsync();
        // Read-only and nothing saved: the originals are unchanged.
        Assert.True(File.Exists(_fx.File("letter.docx")));
        Assert.Empty(Directory.GetFiles(_fx.Path, "~$*"));
    }

    [OfficeFact]
    public async Task Twenty_files_in_a_row_time_memory_and_no_office_left()
    {
        var names = Enumerable.Range(0, 20).Select(i => (string[])["letter.docx", "figures.xlsx", "slides.pptx", "letter.doc", "figures.xls", "slides.ppt"])
            .SelectMany(n => n).Take(20).ToList();
        var times = new List<long>();
        var memory = new List<double>();
        using var self = Process.GetCurrentProcess();
        using (var converter = new OfficeConverter())
        {
            for (var i = 0; i < names.Count; i++)
            {
                var target = _fx.File($"row-{i}.pdf");
                var timer = Stopwatch.StartNew();
                var r = await converter.ConvertAsync(_fx.File(names[i]), target, default).WaitAsync(TimeSpan.FromSeconds(150));
                times.Add(timer.ElapsedMilliseconds);
                Assert.Equal(ConvertOutcome.Converted, r.Outcome);
                Assert.True(Pages(target) > 0);
                File.Delete(target);
                self.Refresh();
                memory.Add(self.PrivateMemorySize64 / 1048576.0);
            }
            converter.EndSession();
        }
        await AssertNoOfficeLeftAsync();
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "office-20.txt"),
            $"ms per file: {string.Join(",", times)}; average {times.Average():0}, first {times[0]}, slowest {times.Max()}; " +
            $"our memory MB: first {memory[0]:0}, last {memory[^1]:0}, highest {memory.Max():0}; Office processes left: {OfficeProcessCount()}");
        Assert.True(memory[^1] - memory[0] < 100, $"memory grew from {memory[0]:0} to {memory[^1]:0} MB");
    }

    [OfficeFact]
    public async Task Too_long_ends_only_our_office_and_the_next_file_still_works()
    {
        OfficeFixtures.Docx(_fx.File("long.docx"), 400);
        using var converter = new OfficeConverter();
        Assert.Equal(ConvertOutcome.Converted, (await converter.ConvertAsync(_fx.File("letter.docx"), _fx.File("warm.pdf"), default)).Outcome);
        var word = converter.OurProcesses().Single();
        converter.TimeLimit = TimeSpan.FromMilliseconds(300); // Word is running now; the 400-page file takes longer (warm .docx: 1.3-1.6 s)
        var r = await converter.ConvertAsync(_fx.File("long.docx"), _fx.File("long.pdf"), default).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(ConvertOutcome.TimedOut, r.Outcome);
        Assert.False(File.Exists(_fx.File("long.pdf")));
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(word)); // our Word was ended
        converter.TimeLimit = TimeSpan.FromSeconds(120); // the next file starts a new Word of our own
        Assert.Equal(ConvertOutcome.Converted, (await converter.ConvertAsync(_fx.File("letter.docx"), _fx.File("again.pdf"), default)).Outcome);
        converter.EndSession();
        await AssertNoOfficeLeftAsync();
    }

    [OfficeFact]
    public async Task Stop_now_during_a_conversion_ends_our_office()
    {
        OfficeFixtures.Docx(_fx.File("long2.docx"), 400);
        using var converter = new OfficeConverter();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(2500));
        var r = await converter.ConvertAsync(_fx.File("long2.docx"), _fx.File("long2.pdf"), cts.Token).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(ConvertOutcome.Cancelled, r.Outcome);
        Assert.False(File.Exists(_fx.File("long2.pdf")));
        converter.EndSession();
        await AssertNoOfficeLeftAsync();
    }

    [OfficeFact]
    public async Task A_word_the_user_has_open_is_never_used_and_never_closed()
    {
        // The "user's" Word: started here, outside the converter.
        var started = new TaskCompletionSource<int>();
        var release = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            dynamic word = Activator.CreateInstance(Type.GetTypeFromProgID("Word.Application")!)!;
            started.SetResult(new WindowsOfficeProcesses().Running(OfficeApp.Word).Single());
            release.Task.Wait();
            word.Quit(SaveChanges: 0);
            Marshal.FinalReleaseComObject(word);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var userWord = await started.Task.WaitAsync(TimeSpan.FromSeconds(60));
        try
        {
            using var converter = new OfficeConverter();
            Assert.Equal([OfficeApp.Word], converter.OpenByUser());
            var r = await converter.ConvertAsync(_fx.File("letter.docx"), _fx.File("user.pdf"), default);
            Assert.Equal(ConvertOutcome.OfficeOpen, r.Outcome);
            converter.EndSession();
            using var still = Process.GetProcessById(userWord); // still running
            Assert.False(still.HasExited);
        }
        finally
        {
            release.SetResult();
            thread.Join(TimeSpan.FromSeconds(30));
            EndTestProcess(userWord, TimeSpan.FromSeconds(30)); // so the next test does not see an open Word
        }
        await AssertNoOfficeLeftAsync();
    }

    [OfficeFact]
    public async Task Our_office_ends_when_foldertopaper_is_killed()
    {
        var tool = Path.Combine(AppContext.BaseDirectory, "FolderToPaper.Tools.exe");
        var start = new ProcessStartInfo(tool) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("office-hold");
        start.ArgumentList.Add(_fx.File("letter.docx"));
        start.ArgumentList.Add(_fx.File("held.pdf"));
        using var holder = Process.Start(start)!;
        var word = -1;
        try
        {
            var line = await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(90));
            Assert.StartsWith("Converted pid ", line);
            word = int.Parse(line!["Converted pid ".Length..]);
            Assert.False(Process.GetProcessById(word).HasExited);
            holder.Kill(); // like a crash: no clean-up code runs
            holder.WaitForExit(10_000);
            // The kill-on-close job ends our hidden Word at once; no Quit, no waiting.
            var timer = Stopwatch.StartNew();
            while (OfficeProcessCount() > 0 && timer.Elapsed < TimeSpan.FromSeconds(5))
                await Task.Delay(100);
            Assert.Equal(0, OfficeProcessCount());
        }
        finally
        {
            if (!holder.HasExited) holder.Kill();
            if (word > 0) EndTestProcess(word, TimeSpan.Zero);
        }
    }
}
