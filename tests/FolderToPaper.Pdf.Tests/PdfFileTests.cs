using System.Diagnostics;
using FolderToPaper.Core;
using F = FolderToPaper.Tools.FixtureMaker;

namespace FolderToPaper.Pdf.Tests;

// These tests measure the memory of the whole test process, so no other test may run beside them.
[CollectionDefinition("pdfium-memory", DisableParallelization = true)]
public class PdfiumMemoryCollection;

[Collection("pdfium-memory")]
public class PdfFileTests : IClassFixture<FixtureFolder>
{
    private readonly FixtureFolder _fx;

    public PdfFileTests(FixtureFolder fx) => _fx = fx;

    private static long PrivateBytes()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var p = Process.GetCurrentProcess();
        p.Refresh();
        return p.PrivateMemorySize64;
    }

    /// <summary>The smallest growth in MB of three equal rounds: a leak grows in every round, warming up only in the first.</summary>
    private static double SmallestGrowthMb(Action round)
    {
        var smallest = double.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            var before = PrivateBytes();
            round();
            smallest = Math.Min(smallest, (PrivateBytes() - before) / 1048576.0);
        }
        return smallest;
    }

    [Fact]
    public void Open_reads_page_sizes_and_close_releases_the_handle()
    {
        var before = PdfFile.OpenDocuments;
        using (var pdf = PdfFile.Open(_fx.File(F.MixedA4A3), out var problem))
        {
            Assert.NotNull(pdf);
            Assert.Equal(PdfProblem.None, problem);
            Assert.Equal(2, pdf!.PageCount);
            Assert.InRange(pdf.PageSizes[1].HeightMm, 419, 421);
            Assert.Equal(before + 1, PdfFile.OpenDocuments);
        }
        Assert.Equal(before, PdfFile.OpenDocuments);
    }

    [Theory]
    [InlineData(F.Empty, PdfProblem.EmptyFile)]
    [InlineData(F.Damaged, PdfProblem.Damaged)]
    [InlineData(F.UserPassword, PdfProblem.NeedsPassword)]
    [InlineData("missing.pdf", PdfProblem.NotFound)]
    public void Open_problems_return_null_and_leave_nothing_open(string name, PdfProblem expected)
    {
        var before = PdfFile.OpenDocuments;
        Assert.Null(PdfFile.Open(_fx.File(name), out var problem));
        Assert.Equal(expected, problem);
        Assert.Equal(before, PdfFile.OpenDocuments);
    }

    [Fact]
    public void Opening_and_closing_1000_times_keeps_memory_flat()
    {
        var path = _fx.File(F.Pages20);
        for (var i = 0; i < 50; i++) PdfFile.Open(path, out _)!.Dispose(); // warm up
        var growthMb = SmallestGrowthMb(() =>
        {
            for (var i = 0; i < 1000; i++)
            {
                using var pdf = PdfFile.Open(path, out _);
                Assert.NotNull(pdf);
            }
        });
        Assert.Equal(0, PdfFile.OpenDocuments);
        Assert.True(growthMb < 5, $"private memory grew {growthMb:0.0} MB in every round of 1,000 open/close");
    }

    [Fact]
    public void Rendering_300_pages_keeps_memory_flat()
    {
        using var pdf = PdfFile.Open(_fx.File(F.Numbered20), out _)!;
        for (var i = 0; i < 20; i++) pdf.RenderGray(i % 20, 300, 424);
        var growthMb = SmallestGrowthMb(() =>
        {
            for (var i = 0; i < 300; i++)
                Assert.NotNull(pdf.RenderGray(i % 20, 300, 424));
        });
        Assert.True(growthMb < 5, $"private memory grew {growthMb:0.0} MB in every round of 300 renders");
    }

    [Fact]
    public void Rendered_page_has_ink_and_different_pages_look_different()
    {
        using var pdf = PdfFile.Open(_fx.File(F.Numbered20), out _)!;
        var one = pdf.RenderGray(0, 100, 141)!;
        var two = pdf.RenderGray(1, 100, 141)!;
        Assert.Contains(one, p => p < 100);
        Assert.NotEqual(one, two);
    }

    [Fact]
    public void Bad_page_or_size_is_refused_not_thrown()
    {
        using var pdf = PdfFile.Open(_fx.File(F.A4), out _)!;
        Assert.False(pdf.RenderBitmap(5, 10, 10, 0, false, false, (_, _) => { }));
        Assert.False(pdf.RenderBitmap(0, 0, 10, 0, false, false, (_, _) => { }));
        Assert.False(pdf.RenderToDevice(-1, IntPtr.Zero, 0, 0, 10, 10, 0, false));
        Assert.Null(pdf.RenderGray(3, 10, 10));
    }

    [Fact]
    public void Grayscale_render_has_no_colour()
    {
        using var pdf = PdfFile.Open(_fx.File(F.Colour), out _)!;
        double ColourSpread(bool gray)
        {
            double spread = 0;
            unsafe
            {
                pdf.RenderBitmap(0, 60, 85, 0, gray, false, (buffer, stride) =>
                {
                    for (var y = 0; y < 85; y++)
                    {
                        var row = (byte*)buffer + (long)y * stride;
                        for (var x = 0; x < 60; x++)
                        {
                            var p = row + x * 4;
                            spread += Math.Max(p[0], Math.Max(p[1], p[2])) - Math.Min(p[0], Math.Min(p[1], p[2]));
                        }
                    }
                });
            }
            return spread / (60 * 85);
        }
        Assert.True(ColourSpread(false) > 50);
        Assert.True(ColourSpread(true) < 1);
    }
}
