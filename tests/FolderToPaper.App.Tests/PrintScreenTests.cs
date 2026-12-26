using System.IO;
using FolderToPaper.App.Services;
using FolderToPaper.App.ViewModels;
using FolderToPaper.Core;
using FolderToPaper.Printing;

namespace FolderToPaper.App.Tests;

public class PrintButtonTests
{
    [Fact]
    public void Print_button_names_ticked_files_and_pages_and_is_enabled_only_when_everything_is_ready() => Ui.Run(async () =>
    {
        using var s = new Screen("a-2p.pdf", "b-5p.pdf", "c-1p.pdf");
        s.Build();
        await s.Vm.StartAsync();
        // Last printer unknown: the Windows default is preselected (and named on the confirmation).
        Assert.Equal(FakePrinterCatalog.Canon, s.Print.SelectedPrinter?.Name);
        await Ui.Until(() => !s.Print.IsLoadingCapabilities, "capabilities");
        Assert.False(s.Print.CanPrint);
        Assert.Equal("Choose a folder first.", s.Print.PrintBlockedReason);

        s.Inspector.Delay = TimeSpan.FromMilliseconds(300);
        var load = s.Files.LoadFolderAsync(s.Folder);
        await Ui.Until(() => s.Files.IsBusy && s.Files.Items.Count == 3, "reading");
        s.Print.RefreshPrintButton();
        Assert.Equal("Wait until all files have been read.", s.Print.PrintBlockedReason);
        await load;
        await Ui.Until(() => s.Print.CanPrint, "print enabled");
        Assert.Null(s.Print.PrintBlockedReason);
        Assert.Equal("Print 3 files (8 pages)", s.Print.PrintButtonText);

        s.Item("b-5p.pdf").IsTicked = false;
        await Ui.Until(() => s.Print.PrintButtonText == "Print 2 files (3 pages)", "ticked only");
        JobList.SelectNone(s.Files.Items);
        await Ui.Until(() => !s.Print.CanPrint, "none ticked");
        Assert.Equal("Tick at least one file to print.", s.Print.PrintBlockedReason);

        s.Print.SelectedPrinter = null;
        s.Print.RefreshPrintButton();
        Assert.Equal("Choose a printer first.", s.Print.PrintBlockedReason);
    });

    [Fact]
    public void Print_is_disabled_while_a_run_is_active() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        var hold = new TaskCompletionSource<PrintFileResult>();
        s.Engine.Handler = (_, r, _) => hold.Task;
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Print.IsRunActive, "run active");
        s.Print.RefreshPrintButton();
        Assert.False(s.Print.CanPrint);
        Assert.Equal("Printing is in progress.", s.Print.PrintBlockedReason);
        Assert.True(s.Files.IsLocked); // no other folder, no tick changes, no options while printing
        hold.SetResult(new PrintFileResult { Outcome = PrintOutcome.Sent, DocumentName = "a.pdf" });
        s.Engine.Handler = (_, r, _) => Task.FromResult(TestEngine.Sent(r));
        await run;
        Assert.False(s.Files.IsLocked);
    });

    [Fact]
    public void Confirmation_names_printer_and_options_and_warns_about_missing_paper_and_Cancel_prints_nothing() => Ui.Run(async () =>
    {
        using var s = new Screen("x-a3-2p.pdf", "y-a3-1p.pdf", "z-4p.pdf");
        s.Build();
        await s.ReadyAsync(FakePrinterCatalog.Konica); // A4, Letter, Legal only; black and white; one side
        s.Print.Copies = 2;
        s.Dialogs.Answers.Enqueue(1); // Cancel
        await s.Print.PrintCommand.ExecuteAsync(null);

        var ask = Assert.Single(s.Dialogs.Asked);
        Assert.Equal("Print 3 files (7 pages) on Konica black and white (test), one side, black and white, 2 copies?", ask.Message);
        Assert.Equal(["Print", "Cancel"], ask.Buttons);
        Assert.Equal(0, ask.Default); // Enter = Print
        Assert.Equal(1, ask.Cancel);  // Esc = Cancel
        Assert.Contains("2 files need A3 paper. This printer does not have it. Those 2 files will be marked Failed and skipped.", ask.Points);
        Assert.Equal(0, s.Engine.Count);
        Assert.False(s.Print.IsRunActive);
    });

    [Fact]
    public void Offline_printer_and_one_missing_paper_are_warned_in_plain_words() => Ui.Run(async () =>
    {
        using var s = new Screen("x-a3-2p.pdf", "z-4p.pdf");
        s.Build();
        await s.ReadyAsync(FakePrinterCatalog.Konica);
        var warnings = s.Print.PreCheckWarnings(s.Files.Items.ToList());
        Assert.Equal(["1 file needs A3 paper. This printer does not have it. That file will be marked Failed and skipped."], warnings);

        s.Print.SelectedPrinter = s.Print.Printers.First(p => p.Name == FakePrinterCatalog.NetworkOffline);
        await Ui.Until(() => !s.Print.IsLoadingCapabilities, "capabilities");
        Assert.Equal("This printer is offline. Check that it is on and connected.", s.Print.PrinterStatusText);
        Assert.Contains("The printer shows as offline. Check that it is on and connected before printing.",
            s.Print.PreCheckWarnings(s.Files.Items.ToList()));
        Assert.Contains("Offline", s.Print.SelectedPrinter!.DisplayText);
    });
}

