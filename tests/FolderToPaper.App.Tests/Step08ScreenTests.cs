using System.IO;
using FolderToPaper.App.Services;
using FolderToPaper.Core;
using FolderToPaper.Printing;

namespace FolderToPaper.App.Tests;

/// <summary>Step 08 on the main screen: the two tick boxes, the mixed list, the confirmation and "Preparing...".</summary>
public class Step08ScreenTests
{
    private static readonly string[] Mixed = ["a 1.pdf", "b 2.jpg", "c 3.docx", "d 4.tif", "e 10.xlsx", "f 11.pptx"];

    [Fact]
    public void Without_office_the_office_box_is_off_and_says_why() => Ui.Run(async () =>
    {
        using var s = new Screen(Mixed);
        s.Store.Save(new AppSettings { IncludeOffice = true }); // remembered from a PC that had Office
        s.Build();
        await s.ReadyAsync();
        Assert.False(s.Files.OfficeAvailable);
        Assert.False(s.Files.IncludeOffice);
        Assert.Equal("Needs Microsoft Office on this PC.", s.Files.OfficeUnavailableText);
        Assert.Equal(["a 1.pdf"], s.Files.Items.Select(i => i.Name));
        s.Files.IncludeOffice = true; // cannot be turned on
        Assert.False(s.Files.IncludeOffice);
    });

    [Fact]
    public void Unticked_boxes_list_pdfs_only_and_ticking_relists_and_is_remembered() => Ui.Run(async () =>
    {
        using var s = new Screen(Mixed) { Office = new FakeOfficeConverter() };
        s.Build();
        await s.ReadyAsync();
        Assert.True(s.Files.OfficeAvailable);
        Assert.Null(s.Files.OfficeUnavailableText);
        Assert.Equal(["a 1.pdf"], s.Files.Items.Select(i => i.Name));

        s.Files.IncludePictures = true;
        await Ui.Until(() => s.Files.Items.Count == 3 && !s.Files.IsBusy, "pictures listed");
        Assert.Equal(["a 1.pdf", "b 2.jpg", "d 4.tif"], s.Files.Items.Select(i => i.Name));
        s.Files.IncludeOffice = true;
        await Ui.Until(() => s.Files.Items.Count == 6 && !s.Files.IsBusy, "office listed");
        Assert.Equal(Mixed, s.Files.Items.Select(i => i.Name)); // one natural order for all kinds
        await Task.Delay(300); // settings are saved in the background
        var saved = s.Store.Load();
        Assert.True(saved.IncludePictures);
        Assert.True(saved.IncludeOffice);
    });

    [Fact]
    public void The_mixed_list_shows_pictures_and_office_files_in_plain_words() => Ui.Run(async () =>
    {
        using var s = new Screen(Mixed) { Office = new FakeOfficeConverter() };
        s.Build(new AppSettings { IncludePictures = true, IncludeOffice = true });
        await s.ReadyAsync();
        var picture = s.Item("b 2.jpg");
        Assert.Equal("Picture", picture.Paper);
        var office = s.Item("c 3.docx");
        Assert.Equal("?", office.PagesText);
        Assert.Equal("Set when printing", office.Paper);
        Assert.Equal(JobStatus.Waiting, office.Status);
        Assert.Contains("3 Office files: pages known when printing", s.Files.TotalsText);
        Assert.Equal("Print 6 files", s.Print.PrintButtonText); // the pages of Office files are not known yet
    });

    [Fact]
    public void The_confirmation_warns_that_office_paper_cannot_be_checked_first() => Ui.Run(async () =>
    {
        using var s = new Screen(Mixed) { Office = new FakeOfficeConverter() };
        s.Build(new AppSettings { IncludePictures = true, IncludeOffice = true });
        await s.ReadyAsync();
        s.Dialogs.Answers.Enqueue(1); // Cancel
        await s.Print.PrintCommand.ExecuteAsync(null);
        var ask = Assert.Single(s.Dialogs.Asked);
        Assert.Contains("and 3 Office files", ask.Message);
        Assert.Contains(ask.Points, p => p.StartsWith("The paper of the 3 Office files cannot be checked before printing."));
        Assert.Contains(ask.Points, p => p.StartsWith("Pictures print on this printer's own paper"));
        Assert.Equal(0, s.Engine.Count);
    });

