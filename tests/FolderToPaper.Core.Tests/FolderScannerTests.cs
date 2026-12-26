using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

public sealed class FolderScannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "scan-" + Guid.NewGuid().ToString("N")[..8]);
    private string? _denied;
    private string? _junction;

    public FolderScannerTests()
    {
        Touch("a.pdf");
        Touch("B-UPPER.PDF");
        Touch("notes.txt");
        Touch("~$office-temp.pdf");
        Touch("not-pdf.pdfx");
        Touch("hidden.pdf", FileAttributes.Hidden);
        Touch("system.pdf", FileAttributes.System);
        Touch(Path.Combine("sub", "c.pdf"));
        Touch(Path.Combine("sub", "deeper", "d.pdf"));
        Touch(Path.Combine("hidden-folder", "e.pdf"));
        File.SetAttributes(Path.Combine(_root, "hidden-folder"), FileAttributes.Directory | FileAttributes.Hidden);
    }

    public void Dispose()
    {
        if (_denied is not null)
            RemoveDeny(_denied);
        foreach (var f in Directory.EnumerateFileSystemEntries(_root, "*", new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0 }))
            File.SetAttributes(f, File.GetAttributes(f) & ~(FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly));
        // Remove the junction first so cleaning up never walks into it.
        if (_junction is not null)
            Directory.Delete(_junction);
        foreach (var f in Directory.EnumerateFiles(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private void Touch(string relative, FileAttributes attributes = FileAttributes.Normal)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        if (attributes != FileAttributes.Normal)
            File.SetAttributes(path, attributes);
    }

    private static List<string> Names(ScanResult r) => r.Files.Select(f => f.RelativeName).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void Top_folder_only_finds_visible_pdfs()
    {
        var result = FolderScanner.Find(_root, includeSubfolders: false);
        Assert.Equal(["B-UPPER.PDF", "a.pdf"], Names(result));
        Assert.Equal(0, result.UnreadableFolders);
    }

    [Fact]
    public void Sub_folders_are_included_but_hidden_folders_are_not()
    {
        var result = FolderScanner.Find(_root, includeSubfolders: true);
        Assert.Equal(["B-UPPER.PDF", "a.pdf", Path.Combine("sub", "c.pdf"), Path.Combine("sub", "deeper", "d.pdf")], Names(result));
    }

    [Fact]
    public void Junction_loop_is_not_followed()
    {
        var link = Path.Combine(_root, "sub", "loop-back-to-root");
        _junction = link;
        var mk = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{_root}\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        mk.WaitForExit();
        Assert.Equal(0, mk.ExitCode);
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);

        var result = FolderScanner.Find(_root, includeSubfolders: true);
        Assert.Equal(4, result.Files.Count);
    }

    [Fact]
    public void Folder_with_access_denied_is_counted_and_skipped()
    {
        Touch(Path.Combine("locked", "secret.pdf"));
        _denied = Path.Combine(_root, "locked");
        var dir = new DirectoryInfo(_denied);
        var acl = dir.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny));
        dir.SetAccessControl(acl);

        var result = FolderScanner.Find(_root, includeSubfolders: true);
        Assert.Equal(1, result.UnreadableFolders);
        Assert.False(result.RootUnreadable);
        Assert.DoesNotContain(result.Files, f => f.RelativeName.Contains("secret"));
        Assert.Equal(4, result.Files.Count);
    }

    [Fact]
    public void Missing_folder_is_reported_not_thrown()
    {
        var result = FolderScanner.Find(Path.Combine(_root, "does-not-exist"), includeSubfolders: true);
        Assert.Empty(result.Files);
        Assert.True(result.RootUnreadable);
    }

    [Fact]
    public void Long_paths_work()
    {
        var relative = Path.Combine(new string('x', 120), new string('y', 120), new string('z', 100) + ".pdf");
        Touch(relative);
        Assert.True(Path.Combine(_root, relative).Length > 260);
        var result = FolderScanner.Find(_root, includeSubfolders: true);
        Assert.Contains(result.Files, f => f.RelativeName == relative);
    }

    [Fact]
    public void Cancelled_scan_stops()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => FolderScanner.Find(_root, true, cts.Token));
    }

    private static void RemoveDeny(string path)
    {
        var dir = new DirectoryInfo(path);
        var acl = dir.GetAccessControl();
        acl.RemoveAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny));
        dir.SetAccessControl(acl);
    }
}

public class NaturalComparerTests
{
    [Fact]
    public void Numbers_sort_by_value_and_case_is_ignored()
    {
        string[] input = ["file10.pdf", "File2.pdf", "file1.pdf", "file02.pdf", "a.pdf", "invoice-100.pdf", "invoice-20.pdf", "Zeta.pdf", "beta.pdf"];
        var sorted = input.Order(NaturalComparer.Instance).ToList();
        Assert.Equal(["a.pdf", "beta.pdf", "file1.pdf", "File2.pdf", "file02.pdf", "file10.pdf", "invoice-20.pdf", "invoice-100.pdf", "Zeta.pdf"], sorted);
    }

    [Theory]
    [InlineData("2", "10", -1)]
    [InlineData("doc9", "doc10", -1)]
    [InlineData("ABC", "abc", 0)]
    [InlineData("a", "a1", -1)]
    [InlineData("1a", "a", -1)]
    [InlineData("x99999999999999999999", "x100000000000000000000", -1)]
    public void Pairs(string a, string b, int expectedSign)
    {
        var c = NaturalComparer.Instance.Compare(a, b);
        if (expectedSign == 0)
            Assert.Equal(0, string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
        else
            Assert.Equal(expectedSign, Math.Sign(c));
    }
}
