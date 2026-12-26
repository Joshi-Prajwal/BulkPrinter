using System.Text;
using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

/// <summary>Step 10, C: failures injected with fakes or safe real cases. Each must end plainly: no crash, no hang, no loss.</summary>
public sealed class FailureInjectionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "fail-" + Guid.NewGuid().ToString("N")[..8]);
    public FailureInjectionTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string F(string name) => Path.Combine(_dir, name);

    /// <summary>A path that can never be written: its "folder" is a file.</summary>
    private string Unwritable()
    {
        var blocker = F("i-am-a-file");
        File.WriteAllText(blocker, "x");
        return Path.Combine(blocker, "sub");
    }

    [Fact]
    public async Task Temp_folder_not_writable_fails_only_that_office_file_with_a_plain_reason()
    {
        var items = new[] { "a.docx", "b.pdf" }.Select(n =>
        {
            var item = new PrintJobItem($@"C:\t\{n}", n, DateTime.Now, 1);
            item.Apply(n.EndsWith(".docx") ? new PdfInfo(0, [], PdfProblem.None) : new PdfInfo(1, [new PageSize(210, 297)], PdfProblem.None));
            return item;
        }).ToList();
        var engine = new ScriptEngine();
        var summary = await new JobRunner(engine, new JobRunnerOptions
        {
            Stat = T.Unchanged, Office = new FakeOfficeConverter(), ConvertFolder = Unwritable(),
        }).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();
        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(JobStatus.Failed, items[0].Status);
        Assert.Equal(PrintMessages.For(PrintErrorCode.TempNotWritable), items[0].ErrorText);
        Assert.Equal(["b.pdf"], engine.Names);
    }

    [Fact]
    public async Task Data_folder_not_writable_the_run_goes_on_and_says_so_once()
    {
        var bad = Unwritable();
        var journal = new FileRunJournal(Path.Combine(bad, "journal.jsonl"));
        var history = new FileRunHistory(Path.Combine(bad, "history.jsonl"));
        var warnings = new List<string>();
        var runner = new JobRunner(new ScriptEngine(), new JobRunnerOptions { Stat = T.Unchanged, Journal = journal, History = history });
        runner.Warning += (_, w) => warnings.Add(w.Message);
        var items = T.Items(3);
        var summary = await runner.RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();
        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.All(items, i => Assert.Equal(JobStatus.Sent, i.Status));
        Assert.Equal([RunMessages.JournalFailed], warnings); // told once, plainly
    }

    [Fact]
    public void Reports_folder_not_writable_gives_null_and_never_throws()
    {
        var plan = RunPlan.FromTicked(T.Items(2), T.Settings);
        var data = RunReportData.From(plan, RunSummary.From(plan, DateTime.UtcNow, DateTime.UtcNow, RunEnd.Completed));
        Assert.Null(RunReportWriter.Write(data, Unwritable()));
    }

    [Theory]
    [InlineData("empty", "")]
    [InlineData("garbage", "\u0001\u0002\u0003 not json at all")]
    [InlineData("truncated", "{ \"Theme\": \"Dark\", \"Copies\": ")]
    [InlineData("wrong types", "{ \"Theme\": 7, \"Copies\": \"many\", \"IncludeSubfolders\": \"yes\" }")]
    [InlineData("null", "null")]
    [InlineData("array", "[1, 2, 3]")]
    [InlineData("unknown enum", "{ \"Theme\": \"Purple\" }")]
    public void Damaged_settings_json_gives_defaults(string what, string content)
    {
        File.WriteAllText(F("settings.json"), content);
        var settings = new SettingsStore(F("settings.json")).Load();
        Assert.NotNull(settings);
        Assert.Equal(new AppSettings().Theme, settings.Theme);
        Assert.True(what.Length > 0);
    }

    [Fact]
    public void Settings_json_full_of_zero_bytes_or_very_large_gives_defaults()
    {
        File.WriteAllBytes(F("settings.json"), new byte[100_000]);
        Assert.Equal(new AppSettings().Copies, new SettingsStore(F("settings.json")).Load().Copies);
        File.WriteAllText(F("settings.json"), "{\"LastFolder\":\"" + new string('x', 5_000_000) + "\"}");
        Assert.Equal(5_000_000, new SettingsStore(F("settings.json")).Load().LastFolder!.Length); // big but valid: read
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{\"schemaVersion\": 1, \"printers\": 5}")]
    [InlineData("\u0000\u0000\u0000")]
    [InlineData("{\"schemaVersion\": 99, \"printers\": {}}")]
    public void Damaged_presets_json_starts_empty_keeps_a_copy_and_warns(string content)
    {
        File.WriteAllText(F("presets.json"), content);
        var store = new PresetStore(F("presets.json"));
        store.Load();
        Assert.Empty(store.For("Any printer"));
        Assert.False(string.IsNullOrWhiteSpace(store.LoadWarning));
        Assert.NotEmpty(Directory.GetFiles(_dir, "presets.bad-*.json")); // the damaged file is kept, never deleted
    }

    [Theory]
    [InlineData("half a line", "{\"type\":\"RunStarted\",\"runId\":\"r\",")]
    [InlineData("garbage", "\u0001\u0002 binary")]
    [InlineData("no RunStarted", "{\"type\":\"ItemStarting\",\"index\":0}\n{\"type\":\"ItemResult\",\"index\":0,\"outcome\":\"Sent\"}")]
    [InlineData("RunStarted without items", "{\"type\":\"RunStarted\",\"runId\":\"r\"}")]
    [InlineData("index out of range", "{\"type\":\"RunStarted\",\"runId\":\"r\",\"settings\":{\"printerName\":\"P\"},\"items\":[{\"index\":0,\"path\":\"C:\\\\a.pdf\",\"name\":\"a.pdf\",\"size\":1,\"modifiedUtc\":\"2026-01-01T00:00:00Z\",\"pages\":1}]}\n{\"type\":\"ItemResult\",\"index\":99,\"outcome\":\"Sent\"}")]
    [InlineData("empty", "")]
    public void Damaged_journal_never_throws_and_never_invents_a_sent_file(string what, string content)
    {
        File.WriteAllText(F("journal.jsonl"), content, new UTF8Encoding(false));
        var report = new RecoveryService(F("journal.jsonl")).Inspect();
        if (report is not null)
            Assert.All(report.Files, f => Assert.NotEqual(RecoveredStatus.Sent, f.Status)); // nothing claims "sent" that was not
        Assert.True(what.Length > 0);
    }

    [Fact]
    public void Output_names_work_with_a_very_long_unicode_folder_and_spaces()
    {
        var folder = Path.Combine(_dir, string.Join("\\", Enumerable.Repeat("ಕನ್ನಡ फ़ोल्डर 📁 très long", 12)));
        Assert.True(folder.Length > 260);
        Directory.CreateDirectory(folder);
        var names = new PdfOutputNames(folder);
        var first = names.For(@"C:\in\ facture  ٣ .pdf");
        File.WriteAllText(first, "x");
        Assert.True(File.Exists(first));
        Assert.EndsWith(" facture  ٣ .pdf", first); // leading, double and trailing (before .pdf) spaces kept
        var second = names.For(@"C:\other\ facture  ٣ .pdf");
        Assert.EndsWith(" facture  ٣  (2).pdf", second);
    }

    [Fact]
    public void A_locked_output_file_is_never_overwritten_the_next_name_is_used()
    {
        var existing = F("invoice.pdf");
        using var locked = new FileStream(existing, FileMode.Create, FileAccess.Write, FileShare.None);
        var names = new PdfOutputNames(_dir);
        Assert.Equal(F("invoice (2).pdf"), names.For(@"C:\in\invoice.pdf"));
    }

    [Fact]
    public async Task Files_deleted_renamed_or_replaced_while_queued_end_plainly_and_nothing_prints_twice()
    {
        var a = F("a.pdf"); var b = F("b.pdf"); var c = F("c.pdf");
        foreach (var f in new[] { a, b, c }) File.WriteAllText(f, "pdf");
        var items = new[] { a, b, c }.Select(p =>
        {
            var info = new FileInfo(p);
            var item = new PrintJobItem(p, Path.GetFileName(p), info.LastWriteTime, info.Length);
            item.Apply(new PdfInfo(1, [new PageSize(210, 297)], PdfProblem.None));
            return item;
        }).ToList();
        var plan = RunPlan.FromTicked(items, T.Settings);
        File.Delete(a);                         // deleted
        File.Move(b, F("b-renamed.pdf"));       // renamed
        File.WriteAllText(c, "a different pdf with more bytes"); // replaced
        var inspected = new List<string>();
        var engine = new ScriptEngine();
        await new JobRunner(engine, new JobRunnerOptions
        {
            Inspect = (p, _) => { inspected.Add(Path.GetFileName(p)); return Task.FromResult(new PdfInfo(2, [new PageSize(210, 297), new PageSize(210, 297)], PdfProblem.None)); },
        }).RunAsync(plan).Within();
        Assert.Equal([JobStatus.Failed, JobStatus.Failed, JobStatus.Sent], items.Select(i => i.Status));
        Assert.Equal(PrintMessages.For(PrintErrorCode.FileMissing), items[0].ErrorText);
        Assert.Equal(["c.pdf"], inspected); // the replaced file was read again before printing
        Assert.Equal(2, items[2].Pages);
        Assert.Equal(["c.pdf"], engine.Names);
    }

    [Fact]
    public void A_folder_that_disappears_is_a_plain_note_not_a_crash()
    {
        var gone = F("will-go");
        Directory.CreateDirectory(Path.Combine(gone, "sub"));
        File.WriteAllText(Path.Combine(gone, "a.pdf"), "x");
        Directory.Delete(gone, true);
        var result = FolderScanner.Find(gone, includeSubfolders: true);
        Assert.True(result.RootUnreadable);
        Assert.Empty(result.Files);
    }
}
