using System.IO;
using FolderToPaper.Core;
using FolderToPaper.Printing;

namespace FolderToPaper.App.Tests;

public class RecoveryScreenTests
{
    /// <summary>Writes the journal of a run that "crashed": a sent, b starting (in doubt), c and d waiting.</summary>
    private static RecoveryReport Crash(Screen s, string[] names)
    {
        var settings = new RunSettings(FakePrinterCatalog.Konica) { Copies = 2 };
        var items = names.Select((n, i) =>
        {
            var path = Path.Combine(s.Folder, n);
            var info = new FileInfo(path);
            return new JournalItem(i, path, n, info.Length, info.LastWriteTimeUtc, 1);
        }).ToList();
        using (var journal = new FileRunJournal(s.JournalPath))
        {
            journal.Append(new JournalLine { Type = JournalTypes.RunStarted, RunId = "crashed", Printer = settings.PrinterName, Settings = settings, Items = items, Time = DateTime.UtcNow });
            journal.Append(new JournalLine { Type = JournalTypes.ItemStarting, Index = 0, Path = items[0].Path, Time = DateTime.UtcNow });
            journal.Append(new JournalLine { Type = JournalTypes.ItemResult, Index = 0, Outcome = PrintOutcome.Sent, Time = DateTime.UtcNow });
            journal.Append(new JournalLine { Type = JournalTypes.ItemStarting, Index = 1, Path = items[1].Path, Time = DateTime.UtcNow });
            journal.Close(); // the app stopped here
        }
        return new RecoveryService(s.JournalPath).Inspect()!;
    }

