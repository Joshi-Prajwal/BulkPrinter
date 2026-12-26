using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

public class FileKindTests
{
    [Theory]
    [InlineData("a.pdf", FileKind.Pdf)]
    [InlineData("A.PDF", FileKind.Pdf)]
    [InlineData("photo.JPG", FileKind.Picture)]
    [InlineData("photo.jpeg", FileKind.Picture)]
    [InlineData("scan.tif", FileKind.Picture)]
    [InlineData("scan.TIFF", FileKind.Picture)]
    [InlineData("x.png", FileKind.Picture)]
    [InlineData("x.bmp", FileKind.Picture)]
    [InlineData("x.gif", FileKind.Picture)]
    [InlineData("letter.doc", FileKind.Office)]
    [InlineData("letter.DOCX", FileKind.Office)]
    [InlineData("sums.xls", FileKind.Office)]
    [InlineData("sums.xlsx", FileKind.Office)]
    [InlineData("talk.ppt", FileKind.Office)]
    [InlineData("talk.pptx", FileKind.Office)]
    public void Kinds_come_from_the_extension(string name, FileKind kind) => Assert.Equal(kind, FileKinds.Of(name));

    [Theory]
    [InlineData("photo.heic")]
    [InlineData("photo.webp")]
    [InlineData("photo.cr2")]
    [InlineData("photo.nef")]
    [InlineData("macro.docm")]
    [InlineData("notes.txt")]
    [InlineData("noext")]
    public void Unsupported_files_are_not_a_kind(string name) => Assert.Null(FileKinds.Of(name));

    [Fact]
    public void Tick_boxes_decide_what_is_included_and_pdf_is_always_in()
    {
        Assert.True(FileKinds.Includes(FileTypes.PdfOnly, "a.pdf"));
        Assert.False(FileKinds.Includes(FileTypes.PdfOnly, "a.jpg"));
        Assert.False(FileKinds.Includes(FileTypes.PdfOnly, "a.docx"));
        Assert.True(FileKinds.Includes(new FileTypes(true, false), "a.jpg"));
        Assert.False(FileKinds.Includes(new FileTypes(true, false), "a.docx"));
        Assert.True(FileKinds.Includes(new FileTypes(false, true), "a.pptx"));
        Assert.False(FileKinds.Includes(new FileTypes(true, true), "a.heic"));
    }

    [Fact]
    public void Office_program_names_and_messages()
    {
        Assert.Equal(OfficeApp.Word, FileKinds.AppFor("x.DOC"));
        Assert.Equal(OfficeApp.Excel, FileKinds.AppFor("x.xlsx"));
        Assert.Equal(OfficeApp.PowerPoint, FileKinds.AppFor("x.ppt"));
        Assert.Null(FileKinds.AppFor("x.pdf"));
        Assert.Equal("Word and Excel", FileKinds.Names([OfficeApp.Excel, OfficeApp.Word]));
        Assert.Equal("Word, Excel and PowerPoint", FileKinds.Names([OfficeApp.PowerPoint, OfficeApp.Word, OfficeApp.Excel]));
        Assert.Equal("Word is open. Close Word, then press Print.", RunMessages.OfficeOpenBeforePrint([OfficeApp.Word]));
        Assert.Equal("Word and PowerPoint are open. Close them, then press Print.", RunMessages.OfficeOpenBeforePrint([OfficeApp.PowerPoint, OfficeApp.Word]));
        Assert.Equal("Excel is open. Close Excel, then press Continue.", RunMessages.OfficeOpen(OfficeApp.Excel));
    }
}

