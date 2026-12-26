using System.Windows.Threading;
using FolderToPaper.Core;

namespace FolderToPaper.App.Services;

/// <summary>
/// TEST ONLY (step 10): FOLDERTOPAPER_INJECT_CRASH=ui:N, thread:N or task:N makes FolderToPaper throw an unhandled exception
/// on the screen thread, on a background thread, or in an unobserved task, right after the N-th file was sent. Used to
/// prove the crash handling and the recovery. Without the variable nothing changes.
/// </summary>
public sealed record CrashInjection(string Where, int AfterFiles)
{
    public const string Variable = "FOLDERTOPAPER_INJECT_CRASH";

    public static CrashInjection? FromEnvironment(FileLogger log)
    {
        var value = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split(':');
        if (parts.Length != 2 || parts[0] is not ("ui" or "thread" or "task") || !int.TryParse(parts[1], out var n) || n < 1)
            return null;
        log.Warn($"TEST: a crash will be injected on {parts[0]} after {n} file(s) ({Variable}).");
        return new CrashInjection(parts[0], n);
    }
}

public sealed class CrashInjectingEngine(IPrintEngine inner, CrashInjection crash, Dispatcher dispatcher) : IPrintEngine
{
    private int _sent;

    public async Task<PrintFileResult> PrintFileAsync(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct)
    {
        var result = await inner.PrintFileAsync(request, progress, ct);
        if (result.Outcome == PrintOutcome.Sent && Interlocked.Increment(ref _sent) == crash.AfterFiles)
            Inject();
        return result;
    }

    private void Inject()
    {
        var error = new InvalidOperationException($"Injected test crash on {crash.Where} after {crash.AfterFiles} file(s).");
        switch (crash.Where)
        {
            case "ui":
                dispatcher.BeginInvoke(() => throw error);
                break;
            case "thread":
                new Thread(() => throw error) { IsBackground = true }.Start();
                break;
            default:
                _ = Task.Run(() => throw error); // never awaited: it becomes unobserved
                Task.Run(async () =>
                {
                    for (var i = 0; i < 20; i++) { await Task.Delay(100); GC.Collect(); GC.WaitForPendingFinalizers(); }
                });
                break;
        }
    }
}