    [Fact]
    public void Recovery_screen_comes_first_with_the_Core_text() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf", "d.pdf");
        var report = Crash(s, ["a.pdf", "b.pdf", "c.pdf", "d.pdf"]);
        s.Build(recovery: report);
        Assert.True(s.Vm.IsRecoveryVisible);
        Assert.False(s.Vm.IsMainVisible);
        Assert.Equal("FolderToPaper closed while printing. 1 file was printed or sent. 1 file needs checking. 2 files are waiting.", s.Vm.Recovery!.Message);
        Assert.Equal("Continue with the 2 files", s.Vm.Recovery.ContinueText);
        Assert.Equal("Check the printer for this file before printing it again: b.pdf.", s.Vm.Recovery.CheckText);
        await Task.CompletedTask;
    });

    [Fact]
    public void Continue_shows_sent_and_doubtful_files_unticked_and_prints_only_the_waiting_ones() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf", "d.pdf");
        var report = Crash(s, ["a.pdf", "b.pdf", "c.pdf", "d.pdf"]);
        s.Build(recovery: report);
        await s.Vm.StartAsync();
        await s.Vm.Recovery!.ContinueCommand.ExecuteAsync(null);
        await Ui.Until(() => !s.Files.IsBusy && !s.Print.IsLoadingCapabilities, "ready");

        Assert.False(s.Vm.IsRecoveryVisible);
        Assert.Equal(["a.pdf", "b.pdf", "c.pdf", "d.pdf"], s.Files.Items.Select(i => i.Name));
        Assert.Equal([JobStatus.Sent, JobStatus.CheckThePrinter, JobStatus.Waiting, JobStatus.Waiting], s.Files.Items.Select(i => i.Status));
        Assert.Equal([false, false, true, true], s.Files.Items.Select(i => i.IsTicked));
        Assert.Equal(4, s.Inspector.Calls); // every file was read again
        // The old run's settings come back (printer and copies), shown on the normal confirmation.
        Assert.Equal(FakePrinterCatalog.Konica, s.Print.SelectedPrinter?.Name);
        Assert.Equal(2, s.Print.Copies);

        await Ui.Until(() => s.Print.CanPrint, "print enabled");
        await s.PrintAndWaitAsync(); // one click on the normal confirmation
        Assert.StartsWith("Print 2 files", s.Dialogs.Asked.Single().Message);
        Assert.Equal(["c.pdf", "d.pdf"], s.Engine.Names); // never a or b

        // The doubtful (and the sent) file is carried into the new journal and the final history.
        var lines = FileRunJournal.Read(Path.Combine(s.Data, "journal.last.jsonl"));
        var start = lines.Last(l => l.Type == JournalTypes.RunStarted);
        Assert.Equal([("a.pdf", RecoveredStatus.Sent), ("b.pdf", RecoveredStatus.Unknown)], start.Carried!.Select(c => (c.Name, c.Status)));
        var history = new FileRunHistory(Path.Combine(s.Data, "history.jsonl")).Read().Single();
        Assert.Equal(4, history.FilesTotal);
        Assert.Equal(1, history.Counts["Sent"]);    // a.pdf: sent before the crash, never confirmed
        Assert.Equal(2, history.Counts["Printed"]); // c.pdf and d.pdf: confirmed in the resumed run
        Assert.Equal(1, history.Counts["CheckThePrinter"]);
        Assert.Contains("b.pdf", history.NotSent);
    });

    [Fact]
    public void Files_changed_or_deleted_since_the_crash_show_their_real_status() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c-1p.pdf", "d.pdf");
        var report = Crash(s, ["a.pdf", "b.pdf", "c-1p.pdf", "d.pdf"]);
        File.Delete(Path.Combine(s.Folder, "d.pdf"));                      // gone
        File.Move(Path.Combine(s.Folder, "c-1p.pdf"), Path.Combine(s.Folder, "c-1p.tmp"));
        File.WriteAllText(Path.Combine(s.Folder, "c-1p.pdf"), "damaged now"); // changed
        File.Delete(Path.Combine(s.Folder, "c-1p.tmp"));
        s.Inspector.Delay = TimeSpan.Zero;
        s.Build(recovery: report);
        await s.Vm.StartAsync();
        await s.Vm.Recovery!.ContinueCommand.ExecuteAsync(null);
        await Ui.Until(() => !s.Files.IsBusy, "read");

        Assert.Equal(JobStatus.CannotOpen, s.Item("d.pdf").Status); // vanished: shown, unticked, never printed
        Assert.False(s.Item("d.pdf").IsTicked);
        Assert.Equal(JobStatus.CannotOpen, s.Item("c-1p.pdf").Status); // changed and now damaged: read again, shown as it is now
        Assert.False(s.Item("c-1p.pdf").IsTicked);
        await Ui.Until(() => !s.Print.IsLoadingCapabilities, "capabilities");
        s.Print.RefreshPrintButton();
        Assert.Equal("Tick at least one file to print.", s.Print.PrintBlockedReason); // nothing left that may print
        Assert.Equal(JobStatus.Sent, s.Item("a.pdf").Status);
        Assert.Equal(JobStatus.CheckThePrinter, s.Item("b.pdf").Status);
    });

    [Fact]
    public void Start_over_puts_the_old_journal_aside_and_shows_the_empty_main_screen() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf", "d.pdf");
        var report = Crash(s, ["a.pdf", "b.pdf", "c.pdf", "d.pdf"]);
        s.Build(recovery: report);
        s.Vm.Recovery!.StartOverCommand.Execute(null);
        Assert.False(s.Vm.IsRecoveryVisible);
        Assert.True(s.Vm.IsMainVisible);
        Assert.Empty(s.Files.Items);
        Assert.False(File.Exists(s.JournalPath));
        Assert.True(File.Exists(Path.Combine(s.Data, "journal.last.jsonl")));
        Assert.Null(new RecoveryService(s.JournalPath).Inspect()); // not offered again
        await Task.CompletedTask;
    });

    [Fact]
    public void Close_on_the_recovery_screen_closes_the_app_and_keeps_the_journal_for_next_time() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf", "d.pdf");
        var report = Crash(s, ["a.pdf", "b.pdf", "c.pdf", "d.pdf"]);
        var closed = false;
        s.Build(recovery: report, shutdown: () => closed = true);
        s.Vm.Recovery!.CloseCommand.Execute(null);
        Assert.True(closed);
        Assert.NotNull(new RecoveryService(s.JournalPath).Inspect());
        await Task.CompletedTask;
    });
}