public class OptionTests
{
    [Fact]
    public void Options_follow_what_the_printer_can_do() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf");
        s.Build();
        await s.ReadyAsync(FakePrinterCatalog.Canon, loadFolder: false);
        Assert.True(s.Print.CanLongEdge);
        Assert.True(s.Print.CanShortEdge);
        Assert.True(s.Print.CanColour);
        Assert.Null(s.Print.SidesReason);
        Assert.Equal(999, s.Print.CopiesMax);
        Assert.Null(s.Print.CopiesNote);
        Assert.Equal([PrintViewModel.MatchEachFile, "A4", "A3", "A5", "Letter"], s.Print.PaperChoices);
        s.Print.IsShortEdge = true;
        s.Print.FixedPaper = "A3";

        // A printer without duplex and colour: options are hidden or disabled with the plain reason, and corrected.
        s.Print.SelectedPrinter = s.Print.Printers.First(p => p.Name == FakePrinterCatalog.Konica);
        await Ui.Until(() => !s.Print.IsLoadingCapabilities, "capabilities");
        Assert.False(s.Print.CanBothSides);
        Assert.False(s.Print.CanLongEdge);
        Assert.Equal(OptionRules.NoDuplexReason, s.Print.SidesReason);
        Assert.Equal(DuplexMode.None, s.Print.Duplex);
        Assert.False(s.Print.CanColour);
        Assert.Equal(OptionRules.NoColourReason, s.Print.ColourReason);
        Assert.Equal(ColourMode.BlackAndWhite, s.Print.Colour);
        Assert.Null(s.Print.FixedPaper); // A3 is not in this printer's list: back to "Match each file"
        Assert.Equal(PrintViewModel.MatchEachFile, s.Print.SelectedPaper);
    });

    [Fact]
    public void A_printer_that_cannot_make_copies_gets_a_note_and_copies_stay_within_limits() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf");
        s.Build();
        await s.ReadyAsync(FakePrinterCatalog.Pdf, loadFolder: false); // MaxCopies 1
        Assert.Equal("This printer cannot make copies by itself. FolderToPaper will send the pages again for each copy.", s.Print.CopiesNote);
        Assert.Equal(99, s.Print.CopiesMax);
        s.Print.FewerCopiesCommand.Execute(null);
        Assert.Equal(1, s.Print.Copies);
        s.Print.CopiesText = "500";
        Assert.Equal(99, s.Print.Copies);
        s.Print.CopiesText = "abc";
        Assert.Equal(99, s.Print.Copies);
        s.Print.MoreCopiesCommand.Execute(null);
        Assert.Equal(99, s.Print.Copies);
    });

    [Fact]
    public void Run_settings_carry_every_option_including_page_fit_and_compatibility_mode() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf");
        s.Build();
        await s.ReadyAsync();
        s.Print.Copies = 3;
        s.Print.IsLongEdge = true;
        s.Print.IsBlackAndWhite = true;
        s.Print.SelectedPaper = "A4";
        s.Print.IsActualSize = true;
        s.Print.CompatibilityMode = true;
        await s.PrintAndWaitAsync();
        var r = Assert.Single(s.Engine.Requests);
        Assert.Equal((3, DuplexMode.LongEdge, ColourMode.BlackAndWhite, PaperMode.Fixed, "A4", ScalingMode.ActualSize, RenderMode.Bitmap300),
            (r.Copies, r.Duplex, r.Colour, r.PaperMode, r.FixedPaperName, r.Scaling, r.Render));
        Assert.Equal(FakePrinterCatalog.Canon, r.PrinterName);
        Assert.Null(r.OutputFile); // a real printer: paper, not a file
    });

    [Fact]
    public void Options_are_remembered_per_printer_and_the_last_printer_is_preselected_next_time() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf");
        s.Build();
        await s.ReadyAsync(FakePrinterCatalog.Konica, loadFolder: false);
        s.Print.Copies = 4;
        s.Print.IsActualSize = true;
        s.Print.CompatibilityMode = true;
        s.Vm.SelectedTextSizeIndex = 2;

        // Another printer has its own options (none yet: factory defaults).
        s.Print.SelectedPrinter = s.Print.Printers.First(p => p.Name == FakePrinterCatalog.Canon);
        await Ui.Until(() => !s.Print.IsLoadingCapabilities, "capabilities");
        Assert.Equal((1, ScalingMode.FitToPrintableArea, false), (s.Print.Copies, s.Print.Scaling, s.Print.CompatibilityMode));
        s.Print.SelectedPrinter = s.Print.Printers.First(p => p.Name == FakePrinterCatalog.Konica);
        await Ui.Until(() => !s.Print.IsLoadingCapabilities, "capabilities");
        Assert.Equal((4, ScalingMode.ActualSize, true), (s.Print.Copies, s.Print.Scaling, s.Print.CompatibilityMode));

        // Saves run in the background, newest wins: wait until the file has settled on the last choice.
        await Task.Delay(500);
        await Ui.Until(() => s.Store.Load() is { PrinterName: FakePrinterCatalog.Konica, TextSize: TextSize.ExtraLarge }, "saved");
        var konica = new PresetStore(s.PresetsPath);
        konica.Load();
        Assert.Equal(4, konica.LastUsed(FakePrinterCatalog.Konica)?.Copies);

        // A new screen on the same data: the last printer, with its own last options.
        using var again = new Screen("a.pdf");
        File.Copy(Path.Combine(s.Data, "settings.json"), Path.Combine(again.Data, "settings.json"), true);
        File.Copy(s.PresetsPath, again.PresetsPath, true);
        again.Build();
        await again.Vm.StartAsync();
        await Ui.Until(() => !again.Print.IsLoadingCapabilities, "capabilities");
        Assert.Equal(FakePrinterCatalog.Konica, again.Print.SelectedPrinter?.Name); // the last printer, not the Windows default
        Assert.Equal(4, again.Print.Copies);
        Assert.True(again.Print.IsActualSize);
        Assert.True(again.Print.CompatibilityMode);
    });
}

