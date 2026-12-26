using System.Buffers.Binary;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace FolderToPaper.App.Tests;

/// <summary>Checks the icon pack files the app is built from (branding/ and the App's copies).</summary>
public class BrandingTests
{
    private static readonly string Repo = FindRepo();

    private static string FindRepo()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "FolderToPaper.sln")))
                return dir.FullName;
        throw new InvalidOperationException("FolderToPaper.sln not found above the test folder.");
    }

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private sealed record IcoFrame(int Size, byte[] Data);

    private static List<IcoFrame> ReadIco(string path)
    {
        var d = File.ReadAllBytes(path);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(0))); // reserved
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(2))); // 1 = icon
        var count = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(4));
        var frames = new List<IcoFrame>();
        for (var i = 0; i < count; i++)
        {
            var e = d.AsSpan(6 + 16 * i, 16);
            var size = e[0] == 0 ? 256 : e[0];
            var length = BinaryPrimitives.ReadInt32LittleEndian(e[8..]);
            var offset = BinaryPrimitives.ReadInt32LittleEndian(e[12..]);
            Assert.InRange(offset + length, 1, d.Length);
            frames.Add(new IcoFrame(size, d.AsSpan(offset, length).ToArray()));
        }
        return frames;
    }

    [Theory]
    [InlineData("branding/app-icon/FolderToPaper.ico")]
    [InlineData("src/FolderToPaper.App/Assets/FolderToPaper.ico")]
    [InlineData("installer/assets/FolderToPaper.ico")]
    public void App_icon_has_the_needed_sizes_and_a_png_256_frame(string relative)
    {
        var frames = ReadIco(Path.Combine(Repo, relative));
        foreach (var size in new[] { 16, 24, 32, 48, 256 })
            Assert.Contains(frames, f => f.Size == size);

        var big = frames.Single(f => f.Size == 256).Data;
        Assert.Equal(PngSignature, big.Take(8));
        // IHDR right after the signature holds width and height.
        Assert.Equal(256, BinaryPrimitives.ReadInt32BigEndian(big.AsSpan(16)));
        Assert.Equal(256, BinaryPrimitives.ReadInt32BigEndian(big.AsSpan(20)));
    }

    [Fact]
    public void App_copies_match_the_branding_files()
    {
        Assert.Equal(File.ReadAllBytes(Path.Combine(Repo, "branding/app-icon/FolderToPaper.ico")),
                     File.ReadAllBytes(Path.Combine(Repo, "src/FolderToPaper.App/Assets/FolderToPaper.ico")));
        Assert.Equal(File.ReadAllText(Path.Combine(Repo, "branding/ui-icons/Icons.xaml")),
                     File.ReadAllText(Path.Combine(Repo, "src/FolderToPaper.App/Resources/Icons.xaml")));
    }

    [Fact]
    public void The_app_uses_no_segoe_symbol_font_glyphs()
    {
        // All symbols come from Icons.xaml now; the old font glyphs looked different and did not follow the pack.
        var app = Path.Combine(Repo, "src/FolderToPaper.App");
        var offenders = Directory.EnumerateFiles(app, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f =>
            {
                var text = File.ReadAllText(f);
                return text.Contains("Segoe MDL2", StringComparison.OrdinalIgnoreCase) || text.Contains("Segoe Fluent", StringComparison.OrdinalIgnoreCase)
                       || text.Contains("IconFont", StringComparison.Ordinal) || text.Any(c => c >= '' && c <= '')
                       || System.Text.RegularExpressions.Regex.IsMatch(text, "&#x[EF][0-9A-F]{3};", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            })
            .Select(f => Path.GetRelativePath(app, f)).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_ui_icon_parses_and_the_icon_host_style_exists()
    {
        // WPF objects need an STA thread.
        Exception? error = null;
        var names = new List<string>();
        var thread = new Thread(() =>
        {
            try
            {
                var xaml = File.ReadAllText(Path.Combine(Repo, "src/FolderToPaper.App/Resources/Icons.xaml"));
                var dictionary = (ResourceDictionary)XamlReader.Parse(xaml);
                Assert.IsType<Style>(dictionary["IconHost"]);
                foreach (var key in dictionary.Keys.OfType<string>().Where(k => k.StartsWith("Icon.", StringComparison.Ordinal)))
                {
                    var geometry = Assert.IsAssignableFrom<Geometry>(dictionary[key]);
                    Assert.False(geometry.Bounds.IsEmpty, key);
                    Assert.True(geometry.Bounds.Width > 0 && geometry.Bounds.Height > 0, key);
                    Assert.InRange(geometry.Bounds.Left, 0, 24);
                    Assert.InRange(geometry.Bounds.Right, 0, 24);
                    names.Add(key);
                }
            }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;

        Assert.Equal(25, names.Count);
        // The ones the app uses.
        foreach (var used in new[] { "Folder", "Files", "Printer", "Sun", "Moon", "Monitor", "Settings", "Waiting", "Sent",
                                     "Printed", "Skipped", "Failed", "Warning", "Lock", "Sort", "Refresh" })
            Assert.Contains("Icon." + used, names);
    }
}
