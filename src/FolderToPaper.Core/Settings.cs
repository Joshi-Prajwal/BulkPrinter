using System.Text.Json;
using System.Text.Json.Serialization;

namespace FolderToPaper.Core;

public enum ThemeChoice { System, Light, Dark }

/// <summary>Text size on top of the Windows text size: 100 %, 125 % or 150 % of the base sizes.</summary>
public enum TextSize { Normal, Large, ExtraLarge }

public static class TextSizes
{
    public static double Factor(TextSize size) => size switch
    {
        TextSize.Large => 1.25,
        TextSize.ExtraLarge => 1.5,
        _ => 1.0,
    };
}

public sealed record AppSettings
{
    public ThemeChoice Theme { get; init; } = ThemeChoice.System;
    public TextSize TextSize { get; init; } = TextSize.Normal;
    public string? LastFolder { get; init; }
    public bool IncludeSubfolders { get; init; }

    /// <summary>Step 1: "Also print pictures (JPG, PNG, TIFF, BMP, GIF)".</summary>
    public bool IncludePictures { get; init; }

    /// <summary>Step 1: "Also print Word, Excel and PowerPoint files" (only used when Office is on this PC).</summary>
    public bool IncludeOffice { get; init; }

    /// <summary>The last printer and options (step 06 replaces this with saved settings per printer).</summary>
    public string? PrinterName { get; init; }
    public int Copies { get; init; } = 1;
    public DuplexMode Duplex { get; init; } = DuplexMode.None;
    public ColourMode Colour { get; init; } = ColourMode.Colour;
    /// <summary>Null: "Match each file".</summary>
    public string? FixedPaperName { get; init; }
    public ScalingMode Scaling { get; init; } = ScalingMode.FitToPrintableArea;
    public bool CompatibilityMode { get; init; }

    /// <summary>Microsoft Print to PDF: where the PDFs are saved. Null: Documents\FolderToPaper PDFs.</summary>
    public string? PdfOutputFolder { get; init; }
}

/// <summary>
/// Where the app keeps its files: %APPDATA%\FolderToPaper normally. Two ways to move ALL of it (settings, saved settings,
/// journal, history, logs, reports, and the Microsoft Print to PDF output) into one folder instead:
/// the environment variable FOLDERTOPAPER_DATA_DIR (tests and UI scripts, so they never touch the real data), or a file
/// "portable.txt" next to FolderToPaper.exe (the portable ZIP): then everything goes into "Data" next to the exe.
/// The variable wins over the marker. Without either, nothing changes.
/// </summary>
public static class AppPaths
{
    public const string DataDirVariable = "FOLDERTOPAPER_DATA_DIR";

    /// <summary>The marker file of the portable ZIP, next to FolderToPaper.exe.</summary>
    public const string PortableMarker = "portable.txt";

    public const string PortableDataFolderName = "Data";

    public static string DataFolder { get; } = DataFolderFor(Environment.GetEnvironmentVariable(DataDirVariable), AppContext.BaseDirectory);

    /// <summary>True when the portable marker decided the data folder (and the variable is not set).</summary>
    public static bool IsPortable { get; } = string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DataDirVariable))
                                             && HasPortableMarker(AppContext.BaseDirectory);

    /// <summary>True when everything lives in one chosen folder (variable or portable), not in %APPDATA% and Documents.</summary>
    public static bool IsRedirected { get; } = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DataDirVariable)) || IsPortable;

    /// <param name="overrideFolder">FOLDERTOPAPER_DATA_DIR, or null.</param>
    /// <param name="exeFolder">The folder of FolderToPaper.exe, to look for portable.txt; null: do not look.</param>
    public static string DataFolderFor(string? overrideFolder, string? exeFolder = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideFolder))
            return Path.GetFullPath(overrideFolder.Trim());
        if (exeFolder is not null && HasPortableMarker(exeFolder))
            return Path.Combine(Path.GetFullPath(exeFolder), PortableDataFolderName);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FolderToPaper");
    }

    public static bool HasPortableMarker(string exeFolder)
    {
        try { return File.Exists(Path.Combine(exeFolder, PortableMarker)); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return false; }
    }

    public static string SettingsFile => Path.Combine(DataFolder, "settings.json");
    public static string PresetsFile => Path.Combine(DataFolder, "presets.json");
    public static string PrintedFilesFile => Path.Combine(DataFolder, "printed-files.jsonl");

    /// <summary>Documents\FolderToPaper Reports; "Reports" in the data folder when it is redirected (tests, portable).</summary>
    public static string ReportsFolder => ReportsFolderFor(DataFolder, IsRedirected);

    /// <summary>Microsoft Print to PDF output by default: Documents\FolderToPaper PDFs; "PDFs" in the data folder when redirected.</summary>
    public static string PdfFolder => IsRedirected ? Path.Combine(DataFolder, "PDFs") : PdfOutputNames.DefaultFolder();

    public static string ReportsFolderFor(string dataFolder, bool redirected) =>
        redirected ? Path.Combine(dataFolder, "Reports") : RunReportWriter.DefaultFolder();

    public static string LogFile => Path.Combine(DataFolder, "logs", "app.log");
    public static string LogsFolder => Path.Combine(DataFolder, "logs");
    public static string JournalFile => Path.Combine(DataFolder, "journal.jsonl");
    public static string HistoryFile => Path.Combine(DataFolder, "history.jsonl");
}

/// <summary>Loads and saves settings.json. Saving is atomic: write a temp file, then replace.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly FileLogger? _log;

    public SettingsStore(string path, FileLogger? log = null)
    {
        _path = path;
        _log = log;
    }

    /// <summary>Returns saved settings, or defaults if the file is missing or damaged.</summary>
    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_path))
                return new AppSettings();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Json) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _log?.Warn("Settings file could not be read; using defaults.", ex);
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        lock (_saveGate) // two quick saves must not share the temp file
            AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(settings, Json));
    }

    private readonly object _saveGate = new();
}

public static class AtomicFile
{
    /// <summary>Writes to "path.tmp", flushes it to disk, then replaces "path" in one move.</summary>
    public static void WriteAllText(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(contents);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }
}
