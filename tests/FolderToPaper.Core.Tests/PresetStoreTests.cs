using System.Text;
using System.Text.Json;
using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

public class PresetStoreTests : IDisposable
{
    private readonly TempFolder _dir = new();
    public void Dispose() => _dir.Dispose();

    private string PathOf => _dir.File("presets.json");

    private PresetStore NewStore()
    {
        var store = new PresetStore(PathOf);
        store.Load();
        return store;
    }

    private static readonly PrintChoices Invoices = new() { Copies = 2, Duplex = DuplexMode.LongEdge, Colour = ColourMode.BlackAndWhite };
    private static readonly PrintChoices Photos = new() { Colour = ColourMode.Colour, Scaling = ScalingMode.ActualSize };

    [Fact]
    public void Create_rename_delete_and_reload()
    {
        var store = NewStore();
        Assert.Null(store.Add("Canon office", "Invoices", Invoices));
        Assert.Null(store.Add("Canon office", "  Photos  ", Photos)); // trimmed
        Assert.Equal(["Invoices", "Photos"], store.For("Canon office").Select(s => s.Name));

        var reloaded = NewStore();
        Assert.Equal(Invoices.Copies, reloaded.Get("Canon office", "Invoices")!.Choices.Copies);
        Assert.Null(reloaded.Rename("Canon office", "Invoices", "Bills"));
        Assert.True(reloaded.Delete("Canon office", "Photos"));
        Assert.Equal(["Bills"], NewStore().For("Canon office").Select(s => s.Name));
        Assert.False(reloaded.Delete("Canon office", "Photos"));
    }

    [Fact]
    public void Names_are_unique_per_printer_ignoring_case_and_follow_the_rules()
    {
        var store = NewStore();
        store.Add("P", "Invoices", Invoices);
        Assert.Equal("There are already saved settings called 'INVOICES' for this printer. Choose another name.", store.Add("P", "INVOICES", Photos));
        Assert.Null(store.Add("Other printer", "Invoices", Photos)); // per printer
        Assert.Equal("Type a name.", store.Add("P", "   ", Photos));
        Assert.Equal("The name is too long. Use at most 40 letters.", store.Add("P", new string('x', 41), Photos));
        Assert.Null(store.Add("P", new string('y', 40), Photos));
        Assert.Equal("The name has a character that cannot be used. Use letters, numbers and spaces.", store.Add("P", "bad\tname", Photos));
        Assert.Equal("There are already saved settings called 'invoices' for this printer. Choose another name.", store.Rename("P", new string('y', 40), "invoices"));
        Assert.Null(store.Rename("P", "Invoices", "invoices")); // only the case changes: allowed
    }

    [Fact]
    public void At_most_50_saved_settings_per_printer()
    {
        var store = NewStore();
        for (var i = 1; i <= 50; i++) Assert.Null(store.Add("P", $"S{i}", Invoices));
        Assert.Equal("This printer already has 50 saved settings. Delete one first.", store.Add("P", "S51", Invoices));
        Assert.Equal(50, NewStore().For("P").Count);
    }

    [Fact]
    public void One_default_per_printer_follows_rename_and_delete()
    {
        var store = NewStore();
        store.Add("P", "Invoices", Invoices);
        store.Add("P", "Photos", Photos);
        Assert.True(store.SetDefault("P", "photos"));
        Assert.Equal("Photos", store.DefaultFor("P"));
        store.SetDefault("P", "Invoices");
        Assert.Equal("Invoices", NewStore().DefaultFor("P")); // only one
        store.Rename("P", "Invoices", "Bills");
        Assert.Equal("Bills", store.DefaultFor("P"));
        store.Delete("P", "Bills");
        Assert.Null(store.DefaultFor("P"));
        Assert.False(store.SetDefault("P", "missing"));
        store.SetDefault("P", "Photos");
        store.SetDefault("P", null); // Remove default
        Assert.Null(NewStore().DefaultFor("P"));
    }

    [Fact]
    public void Printer_names_match_exactly_ignoring_case_and_missing_printers_keep_their_settings()
    {
        var store = NewStore();
        store.Add("Canon Office", "Invoices", Invoices);
        store.Add("Old printer that is gone", "Photos", Photos);
        Assert.Single(store.For("canon office"));
        Assert.Empty(store.For("Canon Office 2"));
        Assert.Empty(store.For("Canon"));
        // A printer that is not installed is never shown (the screen only asks for installed ones), but it is kept.
        store.Add("Canon Office", "More", Photos);
        var reloaded = NewStore();
        Assert.Single(reloaded.For("Old printer that is gone"));
        Assert.Contains("Old printer that is gone", reloaded.Printers);
    }