public sealed class MixedFolderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "mixed-" + Guid.NewGuid().ToString("N")[..8]);

    public MixedFolderTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        foreach (var f in (string[])["file 10.pdf", "file 2.jpg", "file 1.docx", "File 3.PNG", "file 11.xlsx", "photo.heic", "photo.webp",
                                     "raw.cr2", "~$file 1.docx", "notes.txt", "sub/inner 1.tif"])
            File.WriteAllText(Path.Combine(_dir, f), "x");
        var hidden = Path.Combine(_dir, "hidden.jpg");
        File.WriteAllText(hidden, "x");
        File.SetAttributes(hidden, FileAttributes.Hidden);
    }

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_dir, true);
    }

    private List<string> Names(FileTypes types, bool sub = false) =>
        JobList.Sort(FolderScanner.Find(_dir, sub, default, types).Files.Select(f => new PrintJobItem(f.Path, f.RelativeName, f.LastWriteTime)),
            SortOrder.Name).Select(i => i.Name).ToList();

    [Fact]
    public void Unticked_boxes_list_pdfs_only() => Assert.Equal(["file 10.pdf"], Names(FileTypes.PdfOnly));

    [Fact]
    public void Pictures_and_office_files_list_in_one_natural_order_without_lock_hidden_or_unsupported_files()
    {
        Assert.Equal(["file 1.docx", "file 2.jpg", "File 3.PNG", "file 10.pdf", "file 11.xlsx"], Names(new FileTypes(true, true)));
        Assert.Equal(["file 2.jpg", "File 3.PNG", "file 10.pdf"], Names(new FileTypes(true, false)));
        Assert.Equal(["file 1.docx", "file 10.pdf", "file 11.xlsx"], Names(new FileTypes(false, true)));
        Assert.Contains(Path.Combine("sub", "inner 1.tif"), Names(new FileTypes(true, false), sub: true));
    }

    [Fact]
    public void Scan_can_be_cancelled_with_types()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => FolderScanner.Find(_dir, true, cts.Token, new FileTypes(true, true)));
    }
}

public class ListColumnTests
{
    [Fact]
    public void A_picture_shows_its_frames_and_the_word_picture_and_adds_no_paper_size()
    {
        var item = new PrintJobItem(@"C:\p\fax.tif", "fax.tif", DateTime.Now);
        item.Apply(new PdfInfo(3, [], PdfProblem.None));
        Assert.Equal(FileKind.Picture, item.Kind);
        Assert.Equal(3, item.Pages);
        Assert.Equal("3", item.PagesText);
        Assert.Equal("Picture", item.Paper);
        Assert.Empty(item.PaperLabels);
        Assert.Empty(item.PageSizes); // no paper pre-check: pictures print on the printer's own paper
        Assert.Equal(JobStatus.Waiting, item.Status);
    }

    [Fact]
    public void An_office_file_shows_a_question_mark_until_office_made_its_pdf()
    {
        var item = new PrintJobItem(@"C:\p\letter.docx", "letter.docx", DateTime.Now);
        item.Apply(new PdfInfo(0, [], PdfProblem.None));
        Assert.Equal(FileKind.Office, item.Kind);
        Assert.True(item.PagesUnknown);
        Assert.Null(item.Pages);
        Assert.Equal("?", item.PagesText);
        Assert.Equal("Set when printing", item.Paper);
        Assert.Equal(JobStatus.Waiting, item.Status);
        Assert.Contains("pages known when printing", item.AccessibleText);

        item.Apply(new PdfInfo(4, Enumerable.Repeat(new PageSize(210, 297), 4).ToList(), PdfProblem.None));
        Assert.False(item.PagesUnknown);
        Assert.Equal(4, item.Pages);
        Assert.Equal("A4", item.Paper);
    }

    [Fact]
    public void A_too_large_picture_cannot_be_ticked_and_says_why()
    {
        var item = new PrintJobItem(@"C:\p\huge.png", "huge.png", DateTime.Now);
        item.Apply(PdfInfo.Failed(PdfProblem.TooLarge));
        Assert.Equal(JobStatus.CannotOpen, item.Status);
        Assert.False(item.IsTicked);
        Assert.Equal("This picture is too large to print.", item.ErrorText);
    }

