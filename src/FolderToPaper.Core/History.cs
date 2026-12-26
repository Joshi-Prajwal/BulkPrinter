using System.Text;
using System.Text.Json;

namespace FolderToPaper.Core;

/// <summary>One finished run, as written to history.jsonl. Counts use the status names (Sent, Failed, ...).</summary>
public sealed record RunSummary(
    string RunId,
    DateTime StartedUtc,
    DateTime EndedUtc,
    string Printer,
    RunEnd End,
    int FilesTotal,
    IReadOnlyDictionary<string, int> Counts,
    IReadOnlyList<string> NotSent,
    int NotSentTotal,
    string? SavedSetting = null,
    RunSettings? Settings = null)
{
    /// <summary>The HTML report of this run (step 07), or null when none was written.</summary>
    public string? ReportPath { get; init; }

    public const int MaxNamesListed = 50;

    public static RunSummary From(RunPlan plan, DateTime startedUtc, DateTime endedUtc, RunEnd end)
    {
        // Files carried over from an interrupted run count too, so the history shows the whole job.
        var all = plan.Items.Concat(plan.CarriedOver).ToList();
        var counts = all.GroupBy(i => i.Status).OrderBy(g => g.Key).ToDictionary(g => g.Key.ToString(), g => g.Count());
        var notSent = all.Where(i => i.Status is not (JobStatus.Sent or JobStatus.Printed)).Select(i => i.Name).ToList();
        return new RunSummary(plan.RunId, startedUtc, endedUtc, plan.Settings.PrinterName, end, all.Count,
            counts, notSent.Take(MaxNamesListed).ToList(), notSent.Count, plan.SavedSettingName, plan.Settings);
    }
}

public interface IRunHistory
{
    /// <summary>Adds one line. False if it could not be written (already logged).</summary>
    bool Append(RunSummary summary);
}

/// <summary>
/// history.jsonl: one line per finished run, appended and flushed. When the file passes 5 MB it becomes
/// history.1.jsonl (the one older file kept) and a new file starts. Never throws.
/// </summary>
public sealed class FileRunHistory : IRunHistory
{
    public const long DefaultMaxBytes = 5 * 1024 * 1024;

    private readonly string _path;
    private readonly long _maxBytes;
    private readonly FileLogger? _log;
    private readonly object _gate = new();

    public FileRunHistory(string path, FileLogger? log = null, long maxBytes = DefaultMaxBytes)
    {
        _path = path;
        _log = log;
        _maxBytes = maxBytes;
    }

    public string OldPath => Path.Combine(Path.GetDirectoryName(_path)!, Path.GetFileNameWithoutExtension(_path) + ".1.jsonl");

    public bool Append(RunSummary summary)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
                var info = new FileInfo(_path);
                if (info.Exists && info.Length >= _maxBytes)
                    File.Move(_path, OldPath, overwrite: true);
                var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(summary, JournalJson.Options) + "\n");
                using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
            {
                _log?.Error("Could not write the print history.", ex);
                return false;
            }
        }
    }

    /// <summary>Every readable line, oldest first (damaged lines skipped). Never throws.</summary>
    public List<RunSummary> Read()
    {
        var list = new List<RunSummary>();
        try
        {
            if (!File.Exists(_path))
                return list;
            foreach (var text in File.ReadLines(_path))
            {
                try
                {
                    if (JsonSerializer.Deserialize<RunSummary>(text, JournalJson.Options) is { } s)
                        list.Add(s);
                }
                catch (JsonException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Warn("Could not read the print history.", ex);
        }
        return list;
    }
}
