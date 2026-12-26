using System.IO;
using FolderToPaper.App.ViewModels;
using FolderToPaper.Core;
using FolderToPaper.Printing;

namespace FolderToPaper.App.Tests;

public class SavedSettingsTests
{
    private const int Rename = 0, Delete = 1, Default = 2; // Manage buttons when saved settings are chosen

    private static async Task<Screen> Ready(Screen s, string printer = FakePrinterCatalog.Canon, bool folder = false)
    {
        s.Build();
        await s.ReadyAsync(printer, loadFolder: folder);
        return s;
    }

    private static async Task Choose(Screen s, string printer)
    {
        s.Print.SelectedPrinter = s.Print.Printers.First(p => p.Name == printer);
        await Ui.Until(() => !s.Print.IsLoadingCapabilities, "capabilities");
    }

    private static void SelectSaved(Screen s, string name) => s.Print.SelectedSaved = s.Print.SavedSettings.First(c => c.Name == name);

    [Fact]
    public void Save_as_new_asks_a_name_with_plain_errors_until_it_is_valid() => Ui.Run(async () =>
    {
        using var s = await Ready(new Screen());
        s.Presets.Add(FakePrinterCatalog.Canon, "Invoices", PrintChoices.Factory);
        s.Print.Copies = 2;
        s.Dialogs.Texts.Enqueue("   ");
        s.Dialogs.Texts.Enqueue(new string('x', 41));
        s.Dialogs.Texts.Enqueue("invoices");
        s.Dialogs.Texts.Enqueue("  Photos ");
        s.Print.SaveSettingsCommand.Execute(null); // nothing chosen: "Save these settings" asks for a name
        Assert.Equal(["Type a name.", "The name is too long. Use at most 40 letters.",
                      "There are already saved settings called 'invoices' for this printer. Choose another name."], s.Dialogs.TextErrors);
        Assert.Equal("Photos", s.Print.SelectedSaved?.Name);
        Assert.Equal("Saved.", s.Print.SavedMessage);
        Assert.Equal(2, s.Presets.Get(FakePrinterCatalog.Canon, "Photos")!.Choices.Copies);
        Assert.Equal(["None", "Invoices", "Photos"], s.Print.SavedSettings.Select(c => c.DisplayText));
    });

    [Fact]
    public void Changing_an_option_shows_changed_and_nothing_is_saved_until_Save() => Ui.Run(async () =>
    {
        using var s = await Ready(new Screen());
        s.Dialogs.Texts.Enqueue("Invoices");
        s.Print.SaveAsNewCommand.Execute(null);
        Assert.Equal("Invoices", s.Print.SelectedSaved!.DisplayText);

        s.Print.Copies = 5;
        Assert.Equal("Invoices (changed)", s.Print.SelectedSaved.DisplayText);
        Assert.Equal(1, s.Presets.Get(FakePrinterCatalog.Canon, "Invoices")!.Choices.Copies); // not saved
        s.Print.Copies = 1;
        Assert.Equal("Invoices", s.Print.SelectedSaved.DisplayText); // back to the saved options

        s.Print.IsLongEdge = true;
        s.Print.SaveSettingsCommand.Execute(null); // into the chosen name
        Assert.Equal("Saved.", s.Print.SavedMessage);
        Assert.Equal("Invoices", s.Print.SelectedSaved.DisplayText);
        Assert.Equal(DuplexMode.LongEdge, s.Presets.Get(FakePrinterCatalog.Canon, "Invoices")!.Choices.Duplex);
        Assert.Empty(s.Dialogs.TextAsked.Skip(1)); // no second name box
    });

    [Fact]
    public void Choosing_a_saved_setting_applies_it() => Ui.Run(async () =>
    {
        using var s = await Ready(new Screen());
        s.Presets.Add(FakePrinterCatalog.Canon, "Invoices", new PrintChoices { Copies = 2, Duplex = DuplexMode.LongEdge, Colour = ColourMode.BlackAndWhite });
        s.Presets.Add(FakePrinterCatalog.Canon, "Photos", new PrintChoices { Scaling = ScalingMode.ActualSize, Render = RenderMode.Bitmap300 });
        await Choose(s, FakePrinterCatalog.Konica);
        await Choose(s, FakePrinterCatalog.Canon);
        SelectSaved(s, "Invoices");
        Assert.Equal((2, DuplexMode.LongEdge, ColourMode.BlackAndWhite), (s.Print.Copies, s.Print.Duplex, s.Print.Colour));
        SelectSaved(s, "Photos");
        Assert.Equal((1, DuplexMode.None, ColourMode.Colour, ScalingMode.ActualSize, true),
            (s.Print.Copies, s.Print.Duplex, s.Print.Colour, s.Print.Scaling, s.Print.CompatibilityMode));
        Assert.Empty(s.Print.Adjustments);
    });

