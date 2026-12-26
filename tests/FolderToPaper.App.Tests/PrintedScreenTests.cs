using System.IO;
using FolderToPaper.App.ViewModels;
using FolderToPaper.Core;
using FolderToPaper.Printing;

namespace FolderToPaper.App.Tests;

public class PrintedStatusTests
{
    [Fact]
    public void A_file_shows_Sent_while_its_job_is_in_the_queue_then_Printed() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        var leave = new TaskCompletionSource();
        s.Gate = new TestGate(async (r, _, ct) => { if (r.DocumentName == "a.pdf") await leave.Task.WaitAsync(ct); return QueueWaitResult.LeftNormally; });
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Item("a.pdf").Status == JobStatus.Sent, "sent");
        Assert.Equal("Sent", s.Item("a.pdf").StatusText);
        await Ui.Until(() => s.Print.SentCount == 1, "count");
        leave.SetResult();
        await run;
        Assert.Equal(["Printed", "Printed"], s.Files.Items.Select(i => i.StatusText));
        Assert.Equal("Done. 2 files printed.", s.Print.Summary);
        Assert.Equal((2, 0), (s.Print.PrintedCount, s.Print.SentCount));
    });

    [Fact]
    public void A_queue_that_cannot_be_read_leaves_Sent_with_one_note_and_the_summary_says_not_confirmed() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf");
        s.Gate = new TestGate((r, _, _) => Task.FromResult(r.DocumentName == "a.pdf" ? QueueWaitResult.LeftNormally : new QueueWaitResult(QueueWaitKind.CouldNotRead)));
        s.Build();
        await s.ReadyAsync();
        await s.PrintAndWaitAsync();
        Assert.Equal([JobStatus.Printed, JobStatus.Sent, JobStatus.Sent], s.Files.Items.Select(i => i.Status));
        Assert.Equal("Done. 1 file printed, 2 sent (not confirmed).", s.Print.Summary);
        Assert.Equal("FolderToPaper could not confirm the printing. Files show Sent.", s.Print.RunWarning);
    });

    [Fact]
    public void Printed_files_are_added_to_the_printed_index() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf");
        s.Build();
        await s.ReadyAsync();
        await s.PrintAndWaitAsync();
        var item = s.Item("a.pdf");
        Assert.NotNull(new PrintedFilesIndex(s.PrintedFiles.FilePath).PrintedAt(item.Path, item.Size, item.LastWriteTime.ToUniversalTime()));
    });
}

public class ReportButtonTests
{
    [Fact]
    public void After_a_run_the_report_is_saved_and_Open_report_and_Open_reports_folder_work() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        s.Build();
        await s.ReadyAsync();
        await s.PrintAndWaitAsync();
        Assert.True(s.Print.HasReport);
        var report = s.Print.ReportPath!;
        Assert.True(File.Exists(report));
        Assert.True(File.Exists(Path.ChangeExtension(report, ".csv")));
        Assert.StartsWith(s.ReportsFolder, report);
        Assert.True(s.Print.OpenReportCommand.CanExecute(null));
        s.Print.OpenReportCommand.Execute(null);
        s.Print.OpenReportsFolderCommand.Execute(null);
        Assert.Equal([report], s.Shell.Reports);
        Assert.Equal([s.ReportsFolder], s.Shell.Folders);
        Assert.Equal(report, new FileRunHistory(Path.Combine(s.Data, "history.jsonl")).Read().Single().ReportPath);
    });

    [Fact]
    public void A_report_is_saved_after_Stop_too_and_a_report_failure_warns_and_keeps_the_result() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        var hold = new TaskCompletionSource<PrintFileResult>();
        s.Engine.Handler = (n, r, _) => n == 0 ? hold.Task : Task.FromResult(TestEngine.Sent(r));
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Engine.Count == 1, "printing");
        s.Print.StopAfterThisFileCommand.Execute(null);
        hold.SetResult(TestEngine.Sent(s.Engine.Requests[0]));
        await run;
        Assert.True(s.Print.HasReport);
        Assert.Contains("Stopped", File.ReadAllText(Path.ChangeExtension(s.Print.ReportPath!, ".csv")));

        // The reports folder cannot be made (a file is in the way): the run still finishes, one plain warning.
        using var t = new Screen("c.pdf");
        t.Build();
        File.WriteAllText(t.ReportsFolder, "a file, not a folder");
        await t.ReadyAsync();
        await t.PrintAndWaitAsync();
        Assert.Equal("Done. 1 file printed.", t.Print.Summary);
        Assert.False(t.Print.HasReport);
        Assert.False(t.Print.OpenReportCommand.CanExecute(null));
        Assert.Equal(RunMessages.ReportFailed, t.Print.RunWarning);
    });
}

