namespace FolderToPaper.Core;

public enum ConvertOutcome
{
    Converted,
    NeedsPassword,
    /// <summary>Office could not open the file (damaged, or not really an Office file).</summary>
    CannotOpen,
    /// <summary>Office took longer than the limit; our Office program was ended.</summary>
    TimedOut,
    /// <summary>Stop now was pressed; our Office program was ended. Nothing was printed.</summary>
    Cancelled,
    /// <summary>The user has this Office program open. We never use it; the run waits until it is closed.</summary>
    OfficeOpen,
    /// <summary>This Office program is not installed.</summary>
    NoOffice,
    /// <summary>Office opened the file but could not save it as a PDF.</summary>
    Failed,
}

public sealed record ConvertResult(ConvertOutcome Outcome, OfficeApp? App = null)
{
    public static readonly ConvertResult Converted = new(ConvertOutcome.Converted);
}

/// <summary>
/// Turns a Word, Excel or PowerPoint file into a PDF with the user's own Microsoft Office (step 08).
/// One file at a time. Never throws. Never uses an Office program the user has open.
/// </summary>
public interface IOfficeConverter
{
    /// <summary>At least one of Word, Excel and PowerPoint is installed.</summary>
    bool IsInstalled { get; }

    /// <summary>Office programs open on this PC that FolderToPaper did not start.</summary>
    IReadOnlyList<OfficeApp> OpenByUser();

    /// <summary>Writes <paramref name="targetPdf"/>. Cancelling ends our Office program and returns Cancelled.</summary>
    Task<ConvertResult> ConvertAsync(string sourcePath, string targetPdf, CancellationToken ct);

    /// <summary>Quits every Office program this converter started (end of a run, or the app closing). Never throws.</summary>
    void EndSession();
}

/// <summary>
/// Temporary PDFs made from Office files: %TEMP%\FolderToPaper\convert\&lt;unique&gt;.pdf. Each one is deleted after its
/// file finished; whatever is left after a crash is removed at the next start (only one FolderToPaper runs at a time).
/// </summary>
public static class OfficeTemp
{
    public static string DefaultFolder { get; } = Path.Combine(Path.GetTempPath(), "FolderToPaper", "convert");

    public static string NewPdfPath(string folder)
    {
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "bp-" + Guid.NewGuid().ToString("N") + ".pdf");
    }

    /// <summary>Deletes one temporary PDF. Never throws.</summary>
    public static void Delete(string? path, FileLogger? log = null)
    {
        if (path is null) return;
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.Warn("Could not delete a temporary PDF.", ex);
        }
    }

    /// <summary>Start-up: removes temporary PDFs left by an earlier run. Returns how many. Never throws.</summary>
    public static int CleanStale(string folder, FileLogger? log = null)
    {
        var removed = 0;
        try
        {
            if (!Directory.Exists(folder))
                return 0;
            foreach (var file in Directory.EnumerateFiles(folder, "bp-*.pdf"))
            {
                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log?.Warn("Could not delete an old temporary PDF.", ex);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.Warn("Could not look for old temporary PDFs.", ex);
        }
        if (removed > 0)
            log?.Info($"Removed {removed} temporary PDF(s) left from an earlier run.");
        return removed;
    }
}

/// <summary>
/// Scripted converter for tests: results in order (default Converted, writing a copy of <see cref="PdfToCopy"/>),
/// an optional wait, and what the user has open.
/// </summary>
public sealed class FakeOfficeConverter : IOfficeConverter
{
    private readonly Queue<ConvertResult> _script = new();
    private readonly object _gate = new();

    public bool IsInstalled { get; set; } = true;
    public List<OfficeApp> UserOpen { get; } = [];
    public List<(string Source, string Target)> Calls { get; } = [];
    public string? PdfToCopy { get; set; }
    public TimeSpan Delay { get; set; }
    public int SessionsEnded { get; private set; }

    /// <summary>Set when a conversion starts (tests use it to press Stop or to "crash" mid-conversion).</summary>
    public TaskCompletionSource Started { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public FakeOfficeConverter Then(ConvertResult result)
    {
        lock (_gate) _script.Enqueue(result);
        return this;
    }

    public IReadOnlyList<OfficeApp> OpenByUser()
    {
        lock (_gate) return UserOpen.ToList();
    }

    public async Task<ConvertResult> ConvertAsync(string sourcePath, string targetPdf, CancellationToken ct)
    {
        ConvertResult? scripted;
        lock (_gate)
        {
            Calls.Add((sourcePath, targetPdf));
            scripted = _script.Count > 0 ? _script.Dequeue() : null;
        }
        Started.TrySetResult();
        try
        {
            if (Delay > TimeSpan.Zero)
                await Task.Delay(Delay, ct);
            else
                ct.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            return new ConvertResult(ConvertOutcome.Cancelled);
        }
        finally
        {
            Started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        var result = scripted ?? ConvertResult.Converted;
        if (result.Outcome == ConvertOutcome.Converted)
        {
            if (PdfToCopy is not null) File.Copy(PdfToCopy, targetPdf, overwrite: true);
            else File.WriteAllText(targetPdf, "%PDF-1.4 fake");
        }
        return result;
    }

    public void EndSession() => SessionsEnded++;
}