    [Fact]
    public void Rename_delete_and_default_through_Manage() => Ui.Run(async () =>
    {
        using var s = await Ready(new Screen());
        s.Presets.Add(FakePrinterCatalog.Canon, "Invoices", new PrintChoices { Copies = 2 });
        await Choose(s, FakePrinterCatalog.Konica);
        await Choose(s, FakePrinterCatalog.Canon);
        SelectSaved(s, "Invoices");

        s.Dialogs.Answers.Enqueue(Rename);
        s.Dialogs.Texts.Enqueue("Bills");
        s.Print.ManageCommand.Execute(null);
        var manage = s.Dialogs.Asked[^1];
        Assert.Equal(["Rename", "Delete", "Use as default for this printer", "Export all saved settings...", "Import saved settings...", "Cancel"], manage.Buttons);
        Assert.Equal("Bills", s.Print.SelectedSaved?.Name);
        Assert.Equal("Bills", s.Dialogs.Texts.Count == 0 ? s.Presets.For(FakePrinterCatalog.Canon).Single().Name : null);

        s.Dialogs.Answers.Enqueue(Default);
        s.Print.ManageCommand.Execute(null);
        Assert.Equal("Bills (default)", s.Print.SelectedSaved?.DisplayText);
        Assert.Equal($"'Bills' is now used whenever you choose {FakePrinterCatalog.Canon}.", s.Print.SavedMessage);
        Assert.Equal("Remove default", s.Print.DefaultButtonText);

        s.Dialogs.Answers.Enqueue(Default); // now "Remove default"
        s.Print.ManageCommand.Execute(null);
        Assert.Null(s.Presets.DefaultFor(FakePrinterCatalog.Canon));

        s.Dialogs.Answers.Enqueue(Delete);
        s.Dialogs.Answers.Enqueue(1); // Keep
        s.Print.ManageCommand.Execute(null);
        Assert.Equal("Delete saved settings 'Bills'?", s.Dialogs.Asked[^1].Message);
        Assert.Single(s.Presets.For(FakePrinterCatalog.Canon));

        s.Dialogs.Answers.Enqueue(Delete);
        s.Dialogs.Answers.Enqueue(0); // Delete
        s.Print.ManageCommand.Execute(null);
        Assert.Empty(s.Presets.For(FakePrinterCatalog.Canon));
        Assert.Equal("None", s.Print.SelectedSaved?.DisplayText);
        Assert.Equal(2, s.Print.Copies); // the options on screen stay
    });

    [Fact]
    public void Switching_printers_applies_each_printers_default_else_last_used_else_factory() => Ui.Run(async () =>
    {
        using var s = new Screen();
        s.Build();
        s.Presets.Add(FakePrinterCatalog.Canon, "Invoices", new PrintChoices { Copies = 2, Duplex = DuplexMode.LongEdge, Colour = ColourMode.BlackAndWhite });
        s.Presets.SetDefault(FakePrinterCatalog.Canon, "Invoices");
        s.Presets.SetLastUsed(FakePrinterCatalog.Konica, new PrintChoices { Copies = 7, Colour = ColourMode.BlackAndWhite });
        await s.ReadyAsync(FakePrinterCatalog.Canon, loadFolder: false);
        Assert.Equal("Invoices (default)", s.Print.SelectedSaved?.DisplayText);
        Assert.Equal((2, DuplexMode.LongEdge, ColourMode.BlackAndWhite), (s.Print.Copies, s.Print.Duplex, s.Print.Colour));

        await Choose(s, FakePrinterCatalog.Konica); // no default: its last used options
        Assert.Equal("None", s.Print.SelectedSaved?.DisplayText);
        Assert.Equal(7, s.Print.Copies);

        await Choose(s, FakePrinterCatalog.NetworkOffline); // nothing: factory defaults
        Assert.Equal((1, DuplexMode.None, ColourMode.Colour, (string?)null, ScalingMode.FitToPrintableArea),
            (s.Print.Copies, s.Print.Duplex, s.Print.Colour, s.Print.FixedPaper, s.Print.Scaling));

        await Choose(s, FakePrinterCatalog.Canon);
        Assert.Equal(2, s.Print.Copies); // the default again
    });

