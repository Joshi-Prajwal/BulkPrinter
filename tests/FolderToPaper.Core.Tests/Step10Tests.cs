using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

public class Step10ItemTests
{
    [Theory]
    [InlineData(0x00400000, true)]  // recall on data access (OneDrive online-only)
    [InlineData(0x00040000, true)]  // recall on open
    [InlineData(0x00001000, true)]  // offline
    [InlineData(0x00400020, true)]  // with Archive
    [InlineData(0x00000020, false)] // Archive only
    [InlineData(0x00080000, false)] // pinned (always keep on this device): the content is here
    [InlineData(0x00000000, false)]
    public void Cloud_only_files_are_found_from_their_attributes(int attributes, bool notHere) =>
        Assert.Equal(notHere, CloudFiles.IsNotOnThisPc((FileAttributes)attributes));

    [Fact]
    public void A_cloud_only_file_is_left_out_unticked_and_says_why()
    {
        var item = new PrintJobItem(@"C:\Users\x\OneDrive\a.pdf", "a.pdf", DateTime.Now);
        item.MarkNotOnThisPc();
        Assert.Equal(JobStatus.Skipped, item.Status);
        Assert.False(item.IsTicked);
        Assert.False(item.CanTick);
        item.IsTicked = true;
        Assert.False(item.IsTicked);
        Assert.Equal("Not on this PC yet (OneDrive)", item.Detail);
        Assert.False(item.IsInspected); // its content was never read
        Assert.DoesNotContain(item, RunPlan.FromTicked([item], T.Settings).Items);
    }

    [Fact]
    public void A_file_that_took_too_long_says_so_plainly()
    {
        var item = new PrintJobItem(@"C:\x\slow.pdf", "slow.pdf", DateTime.Now);
        item.Apply(PdfInfo.Failed(PdfProblem.TimedOut));
        Assert.Equal(JobStatus.CannotOpen, item.Status);
        Assert.Equal("This file took too long to open, so it cannot be printed. It may be damaged.", item.ErrorText);
    }

    [Fact]
    public void PowerPoint_slides_show_their_size_and_that_they_fit_the_paper()
    {
        var slides = new PrintJobItem(@"C:\x\talk.pptx", "talk.pptx", DateTime.Now);
        slides.Apply(new PdfInfo(4, Enumerable.Repeat(new PageSize(338.7, 190.5), 4).ToList(), PdfProblem.None));
        Assert.Equal("339 x 190 mm (fits the paper)", slides.Paper);
        var letter = new PrintJobItem(@"C:\x\letter.docx", "letter.docx", DateTime.Now);
        letter.Apply(new PdfInfo(1, [new PageSize(210, 297)], PdfProblem.None));
        Assert.Equal("A4", letter.Paper);
        var pdf = new PrintJobItem(@"C:\x\odd.pdf", "odd.pdf", DateTime.Now);
        pdf.Apply(new PdfInfo(1, [new PageSize(338.7, 190.5)], PdfProblem.None));
        Assert.Equal("339 x 190 mm", pdf.Paper); // PDFs are not fitted: unchanged
    }
}