    [Fact]
    public void Totals_say_how_many_office_files_have_unknown_pages()
    {
        var items = new List<PrintJobItem>();
        for (var i = 0; i < 40; i++)
        {
            var o = new PrintJobItem($@"C:\p\o{i}.docx", $"o{i}.docx", DateTime.Now);
            o.Apply(new PdfInfo(0, [], PdfProblem.None));
            items.Add(o);
        }
        var pdf = new PrintJobItem(@"C:\p\a.pdf", "a.pdf", DateTime.Now);
        pdf.Apply(new PdfInfo(5, Enumerable.Repeat(new PageSize(210, 297), 5).ToList(), PdfProblem.None));
        items.Add(pdf);
        var totals = JobList.Totals(items);
        Assert.Equal(40, totals.UnknownPages);
        Assert.Equal(5, totals.PagesTicked);
        Assert.EndsWith("40 Office files: pages known when printing", totals.Describe());
        items[0].IsTicked = false;
        Assert.Contains("39 Office files: pages known when printing", JobList.Totals(items).Describe());
        Assert.DoesNotContain("Office", JobList.Totals([pdf]).Describe()); // unchanged for PDFs only
    }

    [Fact]
    public void Picture_placement_enlarges_only_when_asked_and_pdf_placement_still_only_shrinks()
    {
        var sheet = new DeviceSheet(2480, 3508, 50, 50, 2380, 3408, 300, 300); // A4 at 300 dpi, 50 px margins
        var small = new PageSize(40, 30);
        var pdf = PagePlacement.Place(small, sheet, ScalingMode.FitToPrintableArea);
        Assert.Equal(1.0, pdf.Scale, 3);
        var picture = PagePlacement.Place(small, sheet, ScalingMode.FitToPrintableArea, enlarge: true);
        Assert.True(picture.Scale > 4);
        Assert.InRange(picture.Width, 2370, 2381); // fills the printable width
        Assert.InRange(picture.X + picture.Width / 2, 1188, 1192); // centred
    }
}

