using System.Diagnostics;
using System.IO;
using FolderToPaper.Core;

namespace FolderToPaper.App.Services;

/// <summary>
/// Opens a report in the default browser and the reports folder in Explorer. Only a ".html" or ".csv" file that
/// exists inside the reports folder is opened; nothing from inside a report (file names) is ever run.
/// </summary>
public sealed class WindowsShell(Func<string> reportsFolder, FileLogger log) : IShell
{
    public void OpenReport(string reportPath)
    {
        try
        {
            var full = Path.GetFullPath(reportPath);
            var folder = Path.GetFullPath(reportsFolder()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var ext = Path.GetExtension(full);
            if (!full.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)
                || !(ext.Equals(".html", StringComparison.OrdinalIgnoreCase) || ext.Equals(".csv", StringComparison.OrdinalIgnoreCase)))
            {
                log.Warn("A report outside the reports folder was not opened.");
                return;
            }
            Process.Start(new ProcessStartInfo(full) { UseShellExecute = true })?.Dispose();
            log.Info($"Opened the report {Path.GetFileName(full)}.");
        }
        catch (Exception ex)
        {
            log.Error("Could not open the report.", ex);
        }
    }

    public void OpenFolder(string folder)
    {
        try
        {
            // Only ever a folder: Explorer given a file path would open (run) that file.
            if (File.Exists(folder))
            {
                log.Warn("A folder to open was a file; not opened.");
                return;
            }
            Directory.CreateDirectory(folder);
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            start.ArgumentList.Add(Path.GetFullPath(folder));
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex)
        {
            log.Error("Could not open the reports folder.", ex);
        }
    }
}