public class VirtualPrinterTests
{
    [Fact]
    public void Print_to_PDF_saves_each_file_as_its_name_in_the_chosen_folder_and_never_overwrites() => Ui.Run(async () =>
    {
        using var s = new Screen("invoice.pdf", "report.PDF", "notes.pdf");
        s.PdfPrinters.Add(FakePrinterCatalog.Pdf);
        s.Build();
        await s.ReadyAsync(FakePrinterCatalog.Pdf);
        Assert.True(s.Print.IsPdfPrinter);
        Assert.Null(s.Print.OtherVirtualWarning);
        Assert.Equal(s.PdfFolder, s.Print.PdfFolder); // default: Documents\FolderToPaper PDFs (a temp folder in tests)
        Directory.CreateDirectory(s.PdfFolder);
        File.WriteAllText(Path.Combine(s.PdfFolder, "invoice.pdf"), "already there");
        await s.PrintAndWaitAsync();
        Assert.Equal(
            [Path.Combine(s.PdfFolder, "invoice (2).pdf"), Path.Combine(s.PdfFolder, "notes.pdf"), Path.Combine(s.PdfFolder, "report.pdf")],
            s.Engine.Requests.Select(r => r.OutputFile));
        Assert.Equal("already there", File.ReadAllText(Path.Combine(s.PdfFolder, "invoice.pdf")));
        Assert.Contains($"The PDFs will be saved in {s.PdfFolder}.", s.Dialogs.Asked[0].Points);
    });

