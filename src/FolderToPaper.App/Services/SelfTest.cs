using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using FolderToPaper.Convert;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Printing;

namespace FolderToPaper.App.Services;

/// <summary>
/// "FolderToPaper.exe --selftest": no window. Loads PDFium and draws a small built-in PDF in memory, lists the printers
/// (names only, nothing is printed), checks the data folder can be written (a test file is written and removed),
/// detects Office (nothing is started), writes logs\selftest.json and returns 0 when all is well. It never prints and
/// never changes settings, saved settings, journal, history or reports.
/// </summary>
public static class SelfTest
{
    public const int Ok = 0, PdfFailed = 1, DataFolderFailed = 2, PrintersFailed = 3, Crashed = 9;

    public sealed record Check(string Name, bool Ok, string Detail);

    public sealed record Result(
        bool Ok, int ExitCode, string Reason, string Version, string DataFolder, bool Portable, string Program,
        IReadOnlyList<Check> Checks, IReadOnlyList<string> Printers, IReadOnlyList<string> OfficeInstalled, long Milliseconds,
        DateTime TimeUtc);

    public static string ResultFile => Path.Combine(AppPaths.LogsFolder, "selftest.json");

    public static int Run(FileLogger log)
    {
        var timer = Stopwatch.StartNew();
        var checks = new List<Check>();
        var printers = new List<string>();
        var office = new List<string>();
        var code = Ok;
        var reason = "All checks passed.";

        void Fail(int c, string why)
        {
            if (code == Ok) { code = c; reason = why; }
        }

        try
        {
            // 1. PDFium: a one-page PDF drawn in memory must have ink on it.
            var sample = Path.Combine(Path.GetTempPath(), "FolderToPaper", $"selftest-{Guid.NewGuid():N}.pdf");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(sample)!);
                File.WriteAllBytes(sample, DemoOfficeConverter.SimplePdf("FolderToPaper self-test", 1));
                using var pdf = PdfFile.Open(sample, out var problem, log);
                var grey = pdf?.RenderGray(0, 120, 170);
                var ink = grey?.Count(g => g < 128) ?? 0;
                var ok = pdf is not null && ink > 0;
                checks.Add(new Check("pdf", ok, ok ? $"PDFium drew the sample page ({ink} dark pixels)." : $"PDFium could not draw the sample ({problem})."));
                if (!ok) Fail(PdfFailed, "FolderToPaper could not read PDF files. Install FolderToPaper again.");
            }
            finally
            {
                try { File.Delete(sample); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }

            // 2. The data folder can be written (a test file, removed at once).
            try
            {
                Directory.CreateDirectory(AppPaths.DataFolder);
                var probe = Path.Combine(AppPaths.DataFolder, $"selftest-{Guid.NewGuid():N}.tmp");
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                checks.Add(new Check("data-folder", true, "The data folder can be written."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Error("Self-test: the data folder cannot be written.", ex);
                checks.Add(new Check("data-folder", false, "The data folder cannot be written."));
                Fail(DataFolderFailed, "FolderToPaper cannot save its settings. Check that the folder may be written to.");
            }

            // 3. Printers: names only.
            try
            {
                printers.AddRange(new WindowsPrinterCatalog(log).GetPrinters().Select(p => p.Name));
                checks.Add(new Check("printers", true, printers.Count == 0 ? "No printers are installed." : $"{printers.Count} printer(s) found."));
            }
            catch (Exception ex)
            {
                log.Error("Self-test: printers could not be listed.", ex);
                checks.Add(new Check("printers", false, "The printers could not be listed."));
                Fail(PrintersFailed, "FolderToPaper could not list the printers. Check that the Print Spooler service is running.");
            }

            // 4. Office: only detected, never started.
            var processes = new WindowsOfficeProcesses();
            office.AddRange(Enum.GetValues<OfficeApp>().Where(processes.IsInstalled).Select(a => a.ToString()));
            checks.Add(new Check("office", true, office.Count == 0 ? "Microsoft Office was not found (only needed for Word, Excel and PowerPoint files)."
                : "Found: " + string.Join(", ", office) + "."));
        }
        catch (Exception ex)
        {
            log.Error("Self-test failed unexpectedly.", ex);
            Fail(Crashed, "The self-test stopped because of an unexpected problem. Send the log file to support.");
        }

        var result = new Result(code == Ok, code, reason, VersionText, AppPaths.DataFolder, AppPaths.IsPortable,
            Environment.ProcessPath ?? "", checks, printers, office, timer.ElapsedMilliseconds, DateTime.UtcNow);
        try
        {
            AtomicFile.WriteAllText(ResultFile, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error("Self-test: could not write selftest.json.", ex);
        }
        log.Info($"Self-test finished: exit code {code} ({reason}) in {timer.ElapsedMilliseconds} ms.");
        WriteToConsole(result);
        return code;
    }

    /// <summary>"0.10.0" from the assembly version.</summary>
    public static string VersionText
    {
        get
        {
            var v = typeof(SelfTest).Assembly.GetName().Version;
            return v is null ? "?" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    /// <summary>When started from a command prompt, also say the result there (the app has no console of its own).</summary>
    private static void WriteToConsole(Result r)
    {
        try
        {
            if (!AttachConsole(-1)) return;
            using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            output.WriteLine();
            output.WriteLine($"FolderToPaper {r.Version} self-test: {(r.Ok ? "OK" : "PROBLEM")}. {r.Reason}");
            foreach (var c in r.Checks)
                output.WriteLine($"  {(c.Ok ? "ok  " : "FAIL")} {c.Name}: {c.Detail}");
            output.WriteLine($"  Result saved in {ResultFile}");
        }
        catch (Exception)
        {
            // No console: the JSON file has it all.
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);
}
