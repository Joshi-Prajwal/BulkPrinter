using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FolderToPaper.Core;

public static class JournalTypes
{
    public const string RunStarted = "RunStarted";
    /// <summary>The runner took the file (an Office file is then turned into a PDF; nothing is sent yet).</summary>
    public const string ItemStarting = "ItemStarting";

    /// <summary>Written and flushed immediately before the print engine is called (step 08).</summary>
    public const string ItemPrinting = "ItemPrinting";
    public const string ItemResult = "ItemResult";
    public const string RunPaused = "RunPaused";
    public const string RunResumed = "RunResumed";
    public const string RunFinished = "RunFinished";

    /// <summary>How the wait for a Sent file's Windows queue job ended (QueueWaitKind in "queue").</summary>
    public const string QueueResult = "QueueResult";

    /// <summary>The job left the queue normally: the file is Printed.</summary>
    public const string ItemConfirmed = "ItemConfirmed";
    public const string QueueAttention = "QueueAttention";
    public const string QueueCleared = "QueueCleared";
}

/// <summary>One line of journal.jsonl. Only the fields of its Type are set; the others are left out of the file.</summary>
public sealed record JournalLine
{
    public string Type { get; init; } = "";
    public DateTime Time { get; init; }
    public string? RunId { get; init; }
    public string? Printer { get; init; }
    public RunSettings? Settings { get; init; }
    public IReadOnlyList<JournalItem>? Items { get; init; }
    public int? Index { get; init; }
    public string? Path { get; init; }
    public PrintOutcome? Outcome { get; init; }
    public PrintErrorCode? ErrorCode { get; init; }
    public string? Message { get; init; }
    public string? Reason { get; init; }
    public RunEnd? State { get; init; }
    public QueueWaitKind? Queue { get; init; }

    /// <summary>Page counts the Windows queue showed for the job (information only).</summary>
    public int? PagesPrinted { get; init; }
    public int? TotalPages { get; init; }

    /// <summary>RunStarted: the saved setting used (its options are in Settings, the snapshot).</summary>
    public string? SavedSetting { get; init; }

    /// <summary>RunStarted after a crash: files of the interrupted run that are not printed again.</summary>
    public IReadOnlyList<JournalCarried>? Carried { get; init; }

    /// <summary>
    /// RunStarted: the journal format. 2 (step 08): every engine call has an ItemPrinting line. Missing (older journals):
    /// ItemStarting itself means "maybe sent", as before.
    /// </summary>
    public int? Format { get; init; }
}

public sealed record JournalItem(int Index, string Path, string Name, long Size, DateTime ModifiedUtc, int Pages);

/// <summary>A file carried over from an interrupted run: already Sent, or "Check the printer" (Unknown).</summary>
public sealed record JournalCarried(string Path, string Name, long Size, DateTime ModifiedUtc, int Pages, RecoveredStatus Status);

public static class JournalJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };
}

public interface IRunJournal
{
    /// <summary>Writes one line and forces it to disk before returning. False if it could not be written (already logged).</summary>
    bool Append(JournalLine line);

    /// <summary>The run ended normally: close the file and keep it as journal.last.jsonl.</summary>
    void Complete();

    /// <summary>The run did not end normally: close the file and leave it for recovery.</summary>
    void Close();
}

/// <summary>
/// journal.jsonl: one JSON object per line. Every line is written through the OS cache and flushed to the disk
/// (FlushFileBuffers) before Append returns, so a line that Append confirmed survives a power cut.
/// A RunStarted line starts a new file; an older journal is moved to journal.last.jsonl first.
/// Never throws.
/// </summary>
public sealed class FileRunJournal : IRunJournal, IDisposable
{
    private readonly string _path;
    private readonly FileLogger? _log;
    private FileStream? _stream;

    public FileRunJournal(string path, FileLogger? log = null)
    {
        _path = path;
        _log = log;
    }

    public string FilePath => _path;
    public string LastPath => LastPathFor(_path);

