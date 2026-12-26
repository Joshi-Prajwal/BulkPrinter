using System.Globalization;
using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

public class JobListTests
{
    private static readonly PageSize A4 = new(210, 297);
    private static readonly PageSize A3 = new(297, 420);
    private static readonly PageSize Odd = new(210, 330);

    private static PrintJobItem Item(string name, PdfInfo? info = null, DateTime? date = null)
    {
        var item = new PrintJobItem(@"C:\x\" + name, name, date ?? new DateTime(2026, 1, 1));
        if (info is not null)
            item.Apply(info);
        return item;
    }

    private static PdfInfo Pages(params PageSize[] sizes) => new(sizes.Length, sizes, PdfProblem.None);

    [Fact]
    public void New_file_is_ticked_and_waiting()
    {
        var item = Item("a.pdf");
        Assert.True(item.IsTicked);
        Assert.Equal("Waiting", item.StatusText);
        Assert.Equal("", item.PagesText);
    }

    [Fact]
    public void Damaged_file_cannot_open_and_cannot_be_ticked()
    {
        var item = Item("bad.pdf", PdfInfo.Failed(PdfProblem.Damaged));
        Assert.Equal(JobStatus.CannotOpen, item.Status);
        Assert.Equal("Cannot open this file", item.StatusText);
        Assert.False(item.IsTicked);
        Assert.False(item.CanTick);
        item.IsTicked = true;
        Assert.False(item.IsTicked);
        Assert.True(item.IsProblem);
    }

    [Theory]
    [InlineData(PdfProblem.EmptyFile)]
    [InlineData(PdfProblem.NoAccess)]
    [InlineData(PdfProblem.NotFound)]
    [InlineData(PdfProblem.TimedOut)]
    public void Other_problems_also_cannot_open(PdfProblem problem)
    {
        var item = Item("x.pdf", PdfInfo.Failed(problem));
        Assert.Equal("Cannot open this file", item.StatusText);
        Assert.False(item.IsTicked);
    }

    [Fact]
    public void Password_file_needs_a_password_and_is_unticked()
    {
        var item = Item("secret.pdf", PdfInfo.Failed(PdfProblem.NeedsPassword));
        Assert.Equal("Needs a password", item.StatusText);
        Assert.False(item.IsTicked);
        Assert.False(item.CanTick);
    }

    [Fact]
    public void Paper_column_shows_name_mixed_or_size()
    {
        Assert.Equal("A4", Item("a", Pages(A4, A4)).Paper);
        Assert.Equal("Mixed", Item("b", Pages(A4, A3)).Paper);
        Assert.Equal("210 x 330 mm", Item("c", Pages(Odd)).Paper);
        Assert.Equal("A4", Item("d", Pages(new PageSize(297.5, 210.4))).Paper); // landscape, within 3 mm
        Assert.Equal("Letter", Item("e", Pages(new PageSize(215.9, 279.4))).Paper);
        Assert.Equal("-", Item("f", PdfInfo.Failed(PdfProblem.Damaged)).Paper);
    }

    [Fact]
    public void Accessible_text_reads_name_pages_paper_status()
    {
        Assert.Equal("a.pdf, 2 pages, A4, Waiting", Item("a.pdf", Pages(A4, A4)).AccessibleText);
        Assert.Equal("b.pdf, 1 page, A3, Waiting", Item("b.pdf", Pages(A3)).AccessibleText);
        Assert.Equal("c.pdf, pages not known, paper not known, Needs a password",
            Item("c.pdf", PdfInfo.Failed(PdfProblem.NeedsPassword)).AccessibleText);
    }

    [Fact]
    public void Totals_count_pages_of_ticked_files_only()
    {
        var items = new[]
        {
            Item("1", Pages(A4, A4, A4)),
            Item("2", Pages(A4, A3)),
            Item("3", Pages(Odd)),
            Item("4", PdfInfo.Failed(PdfProblem.Damaged)),
            Item("5", PdfInfo.Failed(PdfProblem.NeedsPassword)),
            Item("6"), // not read yet
        };
        var t = JobList.Totals(items);
        Assert.Equal(new JobTotals(Files: 6, Ticked: 4, PagesTicked: 6, PaperSizes: 3, Problems: 2), t);

        items[0].IsTicked = false;
        t = JobList.Totals(items);
        Assert.Equal(3, t.Ticked);
        Assert.Equal(3, t.PagesTicked);
        Assert.Equal(3, t.PaperSizes); // paper sizes count every readable file, ticked or not
    }

    [Fact]
    public void Totals_text_is_plain_and_says_ticked_only()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("en-GB");
        try
        {
            Assert.Equal("500 files, 4,213 pages to print (ticked files only), 3 paper sizes, 2 problems",
                new JobTotals(500, 498, 4213, 3, 2).Describe());
            Assert.Equal("1 file, 1 page to print (ticked files only), 1 paper size, 0 problems",
                new JobTotals(1, 1, 1, 1, 0).Describe());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Select_all_skips_files_that_cannot_be_ticked_and_select_none_clears()
    {
        var items = new[] { Item("1", Pages(A4)), Item("2", PdfInfo.Failed(PdfProblem.Damaged)), Item("3", Pages(A4)) };
        JobList.SelectNone(items);
        Assert.All(items, i => Assert.False(i.IsTicked));
        JobList.SelectAll(items);
        Assert.Equal([true, false, true], items.Select(i => i.IsTicked));
    }

    [Fact]
    public void Tick_changes_raise_property_changed()
    {
        var item = Item("1", Pages(A4));
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        item.IsTicked = false;
        Assert.Contains(nameof(PrintJobItem.IsTicked), changed);
    }

    [Fact]
    public void Sort_by_name_is_natural_and_by_date_is_oldest_first()
    {
        var items = new[]
        {
            Item("file10.pdf", date: new DateTime(2026, 3, 1)),
            Item("file2.pdf", date: new DateTime(2026, 1, 1)),
            Item("File1.pdf", date: new DateTime(2026, 2, 1)),
        };
        Assert.Equal(["File1.pdf", "file2.pdf", "file10.pdf"], JobList.Sort(items, SortOrder.Name).Select(i => i.Name));
        Assert.Equal(["file2.pdf", "File1.pdf", "file10.pdf"], JobList.Sort(items, SortOrder.Date).Select(i => i.Name));
    }
}