    [Fact]
    public void Last_used_options_are_kept_per_printer()
    {
        var store = NewStore();
        store.SetLastUsed("A", Invoices);
        store.SetLastUsed("B", Photos);
        var reloaded = NewStore();
        Assert.True(reloaded.LastUsed("a")!.SameOptions(Invoices));
        Assert.True(reloaded.LastUsed("B")!.SameOptions(Photos));
        Assert.Null(reloaded.LastUsed("C"));
    }

    [Fact]
    public void Old_global_last_options_move_to_their_printer_once_without_losing_them()
    {
        var old = new AppSettings
        {
            PrinterName = "Konica", Copies = 3, Duplex = DuplexMode.ShortEdge, Colour = ColourMode.BlackAndWhite, FixedPaperName = "A4",
            Scaling = ScalingMode.ActualSize, CompatibilityMode = true, PdfOutputFolder = @"C:\Out",
        };
        var store = NewStore();
        store.MigrateOldOptions(old);
        var moved = NewStore().LastUsed("Konica")!;
        Assert.Equal((3, DuplexMode.ShortEdge, ColourMode.BlackAndWhite, "A4", ScalingMode.ActualSize, RenderMode.Bitmap300, @"C:\Out"),
            (moved.Copies, moved.Duplex, moved.Colour, moved.FixedPaperName, moved.Scaling, moved.Render, moved.PdfOutputFolder));

        // Only once: later options are not overwritten by the old values again.
        var again = NewStore();
        again.SetLastUsed("Konica", Photos);
        again.MigrateOldOptions(old);
        Assert.True(NewStore().LastUsed("Konica")!.SameOptions(Photos));
        Assert.Equal(3, old.Copies); // settings.json values themselves are untouched
    }

    [Fact]
    public void A_crash_between_writing_the_temp_file_and_replacing_keeps_the_old_file()
    {
        var store = NewStore();
        store.Add("P", "Invoices", Invoices);
        var before = File.ReadAllText(PathOf);

        store.ReplaceForTests = (_, _, _) => throw new IOException("power cut");
        Assert.Null(store.Add("P", "Photos", Photos)); // added in memory; the save failed
        Assert.Equal(before, File.ReadAllText(PathOf));
        Assert.True(File.Exists(PathOf + ".tmp"));      // the half-done temp file is left behind ...
        Assert.Equal(["Invoices"], NewStore().For("P").Select(s => s.Name)); // ... and ignored on start

        store.ReplaceForTests = null;
        Assert.True(store.Save());
        Assert.Equal(["Invoices", "Photos"], NewStore().For("P").Select(s => s.Name));
        Assert.True(File.Exists(store.BackupPath)); // one previous copy kept as presets.bak.json
        Assert.Contains("Invoices", File.ReadAllText(store.BackupPath));
    }

