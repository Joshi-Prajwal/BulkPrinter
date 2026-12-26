using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace FolderToPaper.App.Tests;

public class AboutAndSelfTestTests
{
    [Fact]
    public void The_printers_page_shows_the_version_and_opens_the_logs_folder() => Ui.Run(async () =>
    {
        using var s = new Screen();
        s.Build();
        Assert.Equal("FolderToPaper version 0.10.0", s.Vm.VersionText);
        Assert.True(s.Vm.CanOpenLogs);
        s.Vm.OpenLogsFolderCommand.Execute(null);
        Assert.Equal([Path.Combine(s.Data, "logs")], s.Shell.Folders);
        await Task.CompletedTask;
    });

    /// <summary>Runs the real FolderToPaper.exe --selftest with its data folder in %TEMP% (never the real one).</summary>
    [Fact]
    public async Task Selftest_runs_without_a_window_and_writes_its_result()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "FolderToPaper.exe");
        var data = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "selftest-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var start = new ProcessStartInfo(exe, "--selftest") { UseShellExecute = false };
            start.Environment["FOLDERTOPAPER_DATA_DIR"] = data;
            using var p = Process.Start(start)!;
            Assert.True(p.WaitForExit(60_000), "the self-test did not finish within 60 s");
            Assert.Equal(0, p.ExitCode);
            Assert.Equal(IntPtr.Zero, p.MainWindowHandle);

            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "logs", "selftest.json")));
            var root = json.RootElement;
            Assert.True(root.GetProperty("Ok").GetBoolean());
            Assert.Equal("0.10.0", root.GetProperty("Version").GetString());
            Assert.Equal(Path.GetFullPath(data), root.GetProperty("DataFolder").GetString());
            var checks = root.GetProperty("Checks").EnumerateArray().ToDictionary(c => c.GetProperty("Name").GetString()!, c => c.GetProperty("Ok").GetBoolean());
            Assert.Equal(["pdf", "data-folder", "printers", "office"], checks.Keys);
            Assert.All(checks.Values, Assert.True);
            // Only the log and the result: no settings, journal, history or reports were created.
            Assert.Equal(["logs"], Directory.GetFileSystemEntries(data).Select(Path.GetFileName));
            Assert.Equal(["app.log", "selftest.json"], Directory.GetFiles(Path.Combine(data, "logs")).Select(Path.GetFileName).Order());
        }
        finally
        {
            try { Directory.Delete(data, true); } catch (IOException) { }
        }
    }
}