public class HistoryPageTests
{
    [Fact]
    public void Empty_history_says_nothing_printed_yet() => Ui.Run(async () =>
    {
        using var s = new Screen();
        s.Build();
        await s.Vm.OpenHistoryCommand.ExecuteAsync(null);
        Assert.True(s.Vm.IsHistoryPageOpen);
        Assert.False(s.Vm.IsMainVisible);
        Assert.True(s.Vm.History.IsEmpty);
        Assert.Equal("Nothing printed yet.", HistoryViewModel.EmptyText);
        s.Vm.BackCommand.Execute(null);
        Assert.True(s.Vm.IsMainVisible);
    });

    [Fact]
    public void Runs_show_newest_first_with_counts_saved_setting_and_Open_report() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        s.Build();
        s.Presets.Add(FakePrinterCatalog.Canon, "Invoices", PrintChoices.Factory);
        await s.ReadyAsync();
        await s.PrintAndWaitAsync();
        s.Print.CloseSummaryCommand.Execute(null);
        s.Print.SelectedSaved = s.Print.SavedSettings.First(c => c.Name == "Invoices");
        JobList.SelectAll(s.Files.Items);
        await Task.Delay(1100); // a later start time
        await s.PrintAndWaitAsync();

        await s.Vm.OpenHistoryCommand.ExecuteAsync(null);
        var runs = s.Vm.History.Runs;
        Assert.Equal(2, runs.Count);
        Assert.Equal("Saved settings: 'Invoices'", runs[0].SavedSettingText); // newest first
        Assert.Null(runs[1].SavedSettingText);
        Assert.Equal("2 printed", runs[0].CountsText);
        Assert.Equal(FakePrinterCatalog.Canon, runs[0].Printer);
        Assert.True(runs[0].HasReport);
        runs[0].OpenReportCommand.Execute(null);
        Assert.Equal([runs[0].ReportPath!], s.Shell.Reports);

        File.Delete(runs[1].ReportPath!);
        await s.Vm.OpenHistoryCommand.ExecuteAsync(null);
        Assert.False(s.Vm.History.Runs[1].HasReport);
        Assert.Equal("The report file is no longer there.", s.Vm.History.Runs[1].ReportNote);
    });

    [Fact]
    public void Counts_text_covers_every_kind_of_result() =>
        Assert.Equal("10 printed, 1 sent (not confirmed), 2 failed, 1 needs checking, 5 not printed, stopped", HistoryRow.Counts(
            new RunSummary("r", DateTime.UtcNow, DateTime.UtcNow, "P", RunEnd.Stopped, 19,
                new Dictionary<string, int> { ["Printed"] = 10, ["Sent"] = 1, ["Failed"] = 1, ["CannotOpen"] = 1, ["CheckThePrinter"] = 1, ["Waiting"] = 5 }, [], 0)));

    [Fact]
    public void Bad_lines_in_the_history_file_do_not_stop_the_page() => Ui.Run(async () =>
    {
        using var s = new Screen();
        s.Build();
        var path = Path.Combine(s.Data, "history.jsonl");
        var history = new FileRunHistory(path);
        history.Append(new RunSummary("r1", DateTime.UtcNow, DateTime.UtcNow, "P", RunEnd.Completed, 1, new Dictionary<string, int> { ["Printed"] = 1 }, [], 0));
        File.AppendAllText(path, "{{{ garbage\n\u0000\u0001\n");
        await s.Vm.OpenHistoryCommand.ExecuteAsync(null);
        Assert.Single(s.Vm.History.Runs);
        Assert.Equal("No report was saved for this run.", s.Vm.History.Runs[0].ReportNote);
    });
}