public sealed class OfficeRunnerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "office-" + Guid.NewGuid().ToString("N")[..8]);
    private string Convert => Path.Combine(_dir, "convert");

    public OfficeRunnerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static List<PrintJobItem> Mixed(params string[] names) => names.Select(n =>
    {
        var item = new PrintJobItem($@"C:\test\{n}", n, new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Local), 1000);
        item.Apply(FileKinds.Of(n) == FileKind.Office ? new PdfInfo(0, [], PdfProblem.None) : new PdfInfo(1, [new PageSize(210, 297)], PdfProblem.None));
        return item;
    }).ToList();

    private JobRunner Runner(IPrintEngine engine, IOfficeConverter? office, IRunJournal? journal = null,
        Func<string, CancellationToken, Task<PdfInfo>>? inspect = null, IPrinterQueueGate? gate = null) =>
        new(engine, new JobRunnerOptions
        {
            Stat = T.Unchanged, Delay = (_, _) => Task.CompletedTask, Office = office, ConvertFolder = Convert, Journal = journal,
            Inspect = inspect ?? ((_, _) => Task.FromResult(new PdfInfo(3, Enumerable.Repeat(new PageSize(210, 297), 3).ToList(), PdfProblem.None))),
            Gate = gate ?? OpenQueueGate.Instance,
        });

    [Fact]
    public async Task An_office_file_is_prepared_then_printed_from_a_temporary_pdf_that_is_deleted_after()
    {
        var office = new FakeOfficeConverter { Delay = TimeSpan.FromMilliseconds(150) };
        string? detailSeen = null;
        var items = Mixed("a.pdf", "letter.docx", "c.pdf");
        items[1].PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PrintJobItem.Detail) && items[1].Detail is { } d) detailSeen = d; };
        var printedTemp = new List<bool>();
        var engine = new ScriptEngine
        {
            Handler = (_, r, _) => { printedTemp.Add(File.Exists(r.FilePath)); return Task.FromResult(ScriptEngine.Sent(r)); },
        };
        var summary = await Runner(engine, office).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();

        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(@"C:\test\letter.docx", Assert.Single(office.Calls).Source);
        var request = engine.Calls[1];
        Assert.StartsWith(Convert, request.FilePath);
        Assert.EndsWith(".pdf", request.FilePath);
        Assert.Equal("letter.docx", request.DocumentName); // the queue shows the real name
        Assert.Equal(MissingPaperAction.FitToDefaultPaper, request.WhenPaperMissing);
        Assert.Null(engine.Calls[0].DocumentName);
        Assert.Equal(MissingPaperAction.Fail, engine.Calls[0].WhenPaperMissing); // PDFs unchanged
        Assert.True(printedTemp[1]);
        Assert.False(File.Exists(request.FilePath)); // deleted after the file finished
        Assert.Empty(Directory.GetFiles(Convert));
        Assert.Equal("Preparing...", detailSeen);
        Assert.Null(items[1].Detail);
        Assert.Equal(3, items[1].Pages); // from the converted PDF
        Assert.Equal("A4", items[1].Paper);
        Assert.All(items, i => Assert.Equal(JobStatus.Sent, i.Status));
        Assert.Equal(1, office.SessionsEnded); // our Office is quit when the run ends
    }

    [Theory]
    [InlineData(ConvertOutcome.NeedsPassword, JobStatus.NeedsPassword, "This file needs a password, so it cannot be printed.")]
    [InlineData(ConvertOutcome.CannotOpen, JobStatus.CannotOpen, "Office could not open this file.")]
    [InlineData(ConvertOutcome.TimedOut, JobStatus.Failed, "Office took too long")]
    [InlineData(ConvertOutcome.Failed, JobStatus.Failed, "Office could not prepare this file")]
    [InlineData(ConvertOutcome.NoOffice, JobStatus.Failed, "needs Microsoft Office")]
    public async Task Office_problems_are_shown_on_the_file_and_the_run_goes_on(ConvertOutcome outcome, JobStatus status, string words)
    {
        var office = new FakeOfficeConverter().Then(new ConvertResult(outcome));
        var items = Mixed("bad.docx", "b.pdf");
        var engine = new ScriptEngine();
        var summary = await Runner(engine, office).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();

        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(status, items[0].Status);
        Assert.Contains(words, items[0].ErrorText);
        Assert.DoesNotContain("Exception", items[0].ErrorText);
        Assert.Equal(["b.pdf"], engine.Names); // nothing of the bad file was sent
        Assert.Equal(JobStatus.Sent, items[1].Status);
        Assert.Empty(Directory.GetFiles(Convert));
    }

    [Fact]
    public async Task A_converter_that_crashes_fails_only_that_file()
    {
        var items = Mixed("a.docx", "b.pdf");
        var engine = new ScriptEngine();
        var summary = await Runner(engine, new ThrowingConverter()).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();
        Assert.Equal(RunEnd.Completed, summary.End);
        Assert.Equal(JobStatus.Failed, items[0].Status);
        Assert.Equal(["b.pdf"], engine.Names);
    }

    [Fact]
    public async Task Without_office_an_office_file_fails_with_a_plain_reason()
    {
        var items = Mixed("a.xlsx");
        await Runner(new ScriptEngine(), office: null).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();
        Assert.Equal(JobStatus.Failed, items[0].Status);
        Assert.Equal(PrintMessages.For(PrintErrorCode.NoOffice), items[0].ErrorText);
    }

    [Fact]
    public async Task Word_opened_during_the_run_pauses_it_and_continue_prepares_the_file_again()
    {
        var office = new FakeOfficeConverter().Then(new ConvertResult(ConvertOutcome.OfficeOpen, OfficeApp.Word));
        var items = Mixed("a.docx", "b.pdf");
        var engine = new ScriptEngine();
        var runner = Runner(engine, office);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await T.Until(() => runner.State == RunState.Paused, "paused");
        Assert.Equal(PauseReason.OfficeOpen, runner.PauseReason);
        Assert.Equal("Word is open. Close Word, then press Continue.", runner.PauseMessage);
        Assert.Equal(JobStatus.Waiting, items[0].Status);
        Assert.Empty(engine.Calls);
        runner.Resume();
        await run.Within();
        Assert.Equal(2, office.Calls.Count);
        Assert.Equal(JobStatus.Sent, items[0].Status);
    }

    [Fact]
    public async Task Stop_now_while_office_prepares_the_file_leaves_it_waiting_and_sends_nothing()
    {
        var office = new FakeOfficeConverter { Delay = TimeSpan.FromSeconds(30) };
        var started = office.Started.Task;
        var items = Mixed("slow.pptx", "b.pdf");
        var engine = new ScriptEngine();
        var runner = Runner(engine, office);
        var run = runner.RunAsync(RunPlan.FromTicked(items, T.Settings));
        await started.WaitAsync(TimeSpan.FromSeconds(10));
        runner.StopNow();
        var summary = await run.Within();
        Assert.Equal(RunEnd.Stopped, summary.End);
        Assert.Equal(JobStatus.Waiting, items[0].Status);
        Assert.True(items[0].IsTicked);
        Assert.Empty(engine.Calls);
        Assert.Empty(Directory.GetFiles(Convert));
        Assert.Equal(1, office.SessionsEnded);
    }

    [Fact]
    public async Task Journal_has_starting_before_office_and_printing_right_before_the_engine()
    {
        var path = Path.Combine(_dir, "journal.jsonl");
        using var journal = new FileRunJournal(path);
        var items = Mixed("a.pdf", "b.docx");
        await Runner(new ScriptEngine(), new FakeOfficeConverter(), journal).RunAsync(RunPlan.FromTicked(items, T.Settings)).Within();
        var types = FileRunJournal.Read(journal.LastPath).Select(l => l.Type + (l.Index is { } i ? i.ToString() : "")).ToList();
        Assert.Equal(["RunStarted", "ItemStarting0", "ItemPrinting0", "ItemResult0", "QueueResult0",
                      "ItemStarting1", "ItemPrinting1", "ItemResult1", "QueueResult1", "RunFinished"], types);
    }

    [Fact]
    public async Task A_crash_while_office_prepares_the_file_recovers_it_as_waiting_not_check_the_printer()
    {
        var path = Path.Combine(_dir, "journal.jsonl");
        var journal = new FileRunJournal(path);
        var office = new FakeOfficeConverter { Delay = TimeSpan.FromSeconds(30) };
        var started = office.Started.Task;
        var items = Mixed("a.pdf", "b.docx", "c.pdf");
        using var cts = new CancellationTokenSource();
        var run = Runner(new ScriptEngine(), office, journal).RunAsync(RunPlan.FromTicked(items, T.Settings), null, cts.Token);
        await started.WaitAsync(TimeSpan.FromSeconds(10));

        // "Crash": the journal as it is on disk right now, while Office prepares b.docx.
        var crashed = Path.Combine(_dir, "crashed.jsonl");
        File.Copy(path, crashed);
        var report = new RecoveryService(crashed).Inspect();
        cts.Cancel();
        await run.Within();
        journal.Dispose();

        Assert.NotNull(report);
        Assert.Equal([RecoveredStatus.Sent, RecoveredStatus.Waiting, RecoveredStatus.Waiting], report.Files.Select(f => f.Status));
        Assert.Equal(0, report.NeedsChecking);
        Assert.Equal("FolderToPaper closed while printing. 1 file was printed or sent. 2 files are waiting.", report.Message);
        Assert.Equal(["b.docx", "c.pdf"], report.ResumePlan().Items.Select(i => i.Name));
    }

    [Fact]
    public void Item_printing_without_a_result_is_check_the_printer_and_old_journals_keep_their_meaning()
    {
        var path = Path.Combine(_dir, "j.jsonl");
        void Write(int? format, params string[] lines)
        {
            File.Delete(path);
            using var j = new FileRunJournal(path);
            j.Append(new JournalLine
            {
                Type = JournalTypes.RunStarted, RunId = "r", Format = format, Settings = T.Settings, Time = DateTime.UtcNow,
                Items = [new JournalItem(0, @"C:\a.docx", "a.docx", 1, default, 0), new JournalItem(1, @"C:\b.pdf", "b.pdf", 1, default, 1)],
            });
            foreach (var l in lines)
            {
                var parts = l.Split(' ');
                j.Append(new JournalLine { Type = parts[0], Index = int.Parse(parts[1]), Time = DateTime.UtcNow });
            }
        }
        RecoveredStatus Status(int index) => new RecoveryService(path).Inspect()!.Files.Single(f => f.File.Index == index).Status;

        Write(2, "ItemStarting 0");
        Assert.Equal(RecoveredStatus.Waiting, Status(0));
        Write(2, "ItemStarting 0", "ItemPrinting 0");
        Assert.Equal(RecoveredStatus.Unknown, Status(0));
        Write(null, "ItemStarting 0"); // a journal from before step 08: the engine may have been called
        Assert.Equal(RecoveredStatus.Unknown, Status(0));
    }

    [Fact]
    public void Stale_temporary_pdfs_are_removed_and_nothing_else()
    {
        Directory.CreateDirectory(Convert);
        File.WriteAllText(Path.Combine(Convert, "bp-0123456789abcdef.pdf"), "x");
        File.WriteAllText(Path.Combine(Convert, "bp-fedcba.pdf"), "x");
        File.WriteAllText(Path.Combine(Convert, "keep-me.txt"), "x");
        Assert.Equal(2, OfficeTemp.CleanStale(Convert));
        Assert.Equal(["keep-me.txt"], Directory.GetFiles(Convert).Select(Path.GetFileName));
        Assert.Equal(0, OfficeTemp.CleanStale(Path.Combine(_dir, "missing")));
    }

    [Fact]
    public void Report_has_a_type_column_for_every_kind()
    {
        var items = Mixed("a.pdf", "b.jpg", "c.docx");
        var plan = RunPlan.FromTicked(items, T.Settings);
        var data = RunReportData.From(plan, RunSummary.From(plan, DateTime.UtcNow, DateTime.UtcNow, RunEnd.Completed));
        Assert.Equal(["PDF", "Picture", "Office"], data.Rows.Select(r => r.Type));
        var csv = RunReportWriter.Csv(data);
        Assert.Contains("Number,File name,Type,Folder,", csv);
        Assert.Contains("2,b.jpg,Picture,C:\\test,1,Picture,Waiting,", csv);
        Assert.Contains("3,c.docx,Office,C:\\test,,Set when printing,Waiting,", csv);
        var html = RunReportWriter.Html(data);
        Assert.Contains("<th>Type</th>", html);
        Assert.Contains("<td>Office</td>", html);
    }

    private sealed class ThrowingConverter : IOfficeConverter
    {
        public bool IsInstalled => true;
        public IReadOnlyList<OfficeApp> OpenByUser() => [];
        public Task<ConvertResult> ConvertAsync(string sourcePath, string targetPdf, CancellationToken ct) => throw new InvalidOperationException("boom");
        public void EndSession() { }
    }
}