    [Fact]
    public void Disk_problems_are_told_once_and_the_settings_stay_in_memory()
    {
        var store = NewStore();
        var messages = new List<string>();
        store.Problem += messages.Add;
        store.ReplaceForTests = (_, _, _) => throw new UnauthorizedAccessException("read-only");
        store.Add("P", "A", Invoices);
        store.Add("P", "B", Photos);
        store.SetLastUsed("P", Photos);
        Assert.Equal([PresetMessages.SaveFailed], messages);
        Assert.Equal(["A", "B"], store.For("P").Select(s => s.Name));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"schemaVersion\": 1, \"printers\": [ {\"printer\": \"P\", \"settings\": [ {\"name\": \"A\", \"choices\": {\"copies\": \"two\"}} ] } ] }")]
    [InlineData("{\"schemaVersion\": 1, \"printers\": 5}")]
    [InlineData("")]
    [InlineData("null")]
    public void An_unreadable_file_is_kept_as_a_copy_and_the_app_starts_with_none(string content)
    {
        File.WriteAllText(PathOf, content);
        var store = NewStore();
        Assert.Equal(PresetMessages.FileUnreadable, store.LoadWarning);
        Assert.Equal(0, store.Count);
        Assert.False(File.Exists(PathOf));
        var bad = Assert.Single(Directory.GetFiles(_dir.Path, "presets.bad-*.json"));
        Assert.Equal(content, File.ReadAllText(bad));
        store.Add("P", "New", Invoices); // and it keeps working
        Assert.Single(NewStore().For("P"));
    }

    [Fact]
    public void A_newer_schema_version_is_treated_as_unreadable_and_never_overwritten()
    {
        var newer = "{\"schemaVersion\": 2, \"printers\": []}";
        File.WriteAllText(PathOf, newer);
        var store = NewStore();
        Assert.Equal(PresetMessages.FileUnreadable, store.LoadWarning);
        store.Add("P", "New", Invoices);
        Assert.Equal(newer, File.ReadAllText(Assert.Single(Directory.GetFiles(_dir.Path, "presets.bad-*.json"))));
    }

    [Fact]
    public void Unknown_fields_from_a_newer_version_are_kept_when_saving()
    {
        File.WriteAllText(PathOf, """
            {"schemaVersion": 1, "futureFlag": {"a": 1},
             "printers": [ {"printer": "P", "trays": ["Tray 2"],
               "settings": [ {"name": "A", "colourProfile": "warm", "choices": {"copies": 2, "staple": true}} ] } ] }
            """);
        var store = NewStore();
        Assert.Null(store.LoadWarning);
        store.Add("P", "B", Photos);
        store.Update("P", "A", Invoices);
        var saved = File.ReadAllText(PathOf);
        Assert.Contains("futureFlag", saved);
        Assert.Contains("trays", saved);
        Assert.Contains("colourProfile", saved);
        Assert.Contains("staple", saved);
    }

    [Fact]
    public void Invalid_entries_in_the_own_file_are_dropped_and_the_rest_kept()
    {
        File.WriteAllText(PathOf, """
            {"schemaVersion": 1, "printers": [ {"printer": "P", "default": "Gone",
               "settings": [ {"name": "Good", "choices": {"copies": 2}}, {"name": "", "choices": {}}, {"name": "Neg", "choices": {"copies": -4}},
                             {"name": "good", "choices": {"copies": 3}} ] } ] }
            """);
        var store = NewStore();
        Assert.Null(store.LoadWarning);
        Assert.Equal(["Good"], store.For("P").Select(s => s.Name));
        Assert.Null(store.DefaultFor("P")); // a default that points at nothing is dropped
    }
}

public class PresetImportTests : IDisposable
{
    private readonly TempFolder _dir = new();
    public void Dispose() => _dir.Dispose();

    private PresetStore NewStore()
    {
        var store = new PresetStore(_dir.File("presets.json"));
        store.Load();
        return store;
    }

    private string Write(string name, string text) { var p = _dir.File(name); File.WriteAllText(p, text); return p; }

    private static string Entry(string name, string choices = "{\"copies\": 2}") => $"{{\"name\": {JsonSerializer.Serialize(name)}, \"choices\": {choices}}}";
    private static string File1(params (string Printer, string[] Entries)[] printers) =>
        "{\"schemaVersion\": 1, \"printers\": [" + string.Join(",", printers.Select(p =>
            $"{{\"printer\": {JsonSerializer.Serialize(p.Printer)}, \"settings\": [{string.Join(",", p.Entries)}]}}")) + "]}";

    [Fact]
    public void Export_then_delete_all_then_import_brings_everything_back()
    {
        var store = NewStore();
        store.Add("Canon", "Invoices", new PrintChoices { Copies = 2, Duplex = DuplexMode.LongEdge, Colour = ColourMode.BlackAndWhite });
        store.Add("Canon", "Photos", new PrintChoices { Scaling = ScalingMode.ActualSize });
        store.Add("Print to PDF", "Archive", new PrintChoices { PdfOutputFolder = @"C:\Archive" });
        store.SetDefault("Canon", "Invoices");
        store.SetLastUsed("Canon", new PrintChoices { Copies = 9 });
        var export = store.Export();
        Assert.Contains("\"Invoices\"", export);
        Assert.Contains("\"BlackAndWhite\"", export); // readable words, not numbers
        Assert.DoesNotContain("lastUsed", export);    // only saved settings are exported

        var path = Write("export.json", export);
        foreach (var p in new[] { "Canon", "Print to PDF" })
            foreach (var s in store.For(p).ToList()) store.Delete(p, s.Name);
        Assert.Equal(0, store.Count);

        var plan = store.PlanImport(path, out var message)!;
        Assert.Null(message);
        Assert.Equal("3 saved settings for 2 printers.", plan.Summary);
        Assert.Equal(3, store.ApplyImport(plan, ImportDuplicates.KeepBoth));
        Assert.Equal(["Invoices", "Photos"], store.For("Canon").Select(s => s.Name));
        Assert.Equal("Invoices", store.DefaultFor("Canon"));
        Assert.Equal(@"C:\Archive", store.Get("Print to PDF", "Archive")!.Choices.PdfOutputFolder);
    }

