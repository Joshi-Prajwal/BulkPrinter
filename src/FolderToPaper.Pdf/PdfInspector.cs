using FolderToPaper.Core;

namespace FolderToPaper.Pdf;

public interface IPdfInspector
{
    /// <summary>Reads page count and page sizes. Never throws; problems come back in <see cref="PdfInfo.Problem"/>.</summary>
    Task<PdfInfo> InspectAsync(string path, CancellationToken ct = default);
}

/// <summary>
/// PDFium-based inspector. Files are opened read-only by .NET and handed to PDFium through a callback.
/// Each file has a time limit (10 s by default). PDFium is not thread-safe, so files are read one at a time
/// inside PDFium even when several callers ask at once.
/// </summary>
public sealed class PdfiumInspector : IPdfInspector
{
    private readonly TimeSpan _timeLimit;
    private readonly FileLogger? _log;

    public PdfiumInspector(FileLogger? log = null, TimeSpan? timeLimit = null)
    {
        _log = log;
        _timeLimit = timeLimit ?? TimeSpan.FromSeconds(10);
    }

    public async Task<PdfInfo> InspectAsync(string path, CancellationToken ct = default)
    {
        try
        {
            var file = new FileInfo(SafePath.ForOpen(path));
            if (!file.Exists)
                return PdfInfo.Failed(PdfProblem.NotFound);
            if (file.Length == 0)
                return PdfInfo.Failed(PdfProblem.EmptyFile);
            if (file.Length > uint.MaxValue)
                return PdfInfo.Failed(PdfProblem.TooLarge); // PDFium's file callback is limited to 4 GB on Windows
        }
        catch (Exception ex)
        {
            _log?.Warn("Could not read file details.", ex);
            return PdfInfo.Failed(PdfProblem.NoAccess);
        }

        try
        {
            await Pdfium.Gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return PdfInfo.Failed(PdfProblem.Cancelled);
        }

        // The gate is released when PDFium is really finished, even if we stop waiting earlier,
        // so PDFium is never used by two threads at once.
        var work = Task.Run(() => InspectLocked(path), CancellationToken.None);
        _ = work.ContinueWith(_ => Pdfium.Gate.Release(), TaskScheduler.Default);

        try
        {
            return await work.WaitAsync(_timeLimit, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _log?.Warn($"Reading a PDF took longer than {_timeLimit.TotalSeconds:0} s; gave up on it.");
            return PdfInfo.Failed(PdfProblem.TimedOut);
        }
        catch (OperationCanceledException)
        {
            return PdfInfo.Failed(PdfProblem.Cancelled);
        }
        catch (Exception ex)
        {
            _log?.Error("Unexpected error while reading a PDF.", ex);
            return PdfInfo.Failed(PdfProblem.Damaged);
        }
    }

    private PdfInfo InspectLocked(string path)
    {
        using var document = PdfiumDocument.Open(path, out var problem, _log);
        if (document is null)
            return PdfInfo.Failed(problem);

        var count = document.PageCount;
        var sizes = new PageSize[count];
        for (var i = 0; i < count; i++)
            sizes[i] = document.PageSize(i); // crop box (or media box) with /Rotate applied, as PDFium will print it
        return new PdfInfo(count, sizes, PdfProblem.None);
    }
}