    [Fact]
    public void A_saved_setting_the_printer_cannot_do_is_adjusted_with_plain_messages_and_never_sent() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf");
        s.Build();
        // Saved when the Konica (no duplex, no colour, no A3) still could, or imported from another PC.
        s.Presets.Add(FakePrinterCatalog.Konica, "Office", new PrintChoices { Copies = 2, Duplex = DuplexMode.LongEdge, Colour = ColourMode.Colour, FixedPaperName = "A3" });
        s.Presets.SetDefault(FakePrinterCatalog.Konica, "Office");
        await s.ReadyAsync(FakePrinterCatalog.Konica);
        Assert.Equal([
            "These saved settings asked for both sides, but this printer cannot do that. One side will be used.",
            "These saved settings asked for colour, but this printer prints in black and white only. Black and white will be used.",
            "The paper 'A3' is not in this printer. Match each file will be used.",
        ], s.Print.Adjustments);
        Assert.Equal("Office (default)", s.Print.SelectedSaved?.DisplayText); // adjusting is not "changed" by the user
        await s.PrintAndWaitAsync();
        var r = s.Engine.Requests.Single();
        Assert.Equal((DuplexMode.None, ColourMode.BlackAndWhite, PaperMode.MatchEachFile, (string?)null), (r.Duplex, r.Colour, r.PaperMode, r.FixedPaperName));
        Assert.Equal(DuplexMode.LongEdge, s.Presets.Get(FakePrinterCatalog.Konica, "Office")!.Choices.Duplex); // the saved setting itself is unchanged
    });

    [Fact]
    public void Max_copies_one_printer_and_copies_above_the_limit() => Ui.Run(async () =>
    {
        using var s = new Screen();
        s.Build();
        s.Presets.Add(FakePrinterCatalog.Pdf, "Many", new PrintChoices { Copies = 150 }); // driver makes 1: FolderToPaper repeats, at most 99
        await s.ReadyAsync(FakePrinterCatalog.Pdf, loadFolder: false);
        SelectSaved(s, "Many");
        Assert.Equal(99, s.Print.Copies);
        Assert.Equal(["These saved settings asked for 150 copies, but this printer can make at most 99. 99 copies will be used."], s.Print.Adjustments);
    });

    [Fact]
    public void Confirmation_summary_journal_and_history_name_the_saved_setting_and_keep_the_snapshot() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf");
        s.Build();
        s.Presets.Add(FakePrinterCatalog.Canon, "Invoices", new PrintChoices { Copies = 2, Duplex = DuplexMode.LongEdge, Colour = ColourMode.BlackAndWhite });
        await s.ReadyAsync();
        SelectSaved(s, "Invoices");
        await s.PrintAndWaitAsync();
        Assert.Equal($"Print 2 files (2 pages) on {FakePrinterCatalog.Canon}, using 'Invoices', both sides, flip on long edge, black and white, 2 copies?",
            s.Dialogs.Asked[^1].Message);
        Assert.Equal("Done. 2 files printed. Saved settings used: 'Invoices'.", s.Print.Summary);

        var start = FileRunJournal.Read(Path.Combine(s.Data, "journal.last.jsonl")).First(l => l.Type == JournalTypes.RunStarted);
        Assert.Equal("Invoices", start.SavedSetting);
        Assert.Equal((2, DuplexMode.LongEdge, ColourMode.BlackAndWhite), (start.Settings!.Copies, start.Settings.Duplex, start.Settings.Colour));
        var history = new FileRunHistory(Path.Combine(s.Data, "history.jsonl")).Read().Single();
        Assert.Equal("Invoices", history.SavedSetting);
        Assert.Equal(2, history.Settings!.Copies);

        // Changed after choosing it: the name says so.
        s.Print.CloseSummaryCommand.Execute(null);
        JobList.SelectAll(s.Files.Items);
        s.Print.Copies = 3;
        await s.PrintAndWaitAsync();
        Assert.Contains("using 'Invoices' (changed)", s.Dialogs.Asked[^1].Message);
        Assert.Equal("Done. 2 files printed. Saved settings used: 'Invoices (changed)'.", s.Print.Summary);
        Assert.Equal("Invoices (changed)", new FileRunHistory(Path.Combine(s.Data, "history.jsonl")).Read()[^1].SavedSetting);
    });

    [Fact]
    public void Changing_or_deleting_a_saved_setting_during_a_run_does_not_change_the_run() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf", "b.pdf", "c.pdf");
        var hold = new TaskCompletionSource<PrintFileResult>();
        s.Engine.Handler = (n, r, _) => n == 0 ? hold.Task : Task.FromResult(TestEngine.Sent(r));
        s.Build();
        s.Presets.Add(FakePrinterCatalog.Canon, "Invoices", new PrintChoices { Copies = 2 });
        await s.ReadyAsync();
        SelectSaved(s, "Invoices");
        s.Dialogs.Answers.Enqueue(0);
        var run = s.Print.PrintCommand.ExecuteAsync(null);
        await Ui.Until(() => s.Engine.Count == 1, "first file");
        s.Presets.Update(FakePrinterCatalog.Canon, "Invoices", new PrintChoices { Copies = 9 });
        s.Presets.Delete(FakePrinterCatalog.Canon, "Invoices");
        s.Print.Copies = 5;
        hold.SetResult(TestEngine.Sent(s.Engine.Requests[0]));
        await run;
        Assert.All(s.Engine.Requests, r => Assert.Equal(2, r.Copies)); // the snapshot taken when the run started
    });

    [Fact]
    public void Export_delete_all_and_import_through_the_screen() => Ui.Run(async () =>
    {
        using var s = await Ready(new Screen());
        s.Presets.Add(FakePrinterCatalog.Canon, "Invoices", new PrintChoices { Copies = 2 });
        s.Presets.Add(FakePrinterCatalog.Konica, "Plain", new PrintChoices { Copies = 3 });
        var file = Path.Combine(s.Data, "export.json");
        s.Dialogs.SaveFile = file;
        s.Print.Export();
        Assert.Equal("2 saved settings were exported.", s.Print.SavedMessage);
        s.Presets.Delete(FakePrinterCatalog.Canon, "Invoices");
        s.Presets.Delete(FakePrinterCatalog.Konica, "Plain");

        s.Dialogs.OpenFile = file;
        s.Dialogs.Answers.Enqueue(0); // Import
        s.Print.Import();
        Assert.Equal("2 saved settings for 2 printers.", s.Dialogs.Asked[^1].Message);
        Assert.Equal(["Import", "Cancel"], s.Dialogs.Asked[^1].Buttons);
        Assert.Equal("2 saved settings were imported.", s.Print.SavedMessage);
        Assert.Contains("Invoices", s.Print.SavedSettings.Select(c => c.Name));

        // Again: both exist now, so the user chooses Keep both / Replace / Skip.
        s.Dialogs.Answers.Enqueue(2); // Skip
        s.Print.Import();
        Assert.Equal("2 saved settings for 2 printers. 2 already exist.", s.Dialogs.Asked[^1].Message);
        Assert.Equal(["Keep both", "Replace", "Skip", "Cancel"], s.Dialogs.Asked[^1].Buttons);
        Assert.Single(s.Presets.For(FakePrinterCatalog.Canon));

        File.WriteAllText(file, "not json");
        s.Dialogs.Answers.Enqueue(0);
        s.Print.Import();
        Assert.Equal(PresetMessages.ImportNotValid, s.Dialogs.Asked[^1].Message);
        Assert.Single(s.Presets.For(FakePrinterCatalog.Canon));
    });

    [Fact]
    public void An_unreadable_saved_settings_file_is_told_once_and_a_disk_problem_too() => Ui.Run(async () =>
    {
        using var s = new Screen();
        File.WriteAllText(s.PresetsPath, "{ broken");
        await Ready(s);
        Assert.Equal(PresetMessages.FileUnreadable, s.Print.SavedMessage);

        s.Presets.ReplaceForTests = (_, _, _) => throw new IOException("disk full");
        s.Dialogs.Texts.Enqueue("Invoices");
        s.Print.SaveAsNewCommand.Execute(null);
        await Ui.Until(() => s.Print.SavedMessage == PresetMessages.SaveFailed, "disk message");
        Assert.Equal("Invoices", s.Print.SelectedSaved?.Name); // still works, in memory
    });

    [Fact]
    public void Saved_settings_of_other_printers_are_not_shown_and_are_kept() => Ui.Run(async () =>
    {
        using var s = new Screen();
        s.Build();
        s.Presets.Add("A printer that is not installed", "Old", PrintChoices.Factory);
        await s.ReadyAsync(FakePrinterCatalog.Canon, loadFolder: false);
        Assert.Equal(["None"], s.Print.SavedSettings.Select(c => c.DisplayText));
        s.Dialogs.Texts.Enqueue("New");
        s.Print.SaveAsNewCommand.Execute(null);
        var reloaded = new PresetStore(s.PresetsPath);
        reloaded.Load();
        Assert.Single(reloaded.For("A printer that is not installed"));
    });

    [Fact]
    public void Users_who_never_save_settings_print_with_the_same_clicks() => Ui.Run(async () =>
    {
        using var s = new Screen("a.pdf");
        s.Build();
        await s.ReadyAsync();
        Assert.Equal("None", s.Print.SelectedSaved?.DisplayText);
        await s.PrintAndWaitAsync(); // Print, then Print on the confirmation: nothing else asked
        Assert.Single(s.Dialogs.Asked);
        Assert.DoesNotContain("using", s.Dialogs.Asked[0].Message);
        Assert.Equal("Done. 1 file printed.", s.Print.Summary);
    });
}