    [Fact]
    public void Duplicates_can_be_kept_both_replaced_or_skipped_and_the_summary_says_how_many()
    {
        var store = NewStore();
        store.Add("Canon", "Invoices", new PrintChoices { Copies = 1 });
        var path = Write("in.json", File1(("Canon", [Entry("invoices", "{\"copies\": 5}"), Entry("New")]), ("Konica", [Entry("A")])));
        var plan = store.PlanImport(path, out _)!;
        Assert.Equal("3 saved settings for 2 printers. 1 already exists.", plan.Summary);

        Assert.Equal(1, NewStoreWith(store, plan, ImportDuplicates.Skip));
        store.ApplyImport(store.PlanImport(path, out _)!, ImportDuplicates.Replace);
        Assert.Equal(5, store.Get("Canon", "Invoices")!.Choices.Copies);
        Assert.Equal("Invoices", store.Get("Canon", "Invoices")!.Name); // the existing name is kept

        store.ApplyImport(store.PlanImport(path, out _)!, ImportDuplicates.KeepBoth);
        Assert.Contains("invoices (2)", store.For("Canon").Select(s => s.Name));
        Assert.Contains("New (2)", store.For("Canon").Select(s => s.Name));
    }

    private int NewStoreWith(PresetStore store, ImportPlan plan, ImportDuplicates mode)
    {
        var before = store.Count;
        store.ApplyImport(plan, mode);
        return store.Count - before - 1; // Skip: "Invoices" not added; "New" and "A" added -> 2 - 1
    }

    public static TheoryData<string, string> WholeFileRejected => new()
    {
        { "not json", "this is not json {" },
        { "array root", "[1,2,3]" },
        { "wrong schema", "{\"schemaVersion\": 7, \"printers\": []}" },
        { "no schema", "{\"printers\": []}" },
        { "wrong type", File1(("P", [Entry("A", "{\"copies\": \"two\"}")])) },
        { "unknown enum", File1(("P", [Entry("A", "{\"duplex\": \"Triple\"}")])) },
        { "enum as number", File1(("P", [Entry("A", "{\"duplex\": 1}")])) },
        { "deep nesting", "{\"schemaVersion\": 1, \"printers\": [], \"x\": " + new string('[', 5000) + new string(']', 5000) + "}" },
        { "comment", "{\"schemaVersion\": 1, /* hi */ \"printers\": []}" },
    };

    [Theory]
    [MemberData(nameof(WholeFileRejected))]
    public void Not_valid_files_are_rejected_whole_and_change_nothing(string what, string text)
    {
        var store = NewStore();
        store.Add("P", "Mine", new PrintChoices());
        var before = File.ReadAllText(store.FilePath);
        var plan = store.PlanImport(Write("bad.json", text), out var message);
        Assert.Null(plan);
        Assert.Equal(PresetMessages.ImportNotValid, message);
        Assert.Equal(before, File.ReadAllText(store.FilePath));
        Assert.True(what.Length > 0);
    }

    [Fact]
    public void A_huge_file_is_rejected_before_it_is_read()
    {
        var store = NewStore();
        var path = _dir.File("huge.json");
        using (var f = new FileStream(path, FileMode.Create)) f.SetLength(PresetStore.MaxImportBytes + 1);
        Assert.Null(store.PlanImport(path, out var message));
        Assert.Equal(PresetMessages.ImportTooBig, message);
    }