    public static string LastPathFor(string path) =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, System.IO.Path.GetFileNameWithoutExtension(path) + ".last.jsonl");

    public bool Append(JournalLine line)
    {
        try
        {
            if (line.Type == JournalTypes.RunStarted)
            {
                CloseStream();
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(_path))!);
                if (File.Exists(_path))
                    File.Move(_path, LastPath, overwrite: true);
            }
            _stream ??= new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(line, JournalJson.Options) + "\n");
            _stream.Write(bytes);
            _stream.Flush(flushToDisk: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            _log?.Error("Could not write the print journal.", ex);
            CloseStream();
            return false;
        }
    }

    public void Complete()
    {
        CloseStream();
        try
        {
            if (File.Exists(_path))
                File.Move(_path, LastPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Warn("Could not archive the print journal.", ex);
        }
    }

    public void Close() => CloseStream();

    public void Dispose() => CloseStream();

    private void CloseStream()
    {
        try
        {
            _stream?.Dispose();
        }
        catch (IOException ex)
        {
            _log?.Warn("Closing the print journal failed.", ex);
        }
        _stream = null;
    }

    /// <summary>
    /// Reads every line that can be understood. A damaged line (for example half-written in a power cut) is skipped;
    /// the lines before it still count. Never throws: an unreadable file gives an empty list.
    /// </summary>
    public static List<JournalLine> Read(string path, FileLogger? log = null)
    {
        var lines = new List<JournalLine>();
        try
        {
            if (!File.Exists(path))
                return lines;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var bad = 0;
            while (reader.ReadLine() is { } text)
            {
                if (string.IsNullOrWhiteSpace(text))
                    continue;
                try
                {
                    if (JsonSerializer.Deserialize<JournalLine>(text, JournalJson.Options) is { Type.Length: > 0 } line)
                        lines.Add(line);
                    else
                        bad++;
                }
                catch (JsonException)
                {
                    bad++;
                }
            }
            if (bad > 0)
                log?.Warn($"The print journal had {bad} damaged line(s); they were ignored.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log?.Error("Could not read the print journal.", ex);
        }
        return lines;
    }
}

/// <summary>Printed: the queue confirmed it. Sent: sent, not confirmed (never printed again either).</summary>
public enum RecoveredStatus { Sent, Unknown, Waiting, Printed }

/// <summary>One file of an interrupted run. CarriedOver: it came from an even earlier interrupted run (never printed again).</summary>
public sealed record RecoveredFile(JournalItem File, RecoveredStatus Status, bool CarriedOver = false);

/// <summary>What happened in a run that did not finish (FolderToPaper or the PC stopped mid-run).</summary>
public sealed class RecoveryReport
{
    public RecoveryReport(string runId, DateTime startedUtc, RunSettings settings, IReadOnlyList<RecoveredFile> files)
    {
        RunId = runId;
        StartedUtc = startedUtc;
        Settings = settings;
        Files = files;
    }

    public string RunId { get; }
    public DateTime StartedUtc { get; }
    public RunSettings Settings { get; }

    /// <summary>The saved setting the interrupted run used, if any.</summary>
    public string? SavedSetting { get; init; }
    public IReadOnlyList<RecoveredFile> Files { get; }

    /// <summary>Printed or sent: neither is printed again.</summary>
    public int Sent => Files.Count(f => f.Status is RecoveredStatus.Sent or RecoveredStatus.Printed);
    public int Printed => Files.Count(f => f.Status == RecoveredStatus.Printed);
    public int NeedsChecking => Files.Count(f => f.Status == RecoveredStatus.Unknown);
    public int Waiting => Files.Count(f => f.Status == RecoveredStatus.Waiting);

    /// <summary>For example "FolderToPaper closed while printing. 37 files were sent. 1 file needs checking. 462 files are waiting."</summary>
    public string Message
    {
        get
        {
            var text = new StringBuilder("FolderToPaper closed while printing.");
            text.Append(Sent switch
            {
                0 => " No files were printed or sent.",
                1 => " 1 file was printed or sent.",
                _ => $" {N(Sent)} files were printed or sent.",
            });
            if (NeedsChecking > 0)
                text.Append(NeedsChecking == 1 ? " 1 file needs checking." : $" {N(NeedsChecking)} files need checking.");
            text.Append(Waiting switch
            {
                0 => " No files are waiting.",
                1 => " 1 file is waiting.",
                _ => $" {N(Waiting)} files are waiting.",
            });
            return text.ToString();
        }
    }

    /// <summary>"Continue with the 462 files", or null when nothing is waiting.</summary>
    public string? ContinueText => Waiting switch
    {
        0 => null,
        1 => "Continue with the 1 file",
        _ => $"Continue with the {N(Waiting)} files",
    };

    public const string StartOverText = "Start over";
    public const string CloseText = "Close";

    /// <summary>The file that needs checking, if any, in plain words for the screen.</summary>
    public string? CheckText => NeedsChecking == 0 ? null
        : "Check the printer for this file before printing it again: " +
          string.Join(", ", Files.Where(f => f.Status == RecoveredStatus.Unknown).Select(f => f.File.Name)) + ".";

    /// <summary>
    /// A new run with only the Waiting files, in their original order and with the original settings.
    /// Sent files and the file that needs checking are never in it.
    /// </summary>
    public RunPlan ResumePlan() => RunPlan.FromTicked(ResumeItems(), Settings, CarriedItems(), SavedSetting);

    /// <summary>The Sent and "Check the printer" files, for the new journal and history (never printed again).</summary>
    public List<PrintJobItem> CarriedItems() =>
        Files.Where(f => f.Status != RecoveredStatus.Waiting).Select(f =>
        {
            var item = ItemFor(f);
            item.Status = f.Status switch { RecoveredStatus.Printed => JobStatus.Printed, RecoveredStatus.Sent => JobStatus.Sent, _ => JobStatus.CheckThePrinter };
            item.IsTicked = false;
            return item;
        }).ToList();

    private static PrintJobItem ItemFor(RecoveredFile f)
    {
        var item = new PrintJobItem(f.File.Path, f.File.Name,
            f.File.ModifiedUtc == default ? default : f.File.ModifiedUtc.ToLocalTime(), f.File.Size);
        item.Apply(new PdfInfo(f.File.Pages, [], PdfProblem.None));
        return item;
    }

    public List<PrintJobItem> ResumeItems() =>
        Files.Where(f => f.Status == RecoveredStatus.Waiting).Select(ItemFor).ToList();

    private static string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
}

/// <summary>Looks at journal.jsonl on start. Never throws.</summary>
public sealed class RecoveryService
{
    private readonly string _path;
    private readonly FileLogger? _log;

    public RecoveryService(string journalPath, FileLogger? log = null)
    {
        _path = journalPath;
        _log = log;
    }

    /// <summary>
    /// Null when there is nothing to recover: no journal, no readable RunStarted, or the run finished.
    /// Otherwise each file of the run is: Sent (a Sent result was written), Unknown (the engine was called for it, or its
    /// result was Unknown: "Check the printer", never printed again by itself), or Waiting (everything else; nothing of it
    /// was sent, so printing it is safe). Only the last journal line about a file counts.
    /// Journal format 2: ItemStarting without ItemPrinting (for example a crash while Office prepared the file) is Waiting;
    /// ItemPrinting without a result is Unknown. Older journals have no ItemPrinting, so there ItemStarting is Unknown.
    /// </summary>
    public RecoveryReport? Inspect()
    {
        var lines = FileRunJournal.Read(_path, _log);
        var start = lines.FindLastIndex(l => l.Type == JournalTypes.RunStarted);
        if (start < 0 || lines[start].Items is not { } items || lines[start].Settings is not { } settings)
            return null;
        var run = lines.Skip(start).ToList();
        if (run.Any(l => l.Type == JournalTypes.RunFinished))
            return null;

        var status = items.ToDictionary(i => i.Index, _ => RecoveredStatus.Waiting);
        var printingLines = lines[start].Format >= 2;
        foreach (var line in run)
        {
            if (line.Index is not { } index || !status.ContainsKey(index))
                continue;
            if (line.Type == JournalTypes.ItemStarting)
                status[index] = printingLines ? RecoveredStatus.Waiting : RecoveredStatus.Unknown;
            else if (line.Type == JournalTypes.ItemPrinting)
                status[index] = RecoveredStatus.Unknown;
            else if (line.Type == JournalTypes.ItemResult)
                status[index] = line.Outcome switch
                {
                    PrintOutcome.Sent => RecoveredStatus.Sent,
                    PrintOutcome.NotSent => RecoveredStatus.Waiting,
                    _ => RecoveredStatus.Unknown,
                };
            else if (line.Type == JournalTypes.ItemConfirmed && status[index] == RecoveredStatus.Sent)
                status[index] = RecoveredStatus.Printed;
            else if (line.Type == JournalTypes.QueueResult && line.Queue is QueueWaitKind.CancelledInWindows or QueueWaitKind.TimedOut)
                status[index] = RecoveredStatus.Unknown; // part of it may have printed: the user checks
        }
        var files = items.OrderBy(i => i.Index).Select(i => new RecoveredFile(i, status[i.Index])).ToList();
        var carried = lines[start].Carried ?? [];
        files.AddRange(carried.Select((c, k) => new RecoveredFile(
            new JournalItem(-1 - k, c.Path, c.Name, c.Size, c.ModifiedUtc, c.Pages),
            c.Status is RecoveredStatus.Sent or RecoveredStatus.Printed ? c.Status : RecoveredStatus.Unknown, CarriedOver: true)));
        return new RecoveryReport(lines[start].RunId ?? "", lines[start].Time, settings, files) { SavedSetting = lines[start].SavedSetting };
    }

    /// <summary>"Start over" or after the recovery was dealt with: keep the old journal as journal.last.jsonl.</summary>
    public void Discard()
    {
        try
        {
            if (File.Exists(_path))
                File.Move(_path, FileRunJournal.LastPathFor(_path), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Warn("Could not put the old print journal aside.", ex);
        }
    }
}