    [Fact]
    public void Word_open_stops_print_with_a_plain_message_and_nothing_starts() => Ui.Run(async () =>
    {
        var office = new FakeOfficeConverter();
        office.UserOpen.Add(OfficeApp.Word);
        using var s = new Screen(Mixed) { Office = office };
        s.Build(new AppSettings { IncludeOffice = true });
        await s.ReadyAsync();
        await s.Print.PrintCommand.ExecuteAsync(null);
        var ask = Assert.Single(s.Dialogs.Asked);
        Assert.Equal("Word is open. Close Word, then press Print.", ask.Message);
        Assert.Equal(["OK"], ask.Buttons);
        Assert.False(s.Print.IsRunActive);
        Assert.Empty(office.Calls);
        Assert.Equal(0, s.Engine.Count);

        // Only Office files ticked: no "0 pages".
        office.UserOpen.Clear();
        foreach (var item in s.Files.Items) item.IsTicked = item.Kind == FileKind.Office;
        s.Dialogs.Answers.Enqueue(1);
        await s.Print.PrintCommand.ExecuteAsync(null);
        Assert.StartsWith("Print 3 files (3 Office files) on", s.Dialogs.Asked[^1].Message);
        office.UserOpen.Add(OfficeApp.Word);
        foreach (var item in s.Files.Items) item.IsTicked = true;

        // Word open does not matter when no Word file is ticked.
        foreach (var item in s.Files.Items.Where(i => i.Name.EndsWith(".docx"))) item.IsTicked = false;
        s.Dialogs.Answers.Enqueue(1);
        await s.Print.PrintCommand.ExecuteAsync(null);
        Assert.StartsWith("Print 3 files", s.Dialogs.Asked[^1].Message);
    });

    [Fact]
    public void A_mixed_folder_prints_and_office_files_show_preparing_first() => Ui.Run(async () =>
    {
        var office = new FakeOfficeConverter { Delay = TimeSpan.FromMilliseconds(400) };
        using var s = new Screen(Mixed) { Office = office };
        s.Build(new AppSettings { IncludePictures = true, IncludeOffice = true });
        await s.ReadyAsync();
        var docx = s.Item("c 3.docx");
        var details = new List<string>();
        docx.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(docx.Detail) && docx.Detail is { } d) details.Add(d + "/" + docx.StatusText); };
        await s.PrintAndWaitAsync();
        await Ui.Until(() => s.Print.Summary is not null, "finished", 20000);

        Assert.Equal(["Preparing.../Printing"], details);
        Assert.Equal(3, office.Calls.Count);
        Assert.Equal(6, s.Engine.Count);
        Assert.Equal(["a 1.pdf", "b 2.jpg", "c 3.docx", "d 4.tif", "e 10.xlsx", "f 11.pptx"],
            s.Engine.Requests.Select(r => r.DocumentName ?? Path.GetFileName(r.FilePath)));
        Assert.All(s.Files.Items, i => Assert.Equal(JobStatus.Printed, i.Status));
        Assert.Equal("1", docx.PagesText); // from the PDF Office made
        Assert.Empty(Directory.Exists(s.ConvertFolder) ? Directory.GetFiles(s.ConvertFolder) : []);
        var csv = File.ReadAllText(Directory.GetFiles(s.ReportsFolder, "*.csv").Single());
        Assert.Contains(",b 2.jpg,Picture,", csv);
        Assert.Contains(",c 3.docx,Office,", csv);
        Assert.Contains(",a 1.pdf,PDF,", csv);
    });

    [Fact]
    public void Word_opened_during_the_run_shows_a_banner_with_continue() => Ui.Run(async () =>
    {
        var office = new FakeOfficeConverter().Then(new ConvertResult(ConvertOutcome.OfficeOpen, OfficeApp.Word));
        using var s = new Screen("a.docx", "b.pdf") { Office = office };
        s.Build(new AppSettings { IncludeOffice = true });
        await s.ReadyAsync();
        var run = s.PrintAndWaitAsync(); // returns when the run ends
        await Ui.Until(() => s.Print.Banner == ViewModels.BannerKind.OfficeOpen, "banner");
        Assert.Equal("Word is open. Close Word, then press Continue.", s.Print.BannerText);
        Assert.True(s.Print.BannerShowsContinue);
        Assert.Equal("Continue", s.Print.BannerContinueText);
        s.Print.BannerContinueCommand.Execute(null);
        await run;
        await Ui.Until(() => s.Print.Summary is not null, "finished");
        Assert.Equal(JobStatus.Printed, s.Item("a.docx").Status);
    });

    [Fact]
    public async Task The_demo_office_writes_a_real_pdf_with_the_pages_in_its_name()
    {
        var bytes = DemoOfficeConverter.SimplePdf("Letter (copy)", 3);
        var path = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "demo-" + Guid.NewGuid().ToString("N")[..6] + ".pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        try
        {
            var info = await new FolderToPaper.Pdf.PdfiumInspector().InspectAsync(path);
            Assert.Equal(PdfProblem.None, info.Problem);
            Assert.Equal(3, info.PageCount);
            Assert.Equal("A4", PaperNames.Describe(info.PageSizes[0]));
        }
        finally { File.Delete(path); }
    }
}