    [Fact]
    public void Ten_thousand_entries_are_rejected_without_crashing()
    {
        var store = NewStore();
        var entries = Enumerable.Range(0, 10_000).Select(i => "{\"name\":\"S" + i + "\",\"choices\":{}}");
        var text = "{\"schemaVersion\":1,\"printers\":[{\"printer\":\"P\",\"settings\":[" + string.Join(",", entries) + "]}]}";
        Assert.True(Encoding.UTF8.GetByteCount(text) < PresetStore.MaxImportBytes); // small enough to read, too many entries
        Assert.Null(store.PlanImport(Write("many.json", text), out var message));
        Assert.Equal(PresetMessages.ImportTooMany(500), message);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Bad_entries_are_left_out_one_by_one_and_never_written()
    {
        var store = NewStore();
        var text = File1(
            ("Canon", [
                Entry("Good", "{\"copies\": 3, \"duplex\": \"LongEdge\", \"pdfOutputFolder\": \"D:\\\\PDFs\\\\Out\"}"),
                Entry("Negative", "{\"copies\": -1}"),
                Entry("Huge", "{\"copies\": 1000000}"),
                Entry("Zero", "{\"copies\": 0}"),
                Entry("Relative", "{\"pdfOutputFolder\": \"..\\\\..\\\\Windows\"}"),
                Entry("Dots", "{\"pdfOutputFolder\": \"C:\\\\PDFs\\\\..\\\\Windows\"}"),
                Entry("Device", "{\"pdfOutputFolder\": \"C:\\\\PDFs\\\\CON\"}"),
                Entry("DeviceExt", "{\"pdfOutputFolder\": \"C:\\\\x\\\\nul.txt\"}"),
                Entry("Network", "{\"pdfOutputFolder\": \"\\\\\\\\server\\\\share\"}"),
                Entry("Raw", "{\"pdfOutputFolder\": \"\\\\\\\\?\\\\C:\\\\x\"}"),
                Entry("NoDrive", "{\"pdfOutputFolder\": \"PDFs\"}"),
                Entry("Stream", "{\"pdfOutputFolder\": \"C:\\\\x:stream\"}"),
                Entry("Paper", "{\"fixedPaperName\": \"\"}"),
                Entry("", "{}"),
                Entry(new string('n', 41), "{}"),
                Entry("Tab\there", "{}"),
                Entry("good", "{}"), // duplicate name in the file
                "{\"name\": \"NoChoices\"}",
                "{\"choices\": {}}",
            ]),
            ("", [Entry("NoPrinter")]),
            ("Bad\u0001printer", [Entry("X")]));
        var plan = store.PlanImport(Write("mixed.json", text), out var message)!;
        Assert.Null(message);
        Assert.Equal(["Good"], plan.Entries.Select(e => e.Setting.Name));
        Assert.Equal("1 saved setting for 1 printer. 20 were left out because they are not valid.", plan.Summary);
        store.ApplyImport(plan, ImportDuplicates.KeepBoth);
        var reloaded = NewStore();
        Assert.Equal(["Good"], reloaded.For("Canon").Select(s => s.Name));
        Assert.Equal(@"D:\PDFs\Out", reloaded.Get("Canon", "Good")!.Choices.PdfOutputFolder);
    }

    [Theory]
    [InlineData(@"C:\PDFs", true)]
    [InlineData(@"D:\My Documents\FolderToPaper PDFs", true)]
    [InlineData(@"C:\", true)]
    [InlineData(@"PDFs", false)]
    [InlineData(@"..\x", false)]
    [InlineData(@"C:\a\..\b", false)]
    [InlineData(@"C:\a\.\b", false)]
    [InlineData(@"\\server\share", false)]
    [InlineData(@"\\?\C:\x", false)]
    [InlineData(@"C:\a\LPT1", false)]
    [InlineData(@"C:\a\aux.pdf", false)]
    [InlineData(@"C:\a\b.", false)]
    [InlineData("C:\\a\\b\u0000c", false)]
    [InlineData(@"C:\a*b", false)]
    [InlineData(@"C:\a\\b", false)]
    [InlineData(@"C:/a/b", false)]
    public void Output_folder_must_be_an_absolute_local_path(string folder, bool ok) =>
        Assert.Equal(ok, PresetValidation.FolderOk(folder));
}

public class SavedSettingCheckTests
{
    private static PrinterCapabilities Caps(bool duplex = true, bool colour = true, int maxCopies = 999, params string[] papers) =>
        new(true, duplex ? [DuplexMode.LongEdge, DuplexMode.ShortEdge] : [], colour,
            (papers.Length == 0 ? ["A4", "A3"] : papers).Select(p => new PaperSizeInfo(p, 210, 297)).ToList(), [], maxCopies, false);

    private static readonly PrintChoices Wanted = new()
    {
        Copies = 5, Duplex = DuplexMode.LongEdge, Colour = ColourMode.Colour, FixedPaperName = "A3", Scaling = ScalingMode.ActualSize,
        Render = RenderMode.Bitmap300,
    };

    [Fact]
    public void A_printer_that_can_do_everything_changes_nothing()
    {
        var r = SavedSettingCheck.Apply(Wanted, Caps());
        Assert.Empty(r.Messages);
        Assert.True(r.Choices.SameOptions(Wanted));
    }

    [Fact]
    public void No_duplex_becomes_one_side_with_the_plain_message()
    {
        var r = SavedSettingCheck.Apply(Wanted, Caps(duplex: false));
        Assert.Equal(DuplexMode.None, r.Choices.Duplex);
        Assert.Equal(["These saved settings asked for both sides, but this printer cannot do that. One side will be used."], r.Messages);
    }

    [Fact]
    public void Only_the_other_edge_uses_that_edge()
    {
        var caps = Caps() with { DuplexModes = [DuplexMode.ShortEdge] };
        var r = SavedSettingCheck.Apply(Wanted, caps);
        Assert.Equal(DuplexMode.ShortEdge, r.Choices.Duplex);
        Assert.Equal(["These saved settings asked for both sides, flip on long edge, but this printer cannot do that. Both sides, flip on short edge will be used."], r.Messages);
    }

    [Fact]
    public void No_colour_becomes_black_and_white()
    {
        var r = SavedSettingCheck.Apply(Wanted, Caps(colour: false));
        Assert.Equal(ColourMode.BlackAndWhite, r.Choices.Colour);
        Assert.Equal(["These saved settings asked for colour, but this printer prints in black and white only. Black and white will be used."], r.Messages);
    }

    [Fact]
    public void Missing_paper_becomes_match_each_file()
    {
        var r = SavedSettingCheck.Apply(Wanted, Caps(papers: ["A4", "Letter"]));
        Assert.Null(r.Choices.FixedPaperName);
        Assert.Equal(["The paper 'A3' is not in this printer. Match each file will be used."], r.Messages);
    }

    [Fact]
    public void Copies_above_the_printer_limit_are_lowered_and_a_printer_without_copies_repeats_up_to_99()
    {
        var r = SavedSettingCheck.Apply(Wanted, Caps(maxCopies: 3));
        Assert.Equal(3, r.Choices.Copies);
        Assert.Equal(["These saved settings asked for 5 copies, but this printer can make at most 3. 3 copies will be used."], r.Messages);

        var repeat = SavedSettingCheck.Apply(Wanted with { Copies = 40 }, Caps(maxCopies: 1));
        Assert.Equal(40, repeat.Choices.Copies); // FolderToPaper repeats the pages
        Assert.Empty(repeat.Messages);
        Assert.Equal(99, SavedSettingCheck.Apply(Wanted with { Copies = 500 }, Caps(maxCopies: 1)).Choices.Copies);
    }

    [Fact]
    public void Everything_missing_at_once_gives_every_message_and_a_safe_result()
    {
        var r = SavedSettingCheck.Apply(Wanted with { Copies = 999 }, Caps(duplex: false, colour: false, maxCopies: 2, papers: ["Letter"]));
        Assert.Equal((2, DuplexMode.None, ColourMode.BlackAndWhite, (string?)null), (r.Choices.Copies, r.Choices.Duplex, r.Choices.Colour, r.Choices.FixedPaperName));
        Assert.Equal(4, r.Messages.Count);
        Assert.Equal(ScalingMode.ActualSize, r.Choices.Scaling); // what the printer can do stays
        Assert.Equal(RenderMode.Bitmap300, r.Choices.Render);
    }

    [Fact]
    public void Unknown_capabilities_keep_the_choices_but_never_more_copies_than_the_limit()
    {
        var r = SavedSettingCheck.Apply(Wanted, PrinterCapabilities.Unknown());
        Assert.Equal(DuplexMode.LongEdge, r.Choices.Duplex); // a failed driver read does not throw choices away
        Assert.Equal(5, r.Choices.Copies);
    }
}
