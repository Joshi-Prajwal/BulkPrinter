using System.Diagnostics;

namespace FolderToPaper.Core;

public sealed class JobRunnerOptions
{
    public IPrinterQueueGate Gate { get; init; } = OpenQueueGate.Instance;
    public IPowerRequest? Power { get; init; }
    public IRunJournal? Journal { get; init; }
    public IRunHistory? History { get; init; }
    public FileLogger? Log { get; init; }

    /// <summary>Reads a file again when it changed after it was checked (page count and paper may differ).</summary>
    public Func<string, CancellationToken, Task<PdfInfo>>? Inspect { get; init; }

    public Func<string, FileStamp?> Stat { get; init; } = FileStamp.Read;

    /// <summary>A busy (locked) file is tried this many more times, this far apart. Safe: nothing was sent.</summary>
    public int BusyRetries { get; init; } = 2;
    public TimeSpan BusyRetryDelay { get; init; } = TimeSpan.FromSeconds(3);
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    /// <summary>Files that ended Printed are added here (the "already printed" notice).</summary>
    public IPrintedFiles? PrintedFiles { get; init; }

    /// <summary>Writes the run report after a run that ended normally (also after Stop); returns the HTML path or null. Must not throw.</summary>
    public Func<RunPlan, RunSummary, string?>? WriteReport { get; init; }

    /// <summary>Microsoft Print to PDF (and developer tools): print each file to its own file. Null for paper.</summary>
    public Func<RunFile, string?>? OutputFileFor { get; init; }

    /// <summary>Turns Office files into a temporary PDF before printing. Null: Office files fail with a plain reason.</summary>
    public IOfficeConverter? Office { get; init; }

    /// <summary>Where the temporary PDFs of Office files go (deleted after each file).</summary>
    public string ConvertFolder { get; init; } = OfficeTemp.DefaultFolder;
}

/// <summary>
/// Runs a <see cref="RunPlan"/> strictly one file at a time: the next file is handed to the engine only after the
/// previous result is back. Pause and "stop after this file" act between files; "stop now" cancels the current file.
/// Nothing is ever retried by itself when its outcome is unknown. See docs/ARCHITECTURE.md, "Job runner".
/// </summary>
public sealed class JobRunner
{
    private enum Step { Advance, Again, Stop }

    private readonly IPrintEngine _engine;
    private readonly JobRunnerOptions _o;
    private readonly object _lock = new();

    private Task<RunSummary>? _run;
    private RunState _state = RunState.Idle;
    private bool _pauseRequested;
    private bool _stopRequested;
    private bool _stopNow;
    private TaskCompletionSource<ResumeDecision>? _resume;
    private CancellationTokenSource? _fileCts;
    private bool _warned;
    private bool _queueAttention;
    private bool _notConfirmedWarned;
    private volatile bool _halted;

    public JobRunner(IPrintEngine engine, JobRunnerOptions? options = null)
    {
        _engine = engine;
        _o = options ?? new JobRunnerOptions();
    }

    public event EventHandler? StateChanged;
    public event EventHandler<RunWarning>? Warning;

    public RunState State { get { lock (_lock) return _state; } }
    public RunEnd End { get; private set; }
    public PauseReason PauseReason { get; private set; }
    public string? PauseMessage { get; private set; }

