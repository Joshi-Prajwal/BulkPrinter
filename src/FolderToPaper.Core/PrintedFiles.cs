using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FolderToPaper.Core;

/// <summary>Files that ended "Printed", for the "already printed" notice. Never throws.</summary>
public interface IPrintedFiles
{
    void Add(string path, long size, DateTime lastWriteUtc, DateTime printedUtc);
}

/// <summary>One line of printed-files.jsonl.</summary>
public sealed record PrintedEntry(string Path, long Size, DateTime ModifiedUtc, DateTime PrintedUtc);

/// <summary>
/// printed-files.jsonl: one line per file that ended Printed, appended. A file matches only with the same full path
/// (ignoring case), the same size and the same modified time (to the second). At most 50,000 entries: when more, the
/// oldest are dropped in one batch (the file is rewritten atomically with the newest 40,000). Bad lines are skipped.
/// </summary>
public sealed class PrintedFilesIndex : IPrintedFiles
{
    public const int MaxEntries = 50_000;
    public const int KeepAfterTrim = 40_000;

    private readonly string _path;
    private readonly FileLogger? _log;
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTime> _printed = new(StringComparer.OrdinalIgnoreCase);
    private int _lines;
    private bool _loaded;

    public PrintedFilesIndex(string path, FileLogger? log = null)
    {
        _path = path;
        _log = log;
    }

    public string FilePath => _path;

    public static string Key(string path, long size, DateTime lastWriteUtc) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{path.Trim()}|{size}|{new DateTime(lastWriteUtc.Ticks - lastWriteUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc):O}");

    /// <summary>Reads the file once (call it in the background). Later calls do nothing.</summary>
    public void Load()
    {
        lock (_gate)
        {
            if (_loaded) return;
            _loaded = true;
            foreach (var entry in ReadAll())
                Remember(entry);
        }
    }

    private List<PrintedEntry> ReadAll()
    {
        var list = new List<PrintedEntry>();
        try
        {
            if (!File.Exists(_path)) return list;
            var bad = 0;
            foreach (var line in File.ReadLines(_path, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    if (JsonSerializer.Deserialize<PrintedEntry>(line, JournalJson.Options) is { Path.Length: > 0 } e && e.Size >= 0)
                        list.Add(e);
                    else bad++;
                }
                catch (JsonException) { bad++; }
            }
            if (bad > 0) _log?.Warn($"printed-files.jsonl had {bad} damaged line(s); they were ignored.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Warn("Could not read printed-files.jsonl.", ex);
        }
        _lines = list.Count;
        return list;
    }

    private void Remember(PrintedEntry e)
    {
        var key = Key(e.Path, e.Size, e.ModifiedUtc);
        if (!_printed.TryGetValue(key, out var when) || e.PrintedUtc > when)
            _printed[key] = e.PrintedUtc;
    }

    /// <summary>When this exact file was last printed, or null.</summary>
    public DateTime? PrintedAt(string path, long size, DateTime lastWriteUtc)
    {
        lock (_gate)
        {
            if (!_loaded) Load();
            return _printed.TryGetValue(Key(path, size, lastWriteUtc), out var when) ? when : null;
        }
    }

    public int Count { get { lock (_gate) return _printed.Count; } }

    public void Add(string path, long size, DateTime lastWriteUtc, DateTime printedUtc)
    {
        if (size < 0 || lastWriteUtc == default) return; // unknown stamp: cannot match later anyway
        var entry = new PrintedEntry(path, size, lastWriteUtc, printedUtc);
        lock (_gate)
        {
            if (!_loaded) Load();
            Remember(entry);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
                File.AppendAllText(_path, JsonSerializer.Serialize(entry, JournalJson.Options) + "\n", new UTF8Encoding(false));
                if (++_lines > MaxEntries) Trim();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log?.Warn("Could not add to printed-files.jsonl.", ex);
            }
        }
    }

    /// <summary>Keeps the newest 40,000 lines in one atomic rewrite.</summary>
    private void Trim()
    {
        var keep = ReadAll().OrderBy(e => e.PrintedUtc).TakeLast(KeepAfterTrim).ToList();
        var text = new StringBuilder();
        foreach (var e in keep)
            text.Append(JsonSerializer.Serialize(e, JournalJson.Options)).Append('\n');
        AtomicFile.WriteAllText(_path, text.ToString());
        _lines = keep.Count;
        _printed.Clear();
        foreach (var e in keep) Remember(e);
        _log?.Info($"printed-files.jsonl trimmed to the newest {keep.Count} entries.");
    }
}

/// <summary>What each status word means, in one plain sentence (the "What do these words mean?" window).</summary>
public static class StatusHelp
{
    public const string PrintedMeaning =
        "Windows finished sending this file to the printer and the print job left the queue with no error. " +
        "It does not prove that the paper came out: a printer can still jam or run out of paper afterwards.";

    public static IReadOnlyList<(string Word, string Meaning)> All { get; } =
    [
        ("Waiting", "The file has not been printed yet in this run."),
        ("Printing", "FolderToPaper is sending this file to the printer now."),
        ("Sent", "The file was sent to Windows, but FolderToPaper could not confirm that the print job finished."),
        ("Printed", PrintedMeaning),
        ("Skipped", "The file was left out on purpose."),
        ("Failed", "The file was not printed. The reason is shown next to it."),
        ("Check the printer", "FolderToPaper is not sure whether this file printed. Look at the printer before printing it again."),
        ("Cannot open this file", "The file is damaged, or it is not a file FolderToPaper can print."),
        ("Needs a password", "The file is protected with a password, so it cannot be printed."),
    ];

    /// <summary>The extra line in the help window about the other file types (step 08).</summary>
    public const string FileTypesNote =
        "Pictures print on the printer's own paper, one page per picture. Word, Excel and PowerPoint files are first " +
        "turned into a PDF by your own Microsoft Office (\"Preparing...\"), so their pages are known only when they print.";
}