    [Fact]
    public void Choose_folder_changes_where_the_PDFs_go_and_is_remembered() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf");
        s.PdfPrinters.Add(FakePrinterCatalog.Pdf);
        s.Build();
        await s.ReadyAsync(FakePrinterCatalog.Pdf);
        var other = Path.Combine(s.Data, "elsewhere");
        s.Dialogs.FolderToChoose = other;
        s.Print.ChoosePdfFolderCommand.Execute(null);
        Assert.Equal(other, s.Print.PdfFolder);
        await s.PrintAndWaitAsync();
        Assert.True(Directory.Exists(other)); // created when needed
        Assert.Equal(Path.Combine(other, "a.pdf"), s.Engine.Requests.Single().OutputFile);
        var store = new PresetStore(s.PresetsPath);
        store.Load();
        Assert.Equal(other, store.LastUsed(FakePrinterCatalog.Pdf)?.PdfOutputFolder); // remembered for this printer
    });

    [Fact]
    public void Other_virtual_printers_get_a_warning_and_are_still_allowed() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf");
        s.Build(); // "Save as PDF (test)" is virtual but not Microsoft Print to PDF here
        await s.ReadyAsync(FakePrinterCatalog.Pdf);
        Assert.False(s.Print.IsPdfPrinter);
        Assert.Equal("This printer may ask where to save every file.", s.Print.OtherVirtualWarning);
        Assert.True(s.Print.CanPrint);
        await s.PrintAndWaitAsync();
        Assert.Contains("This printer may ask where to save every file.", s.Dialogs.Asked[0].Points);
        Assert.Null(s.Engine.Requests.Single().OutputFile);
    });
}

