using System.IO;
using System.Text;
using FolderToPaper.Core;

namespace FolderToPaper.App.Tests;

public class InternationalNameTests
{
    /// <summary>Kannada, Hindi, Arabic (right-to-left), emoji, mixed scripts, a leading space, a space before the dot.</summary>
    private static readonly string[] Names =
    [
        "ಕನ್ನಡ ಸರಕುಪಟ್ಟಿ.pdf", "हिंदी बिल.pdf", "فاتورة رقم ٣.pdf", "🧾 receipt 😀.pdf", "mixed ಕ हि ع 😀 Ünïcödé İı.pdf",
        " leading space.pdf", "trailing space .pdf",
    ];

    [Fact]
    public void Names_in_every_script_go_through_the_list_confirmation_report_and_history() => Ui.Run(async () =>
    {
        using var s = new Screen(Names);
        s.Build();
        await s.ReadyAsync();
        Assert.Equal(Names.Order(NaturalComparer.Instance), s.Files.Items.Select(i => i.Name));
        Assert.All(s.Files.Items, i => Assert.Equal(JobStatus.Waiting, i.Status));

        await s.PrintAndWaitAsync();
        await Ui.Until(() => s.Print.Summary is not null, "finished");
        Assert.StartsWith($"Print {Names.Length} files", s.Dialogs.Asked[0].Message);
        Assert.All(s.Files.Items, i => Assert.Equal(JobStatus.Printed, i.Status));

        var csvPath = Directory.GetFiles(s.ReportsFolder, "*.csv").Single();
        var csv = File.ReadAllText(csvPath, Encoding.UTF8);
        var html = File.ReadAllText(Path.ChangeExtension(csvPath, ".html"), Encoding.UTF8);
        foreach (var name in Names)
        {
            Assert.Contains(name, csv);  // as is (UTF-8 with BOM)
            Assert.Contains(name, html); // readable letters, not codes
        }
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(csvPath)[..3]);

        // Saved files always use invariant formats, whatever the culture (ISO dates, Gregorian years, "." decimals).
        var year = DateTime.UtcNow.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.StartsWith(year + "-", Path.GetFileName(csvPath));
        foreach (var saved in new[] { "history.jsonl", "journal.last.jsonl" })
        {
            var text = File.ReadAllText(Path.Combine(s.Data, saved));
            Assert.Matches("\"" + year + @"-\d\d-\d\dT\d\d:\d\d:\d\d", text);
            Assert.DoesNotMatch(@"[\u0660-\u0669]", text.Replace("٣", "")); // no Arabic-Indic digits (the file name has one on purpose)
        }

        await s.Vm.History.LoadAsync();
        var run = Assert.Single(s.Vm.History.Runs);
        Assert.True(run.HasReport);
        Assert.Contains($"{Names.Length} printed", run.CountsText);
    });
}

public class PaperListTests
{
    [Fact]
    public void The_list_is_updated_in_place_so_a_kept_choice_is_never_removed()
    {
        var list = new System.Collections.ObjectModel.ObservableCollection<string> { "Match each file" };
        var removed = new List<string>();
        list.CollectionChanged += (_, e) =>
        {
            if (e.Action is System.Collections.Specialized.NotifyCollectionChangedAction.Remove or System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                removed.AddRange(e.OldItems?.Cast<string>() ?? ["(all)"]);
        };

        ViewModels.PrintViewModel.SyncInPlace(list, ["Match each file", "A4", "A3", "Letter"]);
        Assert.Equal(["Match each file", "A4", "A3", "Letter"], list);
        ViewModels.PrintViewModel.SyncInPlace(list, ["Match each file", "Letter", "A4", "Legal"]);
        Assert.Equal(["Match each file", "Letter", "A4", "Legal"], list);
        ViewModels.PrintViewModel.SyncInPlace(list, ["Match each file"]);
        Assert.Equal(["Match each file"], list);

        Assert.DoesNotContain("Match each file", removed);
        Assert.DoesNotContain("(all)", removed);
    }
}