    /// <summary>Starts the run. Calling it while a run is active starts nothing and returns the active run.</summary>
    public Task<RunSummary> RunAsync(RunPlan plan, IProgress<RunProgress>? progress = null, CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (_run is { IsCompleted: false })
            {
                _o.Log?.Warn("Print was pressed while a run was active; ignored.");
                return _run;
            }
            _pauseRequested = _stopRequested = _stopNow = _warned = _queueAttention = _notConfirmedWarned = false;
            _resume = null;
            End = RunEnd.None;
            PauseReason = PauseReason.None;
            PauseMessage = null;
            _state = RunState.Running;
            _run = Task.Run(() => RunCoreAsync(plan, progress, ct), CancellationToken.None);
        }
        RaiseState();
        return _run;
    }

    /// <summary>Finishes the current file, then waits for Resume.</summary>
    public void Pause() => Change(() =>
    {
        if (_state != RunState.Running) return false;
        _pauseRequested = true;
        _state = RunState.Pausing;
        return true;
    });

    /// <summary>Continues a paused run. After "Check the printer", PrintAgain prints that file once more.</summary>
    public void Resume(ResumeDecision decision = ResumeDecision.Continue) => Change(() =>
    {
        if (decision == ResumeDecision.Stop)
        {
            _stopRequested = true;
            if (_state is RunState.Running or RunState.Pausing) _state = RunState.Stopping;
            return _resume?.TrySetResult(ResumeDecision.Stop) ?? true;
        }
        if (_state == RunState.Pausing)
        {
            _pauseRequested = false;
            _state = RunState.Running;
            return true;
        }
        return _state == RunState.Paused && (_resume?.TrySetResult(decision) ?? false);
    });

    /// <summary>
    /// The default stop: finishes the current file, then ends. The other files stay Waiting.
    /// While the printer needs attention the current file is already sent, so the wait for it ends at once.
    /// </summary>
    public void StopAfterThisFile() => Change(() =>
    {
        if (_state is RunState.Idle or RunState.Finished) return false;
        _stopRequested = true;
        if (_state != RunState.Paused) _state = RunState.Stopping;
        _resume?.TrySetResult(ResumeDecision.Stop);
        if (_queueAttention)
        {
            try { _fileCts?.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        return true;
    });

    /// <summary>
    /// FolderToPaper is crashing (step 10): from now on no file starts and nothing more is written to the journal, so the
    /// journal stays exactly as it was (no RunFinished) and the next start offers recovery. A file already handed to the
    /// engine keeps its ItemPrinting line, so recovery shows it as "Check the printer" and never prints it again by itself.
    /// </summary>
    public void Halt()
    {
        _halted = true;
        _o.Log?.Warn("The run was halted because FolderToPaper is closing after a problem.");
    }

    public bool IsHalted => _halted;

    /// <summary>Cancels the current file. If it had started printing, it becomes "Check the printer".</summary>
    public void StopNow() => Change(() =>
    {
        if (_state is RunState.Idle or RunState.Finished) return false;
        _stopRequested = _stopNow = true;
        if (_state != RunState.Paused) _state = RunState.Stopping;
        _resume?.TrySetResult(ResumeDecision.Stop);
        try { _fileCts?.Cancel(); }
        catch (ObjectDisposedException) { }
        return true;
    });

    private void Change(Func<bool> change)
    {
        bool changed;
        lock (_lock) changed = change();
        if (changed) RaiseState();
    }

    private void SetState(RunState state)
    {
        lock (_lock) _state = state;
        RaiseState();
    }

    private void RaiseState()
    {
        try { StateChanged?.Invoke(this, EventArgs.Empty); }
        catch (Exception ex) { _o.Log?.Error("A run state handler failed.", ex); }
    }

    private void Warn(string message, bool onceOnly = true)
    {
        if (onceOnly && _warned) return;
        _warned = true;
        try { Warning?.Invoke(this, new RunWarning(message)); }
        catch (Exception ex) { _o.Log?.Error("A run warning handler failed.", ex); }
    }

    private void Journal(JournalLine line)
    {
        if (_halted) return; // after a crash the journal must stay as it was
        if (_o.Journal is { } journal && !journal.Append(line with { Time = DateTime.UtcNow }))
            Warn(RunMessages.JournalFailed);
    }

    private async Task<RunSummary> RunCoreAsync(RunPlan plan, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        var startedUtc = DateTime.UtcNow;
        var clock = Stopwatch.StartNew();
        var files = plan.Files.ToArray(); // updated when a file changed on disk
        var durations = new Queue<TimeSpan>();
        var done = 0;
        var end = RunEnd.Interrupted;
        var powerHeld = false;

        void Report(int index, int pages, int totalPages) => progress?.Report(new RunProgress(
            done, files.Length, index, index < files.Length ? files[index].Name : null, pages, totalPages, clock.Elapsed,
            TimeLeftWords.Estimate(durations, done, files.Length - done)));

        void HoldPower(bool hold)
        {
            if (hold == powerHeld || _o.Power is not { } power) return;
            try
            {
                if (hold) power.Acquire(); else power.Release();
                powerHeld = hold;
            }
            catch (Exception ex) { _o.Log?.Warn("Keep-awake request failed.", ex); }
        }

        async Task<Step> WaitAsync(PauseReason reason, string message)
        {
            TaskCompletionSource<ResumeDecision> resume;
            lock (_lock)
            {
                if (_stopRequested) return Step.Stop;
                resume = _resume = new TaskCompletionSource<ResumeDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pauseRequested = false;
                PauseReason = reason;
                PauseMessage = message;
                _state = RunState.Paused;
            }
            Journal(new JournalLine { Type = JournalTypes.RunPaused, Reason = reason.ToString() });
            HoldPower(false); // a paused run may wait for hours; let the PC sleep meanwhile
            RaiseState();
            ResumeDecision decision;
            try { decision = await resume.Task.WaitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { decision = ResumeDecision.Stop; }
            lock (_lock)
            {
                _resume = null;
                PauseReason = PauseReason.None;
                PauseMessage = null;
                if (decision != ResumeDecision.Stop) _state = RunState.Running;
            }
            if (decision == ResumeDecision.Stop) return Step.Stop;
            HoldPower(true);
            Journal(new JournalLine { Type = JournalTypes.RunResumed });
            RaiseState();
            return decision == ResumeDecision.PrintAgain ? Step.Again : Step.Advance;
        }

        void Result(int index, PrintOutcome outcome, PrintErrorCode code, string? message) => Journal(new JournalLine
        {
            Type = JournalTypes.ItemResult, Index = index, Outcome = outcome, ErrorCode = code, Message = message,
        });

        void Done(PrintJobItem item, JobStatus status, string? message)
        {
            item.Status = status;
            item.ErrorText = message;
            item.FinishedAt = DateTime.Now;
            // A second run must not print it again: sent files, and files that may have printed ("Check the printer";
            // the user ticks it again only after looking at the printer).
            if (status is JobStatus.Sent or JobStatus.CheckThePrinter)
                item.IsTicked = false;
        }

        async Task<Step> PrintOneAsync(int i, CancellationToken fileCt)
        {
            string? tempPdf = null;
            try
            {
                return await PrintOneCoreAsync(i, fileCt, path => tempPdf = path).ConfigureAwait(false);
            }
            finally
            {
                plan.Items[i].Detail = null;
                OfficeTemp.Delete(tempPdf, _o.Log); // the spooler has its own copy once the engine returned
            }
        }

        async Task<Step> PrintOneCoreAsync(int i, CancellationToken fileCt, Action<string> usingTemp)
        {
            var item = plan.Items[i];
            var file = files[i];

            // 1. The file must still be the one that was checked.
            var stamp = _o.Stat(file.Path);
            if (stamp is null)
            {
                Done(item, JobStatus.Failed, PrintMessages.For(PrintErrorCode.FileMissing));
                Result(i, PrintOutcome.NotSent, PrintErrorCode.FileMissing, item.ErrorText);
                return Step.Advance;
            }
            if (stamp.Value.DiffersFrom(file) && _o.Inspect is { } inspect)
            {
                var info = await inspect(file.Path, fileCt).ConfigureAwait(false);
                if (info.Problem == PdfProblem.Cancelled)
                    return Step.Stop;
                item.Apply(info);
                item.UpdateStamp(stamp.Value.Size, stamp.Value.LastWriteUtc.ToLocalTime());
                files[i] = file = file with { Size = stamp.Value.Size, LastWriteUtc = stamp.Value.LastWriteUtc, Pages = info.PageCount };
                if (!info.IsOk)
                {
                    var code = info.Problem switch
                    {
                        PdfProblem.NeedsPassword => PrintErrorCode.NeedsPassword,
                        PdfProblem.NotFound => PrintErrorCode.FileMissing,
                        _ => PrintErrorCode.CannotOpenFile,
                    };
                    Done(item, code == PrintErrorCode.FileMissing ? JobStatus.Failed : item.Status, PrintMessages.For(code));
                    Result(i, PrintOutcome.NotSent, code, item.ErrorText);
                    return Step.Advance;
                }
            }

            // 2. Wait until the printer queue may take the next file (step 07; open for now).
            await _o.Gate.WaitUntilReadyAsync(plan.Settings.PrinterName, fileCt).ConfigureAwait(false);

            // 3. Office files: our own hidden Office turns the file into a temporary PDF first. Nothing is sent yet, so
            // the journal has ItemStarting but no ItemPrinting: after a crash here the file is still Waiting.
            var printPath = file.Path;
            var office = item.Kind == FileKind.Office;
            if (office)
            {
                Journal(new JournalLine { Type = JournalTypes.ItemStarting, Index = i, Path = file.Path });
                var prepared = await PrepareOfficeAsync(i, item, fileCt, usingTemp).ConfigureAwait(false);
                if (prepared.Step is { } early)
                    return early;
                printPath = prepared.Pdf!;
                file = files[i];
            }

            var request = plan.Settings.ToRequest(printPath, _o.OutputFileFor?.Invoke(file));
            if (office)
            {
                // As Office prints: the paper the file asks for, and when the printer does not have it (PowerPoint slides are
                // 339 x 190 mm) fitted onto the printer's own paper. The queue shows the original name, not the temporary one.
                request = request with { DocumentName = file.Name, WhenPaperMissing = MissingPaperAction.FitToDefaultPaper };
            }
            var pageProgress = progress is null ? null : new InlineProgress<PrintProgress>(p => Report(i, p.PagesSent, p.TotalPages));
            for (var attempt = 0; ; attempt++)
            {
                // 4. Written to disk BEFORE the engine is called: after a crash this file counts as "Check the printer".
                // (For PDFs and pictures ItemStarting and ItemPrinting come back to back.)
                if (!(office && attempt == 0))
                    Journal(new JournalLine { Type = JournalTypes.ItemStarting, Index = i, Path = file.Path });
                if (_halted) return Step.Stop; // crashing: nothing more is sent
                Journal(new JournalLine { Type = JournalTypes.ItemPrinting, Index = i });
                item.Status = JobStatus.Printing;
                item.ErrorText = null;
                Report(i, 0, file.Pages);

                var timer = Stopwatch.StartNew();
                PrintFileResult result;
                try
                {
                    result = await _engine.PrintFileAsync(request, pageProgress, fileCt).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    // The engine must never throw. If it does, we cannot know what reached the printer.
                    _o.Log?.Error("The print engine threw.", ex);
                    result = new PrintFileResult { Outcome = PrintOutcome.Unknown, ErrorCode = PrintErrorCode.Unknown, Message = PrintMessages.CheckPrinter };
                }
                Result(i, result.Outcome, result.ErrorCode, result.Message);

                switch (result.Outcome)
                {
                    case PrintOutcome.Sent:
                        Done(item, JobStatus.Sent, null);
                        Finished(timer.Elapsed);
                        return await AfterSentAsync(i, item, result, fileCt).ConfigureAwait(false);

                    case PrintOutcome.Unknown:
                        Done(item, JobStatus.CheckThePrinter, PrintMessages.CheckPrinter);
                        Finished(timer.Elapsed);
                        return await WaitAsync(PauseReason.CheckThePrinter, RunMessages.CheckThePrinterPaused(item.Name)).ConfigureAwait(false);
                }

                // NotSent: nothing reached the printer.
                switch (result.ErrorCode)
                {
                    case PrintErrorCode.Cancelled:
                        Done(item, JobStatus.Waiting, null);
                        return Step.Stop;

                    case PrintErrorCode.FileBusy when attempt < _o.BusyRetries:
                        item.Status = JobStatus.Waiting;
                        try { await _o.Delay(_o.BusyRetryDelay, fileCt).ConfigureAwait(false); }
                        catch (OperationCanceledException) { return Step.Stop; }
                        continue;

                    case PrintErrorCode.PrinterNotFound or PrintErrorCode.PrinterUnavailable:
                        // Not this file's fault: keep it Waiting and pause the whole run.
                        Done(item, JobStatus.Waiting, null);
                        var step = await WaitAsync(PauseReason.PrinterNotAvailable, RunMessages.PrinterNotAvailable(plan.Settings.PrinterName)).ConfigureAwait(false);
                        return step == Step.Stop ? Step.Stop : Step.Again; // nothing was sent, so trying the same file is safe

                    default:
                        Done(item, result.ErrorCode switch
                        {
                            PrintErrorCode.CannotOpenFile or PrintErrorCode.PictureTooLarge => JobStatus.CannotOpen,
                            PrintErrorCode.NeedsPassword => JobStatus.NeedsPassword,
                            _ => JobStatus.Failed,
                        }, result.Message ?? PrintMessages.For(result.ErrorCode));
                        Finished(timer.Elapsed);
                        return Step.Advance;
                }
            }
        }

        // Office file -> temporary PDF. Step set: the file is finished (or the run stops or waits) without printing.
        async Task<(Step? Step, string? Pdf)> PrepareOfficeAsync(int i, PrintJobItem item, CancellationToken fileCt, Action<string> usingTemp)
        {
            (Step?, string?) NotPrinted(JobStatus status, PrintErrorCode code)
            {
                Done(item, status, PrintMessages.For(code));
                Result(i, PrintOutcome.NotSent, code, item.ErrorText);
                return (Step.Advance, null);
            }

            if (_o.Office is not { } converter)
                return NotPrinted(JobStatus.Failed, PrintErrorCode.NoOffice);

            item.Status = JobStatus.Printing;
            item.ErrorText = null;
            item.Detail = RunMessages.Preparing;
            Report(i, 0, 0);
            string pdf;
            try
            {
                pdf = OfficeTemp.NewPdfPath(_o.ConvertFolder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _o.Log?.Error("The temporary folder cannot be written.", ex);
                item.Detail = null;
                return NotPrinted(JobStatus.Failed, PrintErrorCode.TempNotWritable);
            }
            usingTemp(pdf);
            var timer = Stopwatch.StartNew();
            ConvertResult converted;
            try
            {
                converted = await converter.ConvertAsync(files[i].Path, pdf, fileCt).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _o.Log?.Error("The Office converter threw.", ex); // it must not; nothing was sent either way
                converted = new ConvertResult(ConvertOutcome.Failed);
            }
            item.Detail = null;
            _o.Log?.Info($"Office prepared file {i + 1} in {timer.ElapsedMilliseconds} ms: {converted.Outcome}.");

            switch (converted.Outcome)
            {
                case ConvertOutcome.Converted:
                    break;
                case ConvertOutcome.Cancelled:
                    Done(item, JobStatus.Waiting, null);
                    Result(i, PrintOutcome.NotSent, PrintErrorCode.Cancelled, null);
                    return (Step.Stop, null);
                case ConvertOutcome.OfficeOpen:
                    {
                        // The user opened Word (Excel, PowerPoint) meanwhile. Never use it: wait until it is closed.
                        Done(item, JobStatus.Waiting, null);
                        Result(i, PrintOutcome.NotSent, PrintErrorCode.Cancelled, null);
                        var app = converted.App ?? FileKinds.AppFor(item.Path) ?? OfficeApp.Word;
                        var step = await WaitAsync(PauseReason.OfficeOpen, RunMessages.OfficeOpen(app)).ConfigureAwait(false);
                        return (step == Step.Stop ? Step.Stop : Step.Again, null);
                    }
                case ConvertOutcome.NeedsPassword:
                    Finished(timer.Elapsed);
                    return NotPrinted(JobStatus.NeedsPassword, PrintErrorCode.NeedsPassword);
                case ConvertOutcome.CannotOpen:
                    Finished(timer.Elapsed);
                    return NotPrinted(JobStatus.CannotOpen, PrintErrorCode.OfficeCannotOpen);
                case ConvertOutcome.TimedOut:
                    Finished(timer.Elapsed);
                    return NotPrinted(JobStatus.Failed, PrintErrorCode.OfficeTimedOut);
                case ConvertOutcome.NoOffice:
                    return NotPrinted(JobStatus.Failed, PrintErrorCode.NoOffice);
                default:
                    Finished(timer.Elapsed);
                    return NotPrinted(JobStatus.Failed, PrintErrorCode.OfficeFailed);
            }

            // Page count and paper now come from the PDF Office made (shown in the list and the report).
            if (_o.Inspect is { } inspect)
            {
                var info = await inspect(pdf, fileCt).ConfigureAwait(false);
                if (info.Problem == PdfProblem.Cancelled)
                {
                    Done(item, JobStatus.Waiting, null);
                    Result(i, PrintOutcome.NotSent, PrintErrorCode.Cancelled, null);
                    return (Step.Stop, null);
                }
                if (!info.IsOk)
                    return NotPrinted(JobStatus.Failed, PrintErrorCode.OfficeFailed);
                item.Apply(info);
                files[i] = files[i] with { Pages = info.PageCount };
            }
            item.Status = JobStatus.Printing;
            return (null, pdf);
        }

        // The file was sent: wait until its job has left the Windows queue before the next file (one job at a time).
        async Task<Step> AfterSentAsync(int i, PrintJobItem item, PrintFileResult result, CancellationToken fileCt)
        {
            var printer = plan.Settings.PrinterName;
            Report(i, files[i].Pages, files[i].Pages); // the screen shows "Sent" while the job is in the queue
            var attention = new InlineProgress<string?>(reason =>
            {
                lock (_lock)
                {
                    _queueAttention = reason is not null;
                    if (reason is not null)
                    {
                        PauseReason = PauseReason.PrinterNeedsAttention;
                        PauseMessage = RunMessages.NeedsAttention(printer, reason);
                        if (_state is RunState.Running or RunState.Pausing) _state = RunState.Paused;
                    }
                    else if (PauseReason == PauseReason.PrinterNeedsAttention)
                    {
                        PauseReason = PauseReason.None;
                        PauseMessage = null;
                        if (_state == RunState.Paused) _state = _pauseRequested ? RunState.Pausing : RunState.Running;
                    }
                }
                Journal(new JournalLine { Type = reason is null ? JournalTypes.QueueCleared : JournalTypes.QueueAttention, Index = i, Reason = reason });
                RaiseState();
            });

            QueueWaitResult wait;
            try
            {
                wait = await _o.Gate.ConfirmAsync(printer, result, attention, fileCt).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                QueueResult(i, new QueueWaitResult(QueueWaitKind.NeedsAttention));
                return Step.Stop;
            }
            finally
            {
                lock (_lock) _queueAttention = false;
            }
            QueueResult(i, wait);

            if (wait.PagesPrinted is not null || wait.TotalPages is not null)
                item.QueuePages = (wait.PagesPrinted, wait.TotalPages);

            switch (wait.Kind)
            {
                case QueueWaitKind.LeftQueueNormally:
                    // The only way to "Printed": Windows sent it all and the job left the queue with no error.
                    Done(item, JobStatus.Printed, null);
                    Journal(new JournalLine { Type = JournalTypes.ItemConfirmed, Index = i, PagesPrinted = wait.PagesPrinted, TotalPages = wait.TotalPages });
                    if (_o.PrintedFiles is { } printed)
                    {
                        try { printed.Add(files[i].Path, files[i].Size, files[i].LastWriteUtc, DateTime.UtcNow); }
                        catch (Exception ex) { _o.Log?.Warn("Could not record a printed file.", ex); }
                    }
                    return Step.Advance;
                case QueueWaitKind.CouldNotRead:
                    if (!_notConfirmedWarned)
                    {
                        _notConfirmedWarned = true;
                        try { Warning?.Invoke(this, new RunWarning(RunMessages.NotConfirmed)); }
                        catch (Exception ex) { _o.Log?.Error("A run warning handler failed.", ex); }
                    }
                    return Step.Advance;
                case QueueWaitKind.CancelledInWindows:
                    Done(item, JobStatus.Failed, RunMessages.CancelledInWindowsFile);
                    return await WaitAsync(PauseReason.CancelledInWindows, RunMessages.CancelledInWindows).ConfigureAwait(false) == Step.Stop
                        ? Step.Stop : Step.Advance;
                case QueueWaitKind.TimedOut:
                    // Never retried by itself: the user looks at the printer and decides.
                    Done(item, JobStatus.CheckThePrinter, PrintMessages.CheckPrinter);
                    return await WaitAsync(PauseReason.CheckThePrinter, RunMessages.CheckThePrinterPaused(item.Name)).ConfigureAwait(false);
                default:
                    return Step.Advance;
            }
        }

        void QueueResult(int index, QueueWaitResult wait) => Journal(new JournalLine
        {
            Type = JournalTypes.QueueResult, Index = index, Queue = wait.Kind, Reason = wait.Reason,
            PagesPrinted = wait.PagesPrinted, TotalPages = wait.TotalPages,
        });

        void Finished(TimeSpan duration)
        {
            durations.Enqueue(duration);
            while (durations.Count > TimeLeftWords.Window) durations.Dequeue();
        }

        try
        {
            HoldPower(true);
            Journal(new JournalLine
            {
                Type = JournalTypes.RunStarted, Format = 2, RunId = plan.RunId, Printer = plan.Settings.PrinterName, Settings = plan.Settings,
                SavedSetting = plan.SavedSettingName,
                Items = files.Select(f => new JournalItem(f.Index, f.Path, f.Name, f.Size, f.LastWriteUtc, f.Pages)).ToList(),
                Carried = plan.CarriedOver.Count == 0 ? null : plan.CarriedOver.Select(c => new JournalCarried(
                    c.Path, c.Name, c.Size, c.LastWriteTime == default ? default : c.LastWriteTime.ToUniversalTime(), c.Pages ?? 0,
                    c.Status switch { JobStatus.Printed => RecoveredStatus.Printed, JobStatus.Sent => RecoveredStatus.Sent, _ => RecoveredStatus.Unknown })).ToList(),
            });
            Report(0, 0, 0);

            var i = 0;
            while (true)
            {
                bool stop, pause;
                lock (_lock) { stop = _stopRequested; pause = _pauseRequested; }
                if (_halted || ct.IsCancellationRequested) { end = RunEnd.Interrupted; break; }
                if (stop) { end = RunEnd.Stopped; break; }
                if (i >= files.Length) { end = RunEnd.Completed; break; }
                if (pause && await WaitAsync(PauseReason.User, RunMessages.Paused).ConfigureAwait(false) == Step.Stop)
                    continue; // the top of the loop works out Stopped or Interrupted

                CancellationTokenSource fileCts;
                lock (_lock)
                {
                    fileCts = _fileCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    if (_stopNow) fileCts.Cancel();
                }
                Step step;
                try
                {
                    step = await PrintOneAsync(i, fileCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (fileCts.IsCancellationRequested)
                {
                    // Stopped while waiting for the queue or reading a changed file: nothing was sent.
                    if (plan.Items[i].Status == JobStatus.Printing) plan.Items[i].Status = JobStatus.Waiting;
                    step = Step.Stop;
                }
                finally
                {
                    lock (_lock) _fileCts = null;
                    fileCts.Dispose();
                }

                if (step == Step.Advance)
                {
                    i++;
                    done++;
                    Report(Math.Min(i, files.Length - 1), 0, 0);
                }
                else if (step == Step.Stop)
                {
                    lock (_lock) _stopRequested = true;
                }
            }
        }
        catch (Exception ex)
        {
            _o.Log?.Error("The job runner stopped unexpectedly.", ex);
            end = RunEnd.Interrupted;
            Warn(RunMessages.Interrupted, onceOnly: false);
        }
        finally
        {
            HoldPower(false);
            // Our own hidden Office programs end with the run (done, stopped or failed).
            if (_o.Office is { } office)
            {
                try { office.EndSession(); }
                catch (Exception ex) { _o.Log?.Error("Ending Office failed.", ex); }
            }
        }

        var summary = RunSummary.From(plan, startedUtc, DateTime.UtcNow, end);
        if (end == RunEnd.Interrupted)
        {
            _o.Journal?.Close(); // left without RunFinished: the next start offers recovery
        }
        else
        {
            Journal(new JournalLine { Type = JournalTypes.RunFinished, State = end });
            if (_o.WriteReport is { } writeReport)
            {
                string? report = null;
                try { report = writeReport(plan, summary); }
                catch (Exception ex) { _o.Log?.Error("Writing the run report failed.", ex); }
                if (report is null)
                {
                    try { Warning?.Invoke(this, new RunWarning(RunMessages.ReportFailed)); }
                    catch (Exception ex) { _o.Log?.Error("A run warning handler failed.", ex); }
                }
                summary = summary with { ReportPath = report };
            }
            if (_o.History is { } history && !history.Append(summary))
                Warn(RunMessages.HistoryFailed); // the user is told once per run about storage problems
            _o.Journal?.Complete();
        }
        End = end;
        SetState(RunState.Finished);
        return summary;
    }

    /// <summary>Reports on the caller's thread at once (Progress&lt;T&gt; would post later and out of order).</summary>
    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
