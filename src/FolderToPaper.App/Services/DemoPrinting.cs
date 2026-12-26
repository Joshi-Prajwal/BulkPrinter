using System.IO;
using FolderToPaper.Core;
using FolderToPaper.Printing;

namespace FolderToPaper.App.Services;

/// <summary>
/// Demo mode only (FOLDERTOPAPER_FAKE_PRINTERS=1, with the pretend printers): pretends to print, so every screen can be
/// tried and photographed without a printer. Nothing is ever sent anywhere. A file whose name contains "unknown" ends
/// as "Check the printer"; the pretend offline printer is "not available".
/// </summary>
public sealed class DemoPrintEngine(IPrinterCatalog catalog) : IPrintEngine
{
    public TimeSpan PageDelay { get; init; } = TimeSpan.FromMilliseconds(150);

    public async Task<PrintFileResult> PrintFileAsync(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct)
    {
        var name = Path.GetFileName(request.FilePath);
        if (catalog.GetStatus(request.PrinterName) == PrinterStatus.Offline)
        {
            await Task.Delay(500, CancellationToken.None);
            return PrintFileResult.NotSent(PrintErrorCode.PrinterUnavailable, name);
        }
        const int pages = 4;
        var submitted = DateTime.UtcNow;
        for (var page = 0; page < pages; page++)
        {
            if (ct.IsCancellationRequested)
                return page == 0
                    ? PrintFileResult.NotSent(PrintErrorCode.Cancelled, name)
                    : new PrintFileResult { Outcome = PrintOutcome.Unknown, ErrorCode = PrintErrorCode.Cancelled, Message = PrintMessages.CheckPrinter, DocumentName = name };
            await Task.Delay(PageDelay, CancellationToken.None);
            progress?.Report(new PrintProgress(page + 1, pages));
        }
        if (name.Contains("unknown", StringComparison.OrdinalIgnoreCase))
            return new PrintFileResult { Outcome = PrintOutcome.Unknown, ErrorCode = PrintErrorCode.Unknown, Message = PrintMessages.CheckPrinter, DocumentName = name };
        return new PrintFileResult { Outcome = PrintOutcome.Sent, PagesSent = pages, Jobs = 1, DocumentName = name, SubmittedAtUtc = submitted };
    }
}

/// <summary>
/// Demo mode only: a pretend Windows queue. "paperout" in a file name: the printer needs attention for a few seconds
/// ("Out of paper"), then carries on by itself. "cancelled": the job is cancelled in Windows.
/// </summary>
public sealed class DemoQueueGate : IPrinterQueueGate
{
    public TimeSpan AttentionTime { get; init; } = TimeSpan.FromSeconds(6);

    public Task WaitUntilReadyAsync(string printerName, CancellationToken ct) => Task.CompletedTask;

    public async Task<QueueWaitResult> ConfirmAsync(string printerName, PrintFileResult result, IProgress<string?>? attention, CancellationToken ct)
    {
        if (result.DocumentName.Contains("cancelled", StringComparison.OrdinalIgnoreCase))
            return new QueueWaitResult(QueueWaitKind.CancelledInWindows);
        if (!result.DocumentName.Contains("paperout", StringComparison.OrdinalIgnoreCase))
            return QueueWaitResult.LeftNormally;
        attention?.Report("Out of paper");
        try
        {
            await Task.Delay(AttentionTime, ct);
        }
        finally
        {
            attention?.Report(null);
        }
        return QueueWaitResult.LeftNormally;
    }
}