public class RunPanelTests
{
    [Fact]
    public void Statuses_counts_title_and_progress_update_live() => Ui.Run(async () =>
    {
        using var s = new Screen("a-1p.pdf", "b-1p.pdf", "c-1p.pdf");
        var hold = new TaskCompletionSource<PrintFileResult>();
        s.Engine.Handler = (n, r, _) => n == 1 ? hold.Task : Task.FromResult(TestEngine.Sent(r));
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Item("b-1p.pdf").Status == JobStatus.Printing, "second printing");
        await Ui.Until(() => s.Print.RunTitle == "Printing file 2 of 3", "title");
        Assert.Equal("b-1p.pdf", s.Print.CurrentFileName);
        Assert.Equal(JobStatus.Printed, s.Item("a-1p.pdf").Status);
        Assert.False(s.Item("a-1p.pdf").IsTicked); // sent files are unticked
        Assert.Equal((1, 0, 2), (s.Print.PrintedCount, s.Print.FailedCount, s.Print.WaitingCount));
        Assert.Equal(3, s.Print.ProgressMaximum);
        Assert.InRange(s.Print.ProgressValue, 1, 2);
        Assert.Equal(TaskbarState.Normal, s.Print.TaskbarState);
        Assert.True(s.Print.CanPause);
        Assert.Null(s.Print.TimeLeftText); // only after 5 files
        hold.SetResult(TestEngine.Sent(s.Engine.Requests[1]));
        await run;
        Assert.Equal("Done. 3 files printed.", s.Print.Summary);
        Assert.Equal(TaskbarState.None, s.Print.TaskbarState);
    });

    [Fact]
    public void Pause_waits_after_the_file_and_Resume_replaces_Pause() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf");
        var hold = new TaskCompletionSource<PrintFileResult>();
        s.Engine.Handler = (n, r, _) => n == 0 ? hold.Task : Task.FromResult(TestEngine.Sent(r));
        var flashes = 0;
        s.Build();
        s.Print.AttentionNeeded += () => flashes++;
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Print.CanPause && s.Engine.Count == 1, "first file printing");
        s.Print.PauseCommand.Execute(null);
        await Ui.Until(() => s.Print.RunStateText == "Pausing after this file...", $"pausing (state text '{s.Print.RunStateText}', can pause {s.Print.CanPause}, can resume {s.Print.CanResume})");
        hold.SetResult(TestEngine.Sent(s.Engine.Requests[0]));
        await Ui.Until(() => s.Print.CanResume && s.Print.RunStateText == "Printing is paused. Press Resume to print the next file.", "paused");
        Assert.False(s.Print.CanPause);
        Assert.Equal(TaskbarState.Paused, s.Print.TaskbarState);
        Assert.Equal(1, flashes); // the window flashes once when the run pauses
        Assert.Equal(BannerKind.None, s.Print.Banner);
        await Task.Delay(100);
        Assert.Equal(1, s.Engine.Count);
        s.Print.ResumeCommand.Execute(null);
        await run;
        Assert.Equal(3, s.Engine.Count);
        Assert.Equal(2, flashes); // and once when it ends
    });

    [Fact]
    public void Stop_after_this_file_finishes_it_and_leaves_the_rest_waiting_and_ticked() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf");
        var hold = new TaskCompletionSource<PrintFileResult>();
        s.Engine.Handler = (n, r, _) => n == 1 ? hold.Task : Task.FromResult(TestEngine.Sent(r));
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Engine.Count == 2, "second file");
        s.Print.StopAfterThisFileCommand.Execute(null);
        await Ui.Until(() => s.Print.RunStateText == "Stopping after this file...", "stopping");
        hold.SetResult(TestEngine.Sent(s.Engine.Requests[1]));
        await run;
        Assert.Equal(2, s.Engine.Count);
        Assert.Equal([JobStatus.Printed, JobStatus.Printed, JobStatus.Waiting], s.Files.Items.Select(i => i.Status));
        Assert.True(s.Item("c.pdf").IsTicked);
        Assert.Equal("Stopped. 2 files printed. 1 not printed.", s.Print.Summary);
        Assert.Equal(TaskbarState.Error, s.Print.TaskbarState); // the taskbar shows that it did not finish
    });

    [Fact]
    public void Stop_now_asks_first_and_cancels_the_current_file() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        s.Engine.Handler = async (n, r, ct) => { await Task.Delay(Timeout.Infinite, ct); return TestEngine.Sent(r); };
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Engine.Count == 1, "printing");

        s.Dialogs.Answers.Enqueue(1); // Keep printing
        s.Print.StopNowCommand.Execute(null);
        Assert.Equal(PrintViewModel.StopNowQuestion, s.Dialogs.Asked[^1].Message);
        Assert.Equal("The file being printed may come out incomplete. Stop now?", s.Dialogs.Asked[^1].Message);
        await Task.Delay(100);
        Assert.True(s.Print.IsRunActive);

        s.Dialogs.Answers.Enqueue(0); // Stop now
        s.Print.StopNowCommand.Execute(null);
        await run;
        Assert.Equal(JobStatus.Waiting, s.Item("a.pdf").Status); // nothing was sent before it stopped
        Assert.StartsWith("Stopped.", s.Print.Summary);
        Assert.Equal(1, s.Engine.Count);
    });

    [Fact]
    public void Finished_summary_lists_failed_files_with_plain_reasons_and_Show_problems_filters_the_list() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf");
        s.Engine.Handler = (n, r, _) => Task.FromResult(n == 1 ? TestEngine.NotSent(PrintErrorCode.PaperNotAvailable) : TestEngine.Sent(r));
        s.Build();
        await s.ReadyAsync();
        await s.PrintAndWaitAsync();
        Assert.Equal("Done. 2 files printed. 1 failed.", s.Print.Summary);
        var problem = Assert.Single(s.Print.Problems);
        Assert.Equal("b.pdf", problem.Name);
        Assert.Equal("This printer does not have the paper this file needs.", problem.Reason);
        Assert.False(s.Item("a.pdf").IsTicked);
        Assert.False(s.Item("c.pdf").IsTicked);

        s.Print.ShowProblemsCommand.Execute(null);
        Assert.True(s.Files.ShowProblemsOnly);
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(s.Files.Items);
        Assert.Equal(["b.pdf"], view.Cast<PrintJobItem>().Select(i => i.Name));
        s.Files.ShowAllFilesCommand.Execute(null);
        Assert.Equal(3, view.Cast<PrintJobItem>().Count());

        s.Print.CloseSummaryCommand.Execute(null);
        Assert.True(s.Print.IsSettingsVisible);
        Assert.Equal("Print 1 file (1 page)", s.Print.PrintButtonText); // only the failed file is still ticked
    });

    [Fact]
    public void A_second_run_of_re_ticked_files_counts_only_what_happens_in_it() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf");
        s.Engine.Handler = (n, r, _) => Task.FromResult(n == 1 ? TestEngine.NotSent(PrintErrorCode.RenderFailed) : TestEngine.Sent(r));
        s.Build();
        await s.ReadyAsync();
        await s.PrintAndWaitAsync();
        Assert.Equal("Done. 2 files printed. 1 failed.", s.Print.Summary);
        s.Print.CloseSummaryCommand.Execute(null);

        // Second run: everything ticked again, and the printer is not available.
        JobList.SelectAll(s.Files.Items);
        s.Engine.Handler = (_, _, _) => Task.FromResult(TestEngine.NotSent(PrintErrorCode.PrinterUnavailable));
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Print.Banner == BannerKind.PrinterNotAvailable, "banner");
        Assert.Equal((0, 0, 3), (s.Print.PrintedCount, s.Print.FailedCount, s.Print.WaitingCount));
        s.Print.BannerStopCommand.Execute(null);
        await run;
        Assert.Equal("Stopped. 0 files printed. 3 not printed.", s.Print.Summary);
        Assert.All(s.Files.Items, i => Assert.Equal(JobStatus.Waiting, i.Status));
    });

    [Fact]
    public void Journal_and_history_are_written_for_a_run_from_the_screen() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        s.Build();
        await s.ReadyAsync();
        await s.PrintAndWaitAsync();
        var lines = FileRunJournal.Read(Path.Combine(s.Data, "journal.last.jsonl"));
        Assert.Equal(2, lines.Count(l => l.Type == JournalTypes.QueueResult && l.Queue == QueueWaitKind.LeftQueueNormally));
        Assert.Single(new FileRunHistory(Path.Combine(s.Data, "history.jsonl")).Read());
        Assert.All(s.Files.Items, i => Assert.Equal(JobStatus.Printed, i.Status)); // never "Printed" in step 05
    });
}

