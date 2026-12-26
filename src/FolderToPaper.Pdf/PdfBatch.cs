using FolderToPaper.Core;

namespace FolderToPaper.Pdf;

public static class PdfBatch
{
    /// <summary>
    /// Inspects files with limited parallelism (default 3) and reports each result as it arrives.
    /// Stops quietly when cancelled. onResult is called on a background thread.
    /// </summary>
    public static async Task InspectAllAsync(
        IReadOnlyList<string> paths, IPdfInspector inspector, Action<int, PdfInfo> onResult,
        CancellationToken ct, int parallel = 3)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct };
        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, paths.Count), options, async (index, token) =>
            {
                var info = await inspector.InspectAsync(paths[index], token).ConfigureAwait(false);
                if (!token.IsCancellationRequested && info.Problem != PdfProblem.Cancelled)
                    onResult(index, info);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The user chose another folder.
        }
    }
}
