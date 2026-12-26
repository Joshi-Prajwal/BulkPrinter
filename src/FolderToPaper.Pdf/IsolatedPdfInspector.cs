using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FolderToPaper.Core;

namespace FolderToPaper.Pdf;

public sealed record WorkerRequest(string Path);

public sealed record WorkerAnswer(string Problem, int Pages, double[] Sizes);

[JsonSerializable(typeof(WorkerRequest))]
[JsonSerializable(typeof(WorkerAnswer))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
public sealed partial class WorkerJson : JsonSerializerContext;

/// <summary>
/// Reads PDFs in separate worker processes (FolderToPaper.PdfWorker.exe next to FolderToPaper.exe), at most
/// <see cref="Workers"/> at a time. Step 10 found PDFs that hang PDFium; in-process, one of them held PDFium for good and
/// stopped the rest of the scan. Here a file that takes longer than the limit, or crashes the worker, ends only that
/// worker: the file is "Cannot open this file" (TimedOut or Damaged) and the next file gets a fresh worker. Workers are in a
/// kill-on-close job, so they never outlive FolderToPaper. Never throws. Without the worker file it reads in-process.
/// </summary>
public sealed class IsolatedPdfInspector : IPdfInspector, IDisposable
{
    public const string WorkerFileName = "FolderToPaper.PdfWorker.exe";

    private readonly string _workerPath;
    private readonly TimeSpan _timeLimit;
    private readonly FileLogger? _log;
    private readonly KillOnCloseJob _job;
    private readonly ConcurrentBag<Worker> _idle = [];
    private readonly SemaphoreSlim _slots;
    private readonly IPdfInspector _fallback;
    private int _restarts;
    private bool _disposed;

    public IsolatedPdfInspector(FileLogger? log = null, TimeSpan? timeLimit = null, string? workerPath = null, int workers = 2)
    {
        _log = log;
        _timeLimit = timeLimit ?? TimeSpan.FromSeconds(10);
        _workerPath = workerPath ?? Path.Combine(AppContext.BaseDirectory, WorkerFileName);
        _slots = new SemaphoreSlim(workers, workers);
        Workers = workers;
        _job = new KillOnCloseJob(log);
        _fallback = new PdfiumInspector(log, _timeLimit);
        if (!File.Exists(_workerPath))
            log?.Warn("The PDF reader worker is missing; PDFs are read inside FolderToPaper.");
    }

    public int Workers { get; }

    /// <summary>How many workers were ended because of a slow or crashing file (tests and logs).</summary>
    public int Restarts => Volatile.Read(ref _restarts);

    /// <summary>Process ids of the workers alive now (tests).</summary>
    public IReadOnlyList<int> WorkerIds => _idle.Select(w => w.Process.Id).ToList();

    public async Task<PdfInfo> InspectAsync(string path, CancellationToken ct = default)
    {
        if (!File.Exists(_workerPath))
            return await _fallback.InspectAsync(path, ct).ConfigureAwait(false);
        try
        {
            await _slots.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return PdfInfo.Failed(PdfProblem.Cancelled);
        }
        Worker? worker = null;
        try
        {
            // The cheap checks first, as the in-process reader does (no worker needed).
            var file = new FileInfo(SafePath.ForOpen(path));
            if (!file.Exists) return PdfInfo.Failed(PdfProblem.NotFound);
            if (file.Length == 0) return PdfInfo.Failed(PdfProblem.EmptyFile);

            worker = TakeWorker();
            var request = JsonSerializer.Serialize(new WorkerRequest(path), WorkerJson.Default.WorkerRequest);
            await worker.Input.WriteLineAsync(request.AsMemory(), ct).ConfigureAwait(false);
            await worker.Input.FlushAsync(ct).ConfigureAwait(false);
            string? line;
            try
            {
                line = await worker.Output.ReadLineAsync(ct).AsTask().WaitAsync(_timeLimit, ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                _log?.Warn($"Reading a PDF took longer than {_timeLimit.TotalSeconds:0} s; its reader was ended and the next file goes on.");
                End(ref worker);
                return PdfInfo.Failed(PdfProblem.TimedOut);
            }
            catch (OperationCanceledException)
            {
                End(ref worker); // the answer may still come; this worker is no longer in step
                return PdfInfo.Failed(PdfProblem.Cancelled);
            }
            if (line is null)
            {
                _log?.Warn("The PDF reader stopped while reading a file (the file may be damaged); the next file goes on.");
                End(ref worker);
                return PdfInfo.Failed(PdfProblem.Damaged);
            }
            var answer = JsonSerializer.Deserialize(line, WorkerJson.Default.WorkerAnswer);
            if (answer is null || !Enum.TryParse<PdfProblem>(answer.Problem, out var problem))
                return PdfInfo.Failed(PdfProblem.Damaged);
            var sizes = new List<PageSize>(answer.Sizes.Length / 2);
            for (var i = 0; i + 1 < answer.Sizes.Length; i += 2)
                sizes.Add(new PageSize(answer.Sizes[i], answer.Sizes[i + 1]));
            return problem == PdfProblem.None ? new PdfInfo(answer.Pages, sizes, PdfProblem.None) : PdfInfo.Failed(problem);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            _log?.Warn("The PDF reader could not read a file.", ex);
            End(ref worker);
            return PdfInfo.Failed(PdfProblem.Damaged);
        }
        finally
        {
            if (worker is not null)
            {
                if (_disposed) End(ref worker);
                else _idle.Add(worker);
            }
            _slots.Release();
        }
    }

    private Worker TakeWorker()
    {
        while (_idle.TryTake(out var w))
        {
            if (!w.Process.HasExited) return w;
            w.Dispose();
        }
        var start = new ProcessStartInfo(_workerPath)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = false,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(_workerPath)!,
        };
        var process = Process.Start(start) ?? throw new InvalidOperationException("The PDF reader did not start.");
        _job.Add(process.Id);
        return new Worker(process);
    }

    private void End(ref Worker? worker)
    {
        if (worker is null) return;
        Interlocked.Increment(ref _restarts);
        worker.Kill();
        worker.Dispose();
        worker = null;
    }

    public void Dispose()
    {
        _disposed = true;
        while (_idle.TryTake(out var w))
        {
            w.Kill();
            w.Dispose();
        }
        _job.Dispose();
    }

    private sealed class Worker(Process process) : IDisposable
    {
        public Process Process { get; } = process;
        public StreamWriter Input { get; } = process.StandardInput;
        public StreamReader Output { get; } = process.StandardOutput;

        public void Kill()
        {
            try { if (!Process.HasExited) Process.Kill(); Process.WaitForExit(5000); }
            catch (Exception) { }
        }

        public void Dispose()
        {
            try { Input.Dispose(); } catch (Exception) { }
            Process.Dispose();
        }
    }
}