public class BannerTests
{
    [Fact]
    public void Printer_not_available_shows_Continue_and_Stop_and_Continue_tries_the_same_file_again() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        s.Engine.Handler = (n, r, _) => Task.FromResult(n == 0 ? TestEngine.NotSent(PrintErrorCode.PrinterUnavailable) : TestEngine.Sent(r));
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Print.Banner == BannerKind.PrinterNotAvailable, "banner");
        Assert.Equal($"FolderToPaper cannot reach {FakePrinterCatalog.Canon}. Check that it is on and connected, then press Continue.", s.Print.BannerText);
        Assert.True(s.Print.BannerShowsContinue);
        Assert.Equal("Continue", s.Print.BannerContinueText);
        Assert.False(s.Print.BannerShowsPrintAgain);
        Assert.Equal(TaskbarState.Paused, s.Print.TaskbarState);
        s.Print.BannerContinueCommand.Execute(null);
        await run;
        Assert.Equal(["a.pdf", "a.pdf", "b.pdf"], s.Engine.Names);
        Assert.Equal("Done. 2 files printed.", s.Print.Summary);
    });

    [Fact]
    public void Printer_not_available_Stop_ends_the_run() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        s.Engine.Handler = (_, _, _) => Task.FromResult(TestEngine.NotSent(PrintErrorCode.PrinterNotFound));
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Print.Banner == BannerKind.PrinterNotAvailable, "banner");
        s.Print.BannerStopCommand.Execute(null);
        await run;
        Assert.Equal("Stopped. 0 files printed. 2 not printed.", s.Print.Summary);
    });

    [Fact]
    public void Unknown_outcome_offers_continue_print_again_or_stop_and_print_again_asks_once() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        s.Engine.Handler = (n, r, _) => Task.FromResult(n == 0 ? TestEngine.Unknown() : TestEngine.Sent(r));
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Print.Banner == BannerKind.CheckThePrinter, "banner");
        Assert.Equal("FolderToPaper is not sure that a.pdf was printed. Look at the printer.", s.Print.BannerText);
        Assert.True(s.Print.BannerShowsContinue);
        Assert.Equal("Continue with the next file", s.Print.BannerContinueText);
        Assert.True(s.Print.BannerShowsPrintAgain);
        Assert.Equal(JobStatus.CheckThePrinter, s.Item("a.pdf").Status);

        s.Dialogs.Answers.Enqueue(1); // Go back
        s.Print.BannerPrintAgainCommand.Execute(null);
        Assert.Equal("Print a.pdf again? Only do this if it did not come out of the printer.", s.Dialogs.Asked[^1].Message);
        await Task.Delay(100);
        Assert.Equal(1, s.Engine.Count); // not printed again: the user went back

        s.Dialogs.Answers.Enqueue(0); // Print it again
        s.Print.BannerPrintAgainCommand.Execute(null);
        await run;
        Assert.Equal(["a.pdf", "a.pdf", "b.pdf"], s.Engine.Names);
    });

    [Fact]
    public void Unknown_outcome_Continue_goes_to_the_next_file_and_never_reprints() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        s.Engine.Handler = (n, r, _) => Task.FromResult(n == 0 ? TestEngine.Unknown() : TestEngine.Sent(r));
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Print.Banner == BannerKind.CheckThePrinter, "banner");
        s.Print.BannerContinueCommand.Execute(null);
        await run;
        Assert.Equal(["a.pdf", "b.pdf"], s.Engine.Names);
        Assert.Equal("Done. 1 file printed. 1 needs checking.", s.Print.Summary);
        Assert.Equal(new ProblemFile("a.pdf", PrintMessages.CheckPrinter, NeedsChecking: true), Assert.Single(s.Print.Problems));
        Assert.False(s.Item("a.pdf").IsTicked); // may have printed: never printed again by accident
        s.Print.CloseSummaryCommand.Execute(null);
        Assert.Equal("Tick at least one file to print.", s.Print.PrintBlockedReason);
    });

    [Fact]
    public void Printer_needs_attention_shows_only_Stop_and_carries_on_by_itself() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        var clear = new TaskCompletionSource();
        s.Gate = new TestGate(async (result, attention, ct) =>
        {
            if (result.DocumentName != "a.pdf") return QueueWaitResult.LeftNormally;
            attention?.Report("Out of paper");
            await clear.Task.WaitAsync(ct);
            attention?.Report(null);
            return QueueWaitResult.LeftNormally;
        });
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Print.Banner == BannerKind.NeedsAttention, "banner");
        Assert.Equal($"{FakePrinterCatalog.Canon} needs attention: Out of paper. Fix it and printing will carry on by itself.", s.Print.BannerText);
        Assert.False(s.Print.BannerShowsContinue);
        Assert.False(s.Print.BannerShowsPrintAgain);
        Assert.Equal(JobStatus.Sent, s.Item("a.pdf").Status); // sent and still in the queue: Sent, not "Check the printer", not yet Printed
        clear.SetResult();
        await run;
        Assert.Equal("Done. 2 files printed.", s.Print.Summary);
    });

    [Fact]
    public void Printer_needs_attention_Stop_ends_the_wait_and_the_run() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        s.Gate = new TestGate(async (_, attention, ct) =>
        {
            attention?.Report("Offline");
            await Task.Delay(Timeout.Infinite, ct);
            return QueueWaitResult.LeftNormally;
        });
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Print.Banner == BannerKind.NeedsAttention, "banner");
        s.Print.BannerStopCommand.Execute(null);
        await run;
        Assert.Equal("Stopped. 1 file sent (not confirmed). 1 not printed.", s.Print.Summary); // stopped while still in the queue
        Assert.Equal(1, s.Engine.Count);
    });

    [Fact]
    public void Job_cancelled_in_Windows_offers_continue_with_the_next_file_or_stop() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf");
        s.Gate = new TestGate((result, _, _) => Task.FromResult(result.DocumentName == "a.pdf"
            ? new QueueWaitResult(QueueWaitKind.CancelledInWindows) : QueueWaitResult.LeftNormally));
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Print.Banner == BannerKind.CancelledInWindows, "banner");
        Assert.Equal("A print job was cancelled in Windows.", s.Print.BannerText);
        Assert.Equal("Continue with the next file", s.Print.BannerContinueText);
        Assert.False(s.Print.BannerShowsPrintAgain);
        s.Print.BannerContinueCommand.Execute(null);
        await run;
        Assert.Equal(["a.pdf", "b.pdf", "c.pdf"], s.Engine.Names);
        Assert.Equal(JobStatus.Failed, s.Item("a.pdf").Status);
    });
}

