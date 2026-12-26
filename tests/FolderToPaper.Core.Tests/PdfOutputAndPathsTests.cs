using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

public class PdfOutputNamesTests
{
    [Fact]
    public void Each_file_keeps_its_name_as_pdf_and_never_overwrites()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\out\invoice.pdf", @"C:\out\invoice (2).pdf" };
        var names = new PdfOutputNames(@"C:\out", existing.Contains);
        Assert.Equal(@"C:\out\invoice (3).pdf", names.For(@"D:\in\invoice.pdf"));
        Assert.Equal(@"C:\out\report.pdf", names.For(@"D:\in\report.PDF"));
        Assert.Equal(@"C:\out\report (2).pdf", names.For(@"D:\in\sub\report.pdf")); // same name from a sub-folder
        Assert.Equal(@"C:\out\notes.txt.pdf", names.For(@"D:\in\notes.txt.pdf"));
        Assert.Equal(@"C:\out\document.pdf", names.For(@"D:\in\.pdf"));
    }

    [Fact]
    public void Default_folder_is_FolderToPaper_PDFs_in_Documents() =>
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FolderToPaper PDFs"), PdfOutputNames.DefaultFolder());
}

public class AppPathsTests
{
    [Fact]
    public void FOLDERTOPAPER_DATA_DIR_moves_all_app_data()
    {
        Assert.Equal(Path.GetFullPath(@"C:\temp\bp-data"), AppPaths.DataFolderFor(@"C:\temp\bp-data"));
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FolderToPaper"), AppPaths.DataFolderFor(null));
        Assert.Equal(AppPaths.DataFolderFor(null), AppPaths.DataFolderFor("  "));
        // Every file the app writes lives under DataFolder.
        foreach (var file in new[] { AppPaths.SettingsFile, AppPaths.JournalFile, AppPaths.HistoryFile, AppPaths.LogFile })
            Assert.StartsWith(AppPaths.DataFolder, file);
        Assert.Equal("FOLDERTOPAPER_DATA_DIR", AppPaths.DataDirVariable);
    }

    [Fact]
    public void Portable_marker_next_to_the_exe_moves_all_data_into_Data_and_the_variable_still_wins()
    {
        var exe = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "portable-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(exe);
        try
        {
            var normal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FolderToPaper");
            Assert.Equal(normal, AppPaths.DataFolderFor(null, exe)); // no marker: exactly as before
            Assert.False(AppPaths.HasPortableMarker(exe));

            File.WriteAllText(Path.Combine(exe, AppPaths.PortableMarker), "portable");
            Assert.True(AppPaths.HasPortableMarker(exe));
            Assert.Equal(Path.Combine(exe, "Data"), AppPaths.DataFolderFor(null, exe));
            Assert.Equal(Path.Combine(exe, "Data"), AppPaths.DataFolderFor("   ", exe));
            Assert.Equal(Path.GetFullPath(@"C:\temp\bp-data"), AppPaths.DataFolderFor(@"C:\temp\bp-data", exe)); // the variable wins
            Assert.Equal(normal, AppPaths.DataFolderFor(null)); // null exe folder: the marker is not looked for

            // Redirected: reports in the data folder, never in Documents.
            Assert.Equal(Path.Combine(exe, "Data", "Reports"), AppPaths.ReportsFolderFor(Path.Combine(exe, "Data"), redirected: true));
            Assert.Equal(RunReportWriter.DefaultFolder(), AppPaths.ReportsFolderFor(normal, redirected: false));
        }
        finally
        {
            Directory.Delete(exe, true);
        }
    }

    [Fact]
    public void Tests_run_redirected_so_reports_and_pdfs_never_go_to_Documents()
    {
        // The test process has no marker next to it; when the variable is set (UI scripts), PDFs and reports stay in it.
        Assert.False(AppPaths.HasPortableMarker(AppContext.BaseDirectory));
        if (AppPaths.IsRedirected)
        {
            Assert.StartsWith(AppPaths.DataFolder, AppPaths.ReportsFolder);
            Assert.StartsWith(AppPaths.DataFolder, AppPaths.PdfFolder);
        }
        else
        {
            Assert.Equal(PdfOutputNames.DefaultFolder(), AppPaths.PdfFolder);
        }
    }
}