public sealed class HaltTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "halt-" + Guid.NewGuid().ToString("N")[..8]);
    public HaltTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public async Task A_crash_halts_the_run_at_once_and_recovery_never_prints_a_sent_file_again()
    {
        var path = Path.Combine(_dir, "journal.jsonl");
        var journal = new FileRunJournal(path);
        JobRunner? runner = null;
        var engine = new ScriptEngine
        {
            Handler = (n, r, _) =>
            {
                if (n == 1) runner!.Halt(); // the app is crashing while the 2nd file is in the engine
                return Task.FromResult(ScriptEngine.Sent(r));
            },
        };
        runner = new JobRunner(engine, new JobRunnerOptions { Stat = T.Unchanged, Journal = journal });
        var summary = await runner.RunAsync(RunPlan.FromTicked(T.Items(5), T.Settings)).Within();
        journal.Dispose();

        Assert.Equal(RunEnd.Interrupted, summary.End);
        Assert.Equal(2, engine.Calls.Count); // nothing started after the halt
        Assert.True(File.Exists(path)); // left for recovery, not archived
        var lines = FileRunJournal.Read(path);
        Assert.DoesNotContain(lines, l => l.Type == JournalTypes.RunFinished);
        var report = new RecoveryService(path).Inspect()!;
        Assert.Equal([RecoveredStatus.Sent, RecoveredStatus.Unknown, RecoveredStatus.Waiting, RecoveredStatus.Waiting, RecoveredStatus.Waiting],
            report.Files.Select(f => f.Status));
        Assert.Equal(["file-3.pdf", "file-4.pdf", "file-5.pdf"], report.ResumePlan().Items.Select(i => i.Name));
    }
}
