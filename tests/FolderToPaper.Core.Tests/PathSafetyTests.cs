using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

/// <summary>Step 10, E4: device names, \\?\ paths, alternate data streams, junctions, very long paths.</summary>
public sealed class PathSafetyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "paths-" + Guid.NewGuid().ToString("N")[..8]);
    public PathSafetyTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(@"\\?\" + _dir, true); } catch (IOException) { } }

    [Theory]
    [InlineData("CON.pdf", true)]
    [InlineData("con.PDF", true)]
    [InlineData("NUL.jpg", true)]
    [InlineData("COM1.pdf", true)]
    [InlineData("LPT9.tar.pdf", true)]
    [InlineData("CON .pdf", true)]
    [InlineData("CONSOLE.pdf", false)]
    [InlineData("icon.pdf", false)]
    [InlineData("COM10.pdf", false)]
    [InlineData("normal.pdf", false)]
    public void Device_names_are_recognised(string name, bool device) => Assert.Equal(device, SafePath.IsDeviceName(name));

    [Fact]
    public void Device_named_files_are_listed_and_opened_as_files_and_outputs_never_get_device_names()
    {
        File.WriteAllText(@"\\?\" + Path.Combine(_dir, "CON.pdf"), "%PDF-1.4 real file");
        File.WriteAllText(Path.Combine(_dir, "normal.pdf"), "x");
        var found = FolderScanner.Find(_dir, false).Files.Select(f => f.RelativeName).Order().ToList();
        Assert.Equal(["CON.pdf", "normal.pdf"], found);

        var open = SafePath.ForOpen(Path.Combine(_dir, "CON.pdf"));
        Assert.StartsWith(@"\\?\", open);
        Assert.Equal("%PDF-1.4 real file", File.ReadAllText(open));
        Assert.NotNull(FileStamp.Read(Path.Combine(_dir, "CON.pdf")));
        Assert.Equal(Path.Combine(_dir, "normal.pdf"), SafePath.ForOpen(Path.Combine(_dir, "normal.pdf"))); // unchanged
        Assert.Equal(@"\\?\UNC\server\share\NUL.pdf", SafePath.ForOpen(@"\\server\share\NUL.pdf"));

        var names = new PdfOutputNames(Path.Combine(_dir, "out"), _ => false);
        Assert.EndsWith(@"\CON_.pdf", names.For(Path.Combine(_dir, "CON.pdf")));
    }

    [Fact]
    public void Alternate_data_streams_are_never_listed_as_files()
    {
        var file = Path.Combine(_dir, "a.pdf");
        File.WriteAllText(file, "x");
        File.WriteAllText(file + ":hidden.pdf", "a stream, not a file");
        Assert.Equal(["a.pdf"], FolderScanner.Find(_dir, false).Files.Select(f => f.RelativeName));
    }

    [Fact]
    public void Extended_and_very_long_paths_are_scanned()
    {
        var deep = Path.Combine(_dir, string.Join("\\", Enumerable.Repeat("a folder with a long name 0123456789", 9)));
        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(deep, "deep.pdf"), "x");
        Assert.True(Path.Combine(deep, "deep.pdf").Length > 300);
        Assert.Single(FolderScanner.Find(_dir, true).Files);
        Assert.Single(FolderScanner.Find(@"\\?\" + _dir, true).Files); // the \\?\ form of the same folder
    }

    // Junction loops: FolderScannerTests.Junction_loop_is_not_followed (step 02).
}