public class AlreadyPrintedTests
{
    [Fact]
    public void Listing_a_printed_folder_again_shows_the_notice_and_Untick_them_unticks_only_those() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf");
        s.Build();
        await s.ReadyAsync();
        s.Item("c.pdf").IsTicked = false;
        await s.PrintAndWaitAsync();                         // a and b printed
        await s.Files.LoadFolderAsync(s.Folder);             // the same folder again
        await Ui.Until(() => s.Files.AlreadyPrintedText is not null, "notice");
        Assert.Matches(@"^2 of these files were already printed \(last on \d{1,2} [A-Z][a-z]{2} \d{4}\)\.$", s.Files.AlreadyPrintedText);
        Assert.True(s.Item("a.pdf").PrintedBefore);
        Assert.True(s.Item("a.pdf").ShowPrintedBefore);      // the note shows while Waiting
        Assert.False(s.Item("c.pdf").PrintedBefore);
        Assert.All(s.Files.Items, i => Assert.True(i.IsTicked)); // nothing is unticked by itself
        s.Files.UntickPrintedCommand.Execute(null);
        Assert.Equal([false, false, true], s.Files.Items.Select(i => i.IsTicked));
        s.Item("a.pdf").Status = JobStatus.Printing;
        Assert.False(s.Item("a.pdf").ShowPrintedBefore);    // only while Waiting
    });

    [Fact]
    public void A_file_that_changed_since_does_not_count_and_one_file_reads_naturally() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        s.Build();
        await s.ReadyAsync();
        await s.PrintAndWaitAsync();
        File.SetLastWriteTimeUtc(Path.Combine(s.Folder, "a.pdf"), DateTime.UtcNow.AddMinutes(5)); // touched
        await s.Files.LoadFolderAsync(s.Folder);
        await Ui.Until(() => s.Files.AlreadyPrintedText is not null, "notice");
        Assert.StartsWith("1 of these files was already printed (last on ", s.Files.AlreadyPrintedText);
        Assert.False(s.Item("a.pdf").PrintedBefore);
        Assert.True(s.Item("b.pdf").PrintedBefore);
    });

    [Fact]
    public void A_folder_never_printed_has_no_notice() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf");
        s.Build();
        await s.ReadyAsync();
        await Task.Delay(200);
        Assert.Null(s.Files.AlreadyPrintedText);
    });
}

public class HelpTests
{
    [Fact]
    public void What_do_these_words_mean_lists_every_status_in_plain_words() => Ui.Run(async () =>
    {
        using var s = new Screen();
        s.Build();
        s.Print.ShowHelpCommand.Execute(null);
        var ask = Assert.Single(s.Dialogs.Asked);
        Assert.Equal("What do these words mean?", ask.Title);
        Assert.Equal(["Waiting", "Printing", "Sent", "Printed", "Skipped", "Failed", "Check the printer", "Cannot open this file", "Needs a password"],
            ask.Points.Take(9).Select(p => p[..p.IndexOf(':')]));
        // Step 08: one plain line about pictures and Office files, last.
        Assert.Equal(StatusHelp.FileTypesNote, ask.Points[^1]);
        Assert.Contains("Microsoft Office", ask.Points[^1]);
        Assert.Contains(ask.Points, p => p.StartsWith("Printed: Windows finished sending this file to the printer and the print job left the queue with no error.")
                                         && p.Contains("It does not prove that the paper came out"));
        Assert.Equal(["Close"], ask.Buttons);
        Assert.Equal(["Icon.Waiting", "Icon.Printer", "Icon.Sent", "Icon.Printed", "Icon.Skipped", "Icon.Failed", "Icon.Warning", "Icon.Failed", "Icon.Lock", "Icon.Files"], ask.PointIcons);
        await Task.CompletedTask;
    });
}