public class ClosingTests
{
    [Fact]
    public void Closing_without_a_run_closes_at_once() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf");
        s.Build();
        await s.ReadyAsync();
        Assert.True(s.Print.ConfirmClose());
        Assert.Empty(s.Dialogs.Asked);
    });

    [Fact]
    public void Closing_during_a_run_asks_and_Keep_printing_keeps_the_window_open() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        var hold = new TaskCompletionSource<PrintFileResult>();
        s.Engine.Handler = (n, r, _) => n == 0 ? hold.Task : Task.FromResult(TestEngine.Sent(r));
        s.Build();
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Engine.Count == 1, "printing");
        s.Dialogs.Answers.Enqueue(0); // Keep printing
        Assert.False(s.Print.ConfirmClose());
        var ask = s.Dialogs.Asked[^1];
        Assert.Equal("Printing is in progress.", ask.Message);
        Assert.Equal(["Keep printing", "Stop after this file and close"], ask.Buttons);
        hold.SetResult(TestEngine.Sent(s.Engine.Requests[0]));
        await run;
        Assert.Equal(2, s.Engine.Count); // the run went on
        Assert.Equal("Done. 2 files printed.", s.Print.Summary);
    });

    [Fact]
    public void Stop_after_this_file_and_close_finishes_the_file_then_asks_the_window_to_close() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf");
        var hold = new TaskCompletionSource<PrintFileResult>();
        s.Engine.Handler = (n, r, _) => n == 0 ? hold.Task : Task.FromResult(TestEngine.Sent(r));
        s.Build();
        var closeRequested = false;
        s.Print.CloseRequested += () => closeRequested = true;
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Engine.Count == 1, "printing");
        s.Dialogs.Answers.Enqueue(1); // Stop after this file and close
        Assert.False(s.Print.ConfirmClose());
        Assert.False(closeRequested);
        Assert.False(s.Print.ConfirmClose()); // a second X while stopping does not ask again
        Assert.Equal(2, s.Dialogs.Asked.Count);
        hold.SetResult(TestEngine.Sent(s.Engine.Requests[0]));
        await run;
        Assert.True(closeRequested);
        Assert.Equal(1, s.Engine.Count);
        Assert.Equal([JobStatus.Printed, JobStatus.Waiting, JobStatus.Waiting], s.Files.Items.Select(i => i.Status));
    });
}

