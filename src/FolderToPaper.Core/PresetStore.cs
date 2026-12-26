using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace FolderToPaper.Core;

/// <summary>presets.json (and export files): schema version, then one entry per printer. Unknown fields are kept.</summary>
public sealed class PresetFile
{
    public const int CurrentSchema = 1;

    /// <summary>Must be present in the file: a file without it is not a saved-settings file.</summary>
    [JsonRequired]
    public int SchemaVersion { get; set; } = CurrentSchema;

    /// <summary>The single "last options" of step 05 (settings.json) were copied to their printer once.</summary>
    public bool MigratedOldOptions { get; set; }

    public List<PrinterPresets> Printers { get; set; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class PrinterPresets
{
    public string Printer { get; set; } = "";

    /// <summary>Name of the saved setting used when this printer is chosen; null: none.</summary>
    public string? Default { get; set; }

    /// <summary>The options last used with this printer (applied when it has no default).</summary>
    public PrintChoices? LastUsed { get; set; }

    public List<SavedSetting> Settings { get; set; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public static class PresetMessages
{
    public const string FileUnreadable = "Your saved settings file could not be read. A copy was kept. Starting with no saved settings.";
    public const string SaveFailed =
        "FolderToPaper could not save your saved settings. The disk may be full or the folder may be read-only. " +
        "They stay in use until you close FolderToPaper.";
    public const string Saved = "Saved.";
    public const string ImportNotValid = "This file is not a FolderToPaper saved settings file, or it is damaged. Nothing was changed.";
    public const string ImportTooBig = "This file is too big to be a FolderToPaper saved settings file. Nothing was changed.";
    public static string ImportTooMany(int max) => $"This file has more than {max} saved settings. Nothing was changed.";
}

/// <summary>Strict checks for every field read from presets.json or from an imported file (untrusted input).</summary>
public static class PresetValidation
{
    public const int MaxCopies = 999;
    public const int MaxPrinterName = 256;
    public const int MaxPaperName = 64;
    public const int MaxFolderLength = 240;

    private static readonly Regex DeviceName = new(@"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(\..*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool PrinterNameOk(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaxPrinterName && !name.Any(char.IsControl);

    /// <summary>Null when the options are safe to keep; otherwise a short reason (for the log).</summary>
    public static string? Problem(PrintChoices? c)
    {
        if (c is null) return "no options";
        if (c.Copies is < 1 or > MaxCopies) return $"copies {c.Copies}";
        if (!Enum.IsDefined(c.Duplex)) return "sides";
        if (!Enum.IsDefined(c.Colour)) return "colour";
        if (!Enum.IsDefined(c.Scaling)) return "page fit";
        if (!Enum.IsDefined(c.Render)) return "render mode";
        if (c.FixedPaperName is { } p && (p.Trim().Length == 0 || p.Length > MaxPaperName || p.Any(char.IsControl))) return "paper name";
        if (c.PdfOutputFolder is { } f && !FolderOk(f)) return "output folder";
        return null;
    }

    /// <summary>An absolute local folder like C:\PDFs: no relative parts, no network paths, no device names.</summary>
    public static bool FolderOk(string folder)
    {
        if (folder.Length is 0 or > MaxFolderLength || folder.Any(char.IsControl)) return false;
        if (!Regex.IsMatch(folder, @"^[A-Za-z]:\\")) return false; // drive letter; not \\server, not \\?\
        if (folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
        var parts = folder[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ')) return false;
            if (part.IndexOfAny([':', '*', '?', '"', '<', '>', '|', '/']) >= 0) return false;
            if (DeviceName.IsMatch(part)) return false;
        }
        return folder.Length < 4 || !folder.Contains("\\\\", StringComparison.Ordinal);
    }
}

public enum ImportDuplicates { KeepBoth, Replace, Skip }

/// <summary>What an import file holds, checked, before anything changes.</summary>
public sealed class ImportPlan
{
    public required IReadOnlyList<(string Printer, SavedSetting Setting, bool IsDefault)> Entries { get; init; }
    public int LeftOut { get; init; }
    public int Duplicates { get; init; }
    public int PrinterCount => Entries.Select(e => e.Printer).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    /// <summary>"12 saved settings for 3 printers. 2 already exist."</summary>
    public string Summary
    {
        get
        {
            var n = Entries.Count;
            var text = new StringBuilder($"{(n == 1 ? "1 saved setting" : $"{n:N0} saved settings")} for {(PrinterCount == 1 ? "1 printer" : $"{PrinterCount:N0} printers")}.");
            if (Duplicates > 0) text.Append(Duplicates == 1 ? " 1 already exists." : $" {Duplicates:N0} already exist.");
            if (LeftOut > 0) text.Append(LeftOut == 1 ? " 1 was left out because it is not valid." : $" {LeftOut:N0} were left out because they are not valid.");
            return text.ToString();
        }
    }
}

/// <summary>
/// The saved settings of every printer (also of printers not installed on this PC: kept, hidden, never deleted).
/// Printer names match exactly, ignoring case. Every change is saved at once with an atomic write that keeps one
/// previous copy (presets.bak.json). Disk problems never crash: the settings stay in memory and the user is told once.
/// </summary>
public sealed class PresetStore
{
    public const long MaxImportBytes = 1024 * 1024;
    public const int MaxImportEntries = 500;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        MaxDepth = 16,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
    };

    private readonly string _path;
    private readonly FileLogger? _log;
    private readonly object _gate = new();
    private PresetFile _file = new();
    private bool _saveWarned;

    public PresetStore(string path, FileLogger? log = null)
    {
        _path = path;
        _log = log;
    }

    public string FilePath => _path;
    public string BackupPath => Path.Combine(Path.GetDirectoryName(_path)!, Path.GetFileNameWithoutExtension(_path) + ".bak.json");

    /// <summary>Tests: replaces "move the temp file over presets.json" (to simulate a crash in between).</summary>
    public Action<string, string, string>? ReplaceForTests { get; set; }

    /// <summary>Set once when presets.json could not be read (plain words for the user); null otherwise.</summary>
    public string? LoadWarning { get; private set; }

    /// <summary>Raised once per session when saving failed (plain words).</summary>
    public event Action<string>? Problem;

    // ----------------------------------------------------------------- load

    public void Load()
    {
        lock (_gate)
        {
            _file = new PresetFile();
            LoadWarning = null;
            if (!File.Exists(_path))
                return;
            try
            {
                var info = new FileInfo(_path);
                if (info.Length > MaxImportBytes * 10)
                    throw new InvalidDataException("presets.json is too large");
                var parsed = Parse(File.ReadAllText(_path, Encoding.UTF8), out var dropped);
                if (dropped > 0) _log?.Warn($"presets.json: {dropped} invalid saved setting(s) were ignored.");
                _file = parsed;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException)
            {
                _log?.Error("presets.json could not be read; a copy is kept and the app starts with no saved settings.", ex);
                KeepBadCopy();
                _file = new PresetFile();
                LoadWarning = PresetMessages.FileUnreadable;
            }
        }
    }

    private void KeepBadCopy()
    {
        try
        {
            var bad = Path.Combine(Path.GetDirectoryName(_path)!,
                $"presets.bad-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.json");
            File.Move(_path, bad, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Warn("Could not keep a copy of the unreadable presets.json.", ex);
        }
    }

    /// <summary>Reads and checks a presets or export file. Throws JsonException / InvalidDataException when the whole file is unusable.</summary>
    private static PresetFile Parse(string text, out int dropped)
    {
        var file = JsonSerializer.Deserialize<PresetFile>(text, Json) ?? throw new InvalidDataException("empty");
        if (file.SchemaVersion != PresetFile.CurrentSchema)
            throw new InvalidDataException($"schema version {file.SchemaVersion}"); // a newer FolderToPaper wrote it: never overwrite
        dropped = 0;
        var clean = new List<PrinterPresets>();
        foreach (var p in file.Printers ?? [])
        {
            if (p is null || !PresetValidation.PrinterNameOk(p.Printer)) { dropped += p?.Settings?.Count ?? 1; continue; }
            var settings = new List<SavedSetting>();
            foreach (var s in p.Settings ?? [])
            {
                if (s is null || SavedSettingNames.Problem(s.Name, settings.Select(x => x.Name)) is not null || PresetValidation.Problem(s.Choices) is not null)
                {
                    dropped++;
                    continue;
                }
                settings.Add(s with { Name = s.Name.Trim() });
            }
            var existing = clean.FirstOrDefault(c => Same(c.Printer, p.Printer));
            if (existing is not null) { dropped += settings.Count; continue; } // the same printer twice: keep the first
            clean.Add(new PrinterPresets
            {
                Printer = p.Printer,
                Settings = settings,
                Default = settings.Any(s => Same(s.Name, p.Default)) ? settings.First(s => Same(s.Name, p.Default)).Name : null,
                LastUsed = PresetValidation.Problem(p.LastUsed) is null ? p.LastUsed : null,
                Extra = p.Extra,
            });
        }
        file.Printers = clean;
        return file;
    }

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    // ----------------------------------------------------------------- read

    private PrinterPresets? Find(string printer) => _file.Printers.FirstOrDefault(p => Same(p.Printer, printer));

    private PrinterPresets Get(string printer)
    {
        var p = Find(printer);
        if (p is null)
        {
            p = new PrinterPresets { Printer = printer };
            _file.Printers.Add(p);
        }
        return p;
    }

    public IReadOnlyList<SavedSetting> For(string printer)
    {
        lock (_gate) return Find(printer)?.Settings.ToList() ?? [];
    }

    public SavedSetting? Get(string printer, string name)
    {
        lock (_gate) return Find(printer)?.Settings.FirstOrDefault(s => Same(s.Name, name));
    }

    public string? DefaultFor(string printer)
    {
        lock (_gate) return Find(printer)?.Default;
    }

    public PrintChoices? LastUsed(string printer)
    {
        lock (_gate) return Find(printer)?.LastUsed;
    }

    /// <summary>Every printer with saved settings, also printers that are not installed now.</summary>
    public IReadOnlyList<string> Printers
    {
        get { lock (_gate) return _file.Printers.Where(p => p.Settings.Count > 0 || p.LastUsed is not null).Select(p => p.Printer).ToList(); }
    }

    public int Count
    {
        get { lock (_gate) return _file.Printers.Sum(p => p.Settings.Count); }
    }

    // ----------------------------------------------------------------- change (each change is saved at once)

    /// <summary>Null when added; otherwise the plain reason (name rules, limit).</summary>
    public string? Add(string printer, string name, PrintChoices choices)
    {
        lock (_gate)
        {
            var p = Get(printer);
            if (SavedSettingNames.Problem(name, p.Settings.Select(s => s.Name)) is { } problem) return problem;
            if (PresetValidation.Problem(choices) is { } bad) return $"These options cannot be saved ({bad}).";
            p.Settings.Add(new SavedSetting(name.Trim(), choices));
        }
        Save();
        return null;
    }

    public bool Update(string printer, string name, PrintChoices choices)
    {
        lock (_gate)
        {
            var p = Find(printer);
            var i = p?.Settings.FindIndex(s => Same(s.Name, name)) ?? -1;
            if (p is null || i < 0 || PresetValidation.Problem(choices) is not null) return false;
            p.Settings[i] = p.Settings[i] with { Choices = choices with { Extra = p.Settings[i].Choices.Extra } };
        }
        Save();
        return true;
    }

    public string? Rename(string printer, string name, string newName)
    {
        lock (_gate)
        {
            var p = Find(printer);
            var i = p?.Settings.FindIndex(s => Same(s.Name, name)) ?? -1;
            if (p is null || i < 0) return "These saved settings no longer exist.";
            if (SavedSettingNames.Problem(newName, p.Settings.Select(s => s.Name), except: name) is { } problem) return problem;
            var wasDefault = Same(p.Default, name);
            p.Settings[i] = p.Settings[i] with { Name = newName.Trim() };
            if (wasDefault) p.Default = newName.Trim();
        }
        Save();
        return null;
    }

    public bool Delete(string printer, string name)
    {
        lock (_gate)
        {
            var p = Find(printer);
            if (p is null || p.Settings.RemoveAll(s => Same(s.Name, name)) == 0) return false;
            if (Same(p.Default, name)) p.Default = null;
        }
        Save();
        return true;
    }

    /// <summary>Null removes the default.</summary>
    public bool SetDefault(string printer, string? name)
    {
        lock (_gate)
        {
            var p = Find(printer);
            if (name is null)
            {
                if (p is null) return false;
                p.Default = null;
            }
            else
            {
                var s = p?.Settings.FirstOrDefault(x => Same(x.Name, name));
                if (s is null) return false;
                p!.Default = s.Name;
            }
        }
        Save();
        return true;
    }

    public void SetLastUsed(string printer, PrintChoices choices)
    {
        lock (_gate)
        {
            if (PresetValidation.Problem(choices) is not null || !PresetValidation.PrinterNameOk(printer)) return;
            var p = Get(printer);
            if (p.LastUsed is { } old && old.SameOptions(choices)) return;
            p.LastUsed = choices;
        }
        Save();
    }

    /// <summary>
    /// Once: the step 05 "last options" in settings.json become the last used options of the printer they were used
    /// with. settings.json itself is not changed, so nothing is lost.
    /// </summary>
    public void MigrateOldOptions(AppSettings old)
    {
        lock (_gate)
        {
            if (_file.MigratedOldOptions) return;
            _file.MigratedOldOptions = true;
            if (old.PrinterName is { } printer && PresetValidation.PrinterNameOk(printer) && Find(printer)?.LastUsed is null)
            {
                var choices = new PrintChoices
                {
                    Copies = Math.Clamp(old.Copies, 1, PresetValidation.MaxCopies), Duplex = old.Duplex, Colour = old.Colour,
                    FixedPaperName = old.FixedPaperName, Scaling = old.Scaling,
                    Render = old.CompatibilityMode ? RenderMode.Bitmap300 : RenderMode.DirectToPrinter,
                    PdfOutputFolder = old.PdfOutputFolder is { } f && PresetValidation.FolderOk(f) ? f : null,
                };
                if (PresetValidation.Problem(choices) is null)
                {
                    Get(printer).LastUsed = choices;
                    _log?.Info($"Moved the last used options of '{printer}' from settings.json to presets.json.");
                }
            }
        }
        Save();
    }

    // ----------------------------------------------------------------- save

    /// <summary>Writes presets.json atomically: temp file, flush to disk, then replace (the old file becomes presets.bak.json).</summary>
    public bool Save()
    {
        string text;
        lock (_gate) text = JsonSerializer.Serialize(_file, Json);
        lock (_path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
                var temp = _path + ".tmp";
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var bytes = new UTF8Encoding(false).GetBytes(text);
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }
                if (ReplaceForTests is { } replace)
                    replace(temp, _path, BackupPath);
                else if (File.Exists(_path))
                    File.Replace(temp, _path, BackupPath, ignoreMetadataErrors: true);
                else
                    File.Move(temp, _path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                _log?.Error("Could not save presets.json; the saved settings stay in memory.", ex);
                if (!_saveWarned)
                {
                    _saveWarned = true;
                    try { Problem?.Invoke(PresetMessages.SaveFailed); }
                    catch (Exception handler) { _log?.Error("A saved-settings problem handler failed.", handler); }
                }
                return false;
            }
        }
    }

    // ----------------------------------------------------------------- export and import

    /// <summary>All saved settings (and each printer's default), as readable JSON. Last used options are not exported.</summary>
    public string Export()
    {
        lock (_gate)
        {
            var export = new PresetFile
            {
                Printers = _file.Printers.Where(p => p.Settings.Count > 0)
                    .Select(p => new PrinterPresets { Printer = p.Printer, Default = p.Default, Settings = p.Settings.ToList() }).ToList(),
            };
            return JsonSerializer.Serialize(export, Json);
        }
    }

    /// <summary>Reads an import file (untrusted). Null plus a plain message when the whole file must be rejected.</summary>
    public ImportPlan? PlanImport(string path, out string? message)
    {
        message = null;
        string text;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) { message = PresetMessages.ImportNotValid; return null; }
            if (info.Length > MaxImportBytes) { message = PresetMessages.ImportTooBig; return null; }
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _log?.Warn("Could not read the import file.", ex);
            message = "FolderToPaper could not open this file. Nothing was changed.";
            return null;
        }
        return PlanImportText(text, out message);
    }

    public ImportPlan? PlanImportText(string text, out string? message)
    {
        message = null;
        if (Encoding.UTF8.GetByteCount(text) > MaxImportBytes) { message = PresetMessages.ImportTooBig; return null; }
        PresetFile file;
        int dropped;
        try
        {
            using (var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 16 }))
            {
                var total = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("printers", out var printers)
                            && printers.ValueKind == JsonValueKind.Array
                    ? printers.EnumerateArray().Sum(p => p.ValueKind == JsonValueKind.Object && p.TryGetProperty("settings", out var s) && s.ValueKind == JsonValueKind.Array ? s.GetArrayLength() : 0)
                    : -1;
                if (total < 0) { message = PresetMessages.ImportNotValid; return null; }
                if (total > MaxImportEntries) { message = PresetMessages.ImportTooMany(MaxImportEntries); return null; }
            }
            file = Parse(text, out dropped);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            _log?.Warn($"Import rejected: {ex.GetType().Name}.");
            message = PresetMessages.ImportNotValid;
            return null;
        }

        var entries = file.Printers.SelectMany(p => p.Settings.Select(s => (p.Printer, s, Same(p.Default, s.Name)))).ToList();
        int duplicates;
        lock (_gate)
            duplicates = entries.Count(e => Find(e.Printer)?.Settings.Any(s => Same(s.Name, e.s.Name)) == true);
        return new ImportPlan { Entries = entries, LeftOut = dropped, Duplicates = duplicates };
    }

    /// <summary>Adds the planned entries. Returns how many were added or replaced.</summary>
    public int ApplyImport(ImportPlan plan, ImportDuplicates duplicates)
    {
        var changed = 0;
        lock (_gate)
        {
            foreach (var (printer, setting, isDefault) in plan.Entries)
            {
                var p = Get(printer);
                var name = setting.Name;
                var existing = p.Settings.FindIndex(s => Same(s.Name, name));
                if (existing >= 0)
                {
                    if (duplicates == ImportDuplicates.Skip) continue;
                    if (duplicates == ImportDuplicates.Replace)
                    {
                        p.Settings[existing] = setting with { Name = p.Settings[existing].Name };
                        changed++;
                        continue;
                    }
                    name = SavedSettingNames.Unique(name, p.Settings.Select(s => s.Name));
                }
                if (p.Settings.Count >= SavedSettingNames.MaxPerPrinter) continue;
                p.Settings.Add(setting with { Name = name });
                if (isDefault && p.Default is null) p.Default = name;
                changed++;
            }
        }
        Save();
        return changed;
    }
}