public class SummaryTextTests
{
    [Theory]
    [InlineData(RunEnd.Completed, 498, 0, 0, 0, 0, "Done. 498 files printed.")]
    [InlineData(RunEnd.Completed, 490, 8, 0, 0, 0, "Done. 490 files printed, 8 sent (not confirmed).")]
    [InlineData(RunEnd.Completed, 0, 3, 0, 0, 0, "Done. 3 files sent (not confirmed).")]
    [InlineData(RunEnd.Completed, 1, 0, 0, 0, 0, "Done. 1 file printed.")]
    [InlineData(RunEnd.Completed, 496, 0, 2, 0, 0, "Done. 496 files printed. 2 failed.")]
    [InlineData(RunEnd.Completed, 10, 0, 1, 2, 0, "Done. 10 files printed. 1 failed. 2 need checking.")]
    [InlineData(RunEnd.Stopped, 37, 0, 0, 0, 461, "Stopped. 37 files printed. 461 not printed.")]
    [InlineData(RunEnd.Stopped, 0, 0, 0, 1, 2, "Stopped. 0 files printed. 1 needs checking. 2 not printed.")]
    public void Summary_words(RunEnd end, int printed, int sent, int failed, int check, int notPrinted, string expected) =>
        Assert.Equal(expected, PrintViewModel.SummaryText(end, printed, sent, failed, check, notPrinted));
}

public class TextSizeTests
{
    [Fact]
    public void Text_sizes_scale_the_base_button_and_title_fonts() =>
        Assert.Equal([("FontSizeBase", 24.0), ("FontSizeButton", 27.0), ("FontSizeTitle", 36.0)], ThemeService.ScaledFontSizes(1.5));

    [Theory]
    [InlineData(TextSize.Normal, 1.0)]
    [InlineData(TextSize.Large, 1.25)]
    [InlineData(TextSize.ExtraLarge, 1.5)]
    public void Text_size_factors(TextSize size, double factor) => Assert.Equal(factor, TextSizes.Factor(size));

    [Fact]
    public void Choosing_a_text_size_applies_it_and_saves_it() => Ui.Run(async () =>
    {
        using var s = new Screen();
        s.Build();
        s.Vm.SelectedTextSizeIndex = 1;
        Assert.Equal(TextSize.Large, s.Theme.TextSize);
        await Ui.Until(() => s.Store.Load().TextSize == TextSize.Large, "saved");
        s.Vm.SelectedThemeIndex = 2;
        Assert.Equal(ThemeChoice.Dark, s.Theme.Choice);
        await Ui.Until(() => s.Store.Load().Theme == ThemeChoice.Dark, "theme saved");
    });
}
