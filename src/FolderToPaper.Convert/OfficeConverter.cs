using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using FolderToPaper.Core;
using Microsoft.Win32;

namespace FolderToPaper.Convert;

/// <summary>Which Office programs are installed and which are running (by process). Fakes replace it in tests.</summary>
public interface IOfficeProcesses
{
    bool IsInstalled(OfficeApp app);
    IReadOnlyList<int> Running(OfficeApp app);
}

public sealed class WindowsOfficeProcesses : IOfficeProcesses
{
    public static string ProgId(OfficeApp app) => app + ".Application";

    public static string ProcessName(OfficeApp app) => app switch
    {
        OfficeApp.Word => "WINWORD",
        OfficeApp.Excel => "EXCEL",
        _ => "POWERPNT",
    };

    /// <summary>Installed: the program is registered for automation and its program file exists.</summary>
    public bool IsInstalled(OfficeApp app)
    {
        try
        {
            using var clsidKey = Registry.ClassesRoot.OpenSubKey(ProgId(app) + @"\CLSID");
            if (clsidKey?.GetValue(null) is not string clsid)
                return false;
            using var server = Registry.ClassesRoot.OpenSubKey($@"CLSID\{clsid}\LocalServer32");
            if (server?.GetValue(null) is not string command)
                return false;
            var exe = command.Trim();
            exe = exe.StartsWith('"') ? exe[1..exe.IndexOf('"', 1)] : exe.Split(" /")[0].Trim();
            return File.Exists(exe);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            return false;
        }
    }

    public IReadOnlyList<int> Running(OfficeApp app)
    {
        var found = new List<int>();
        foreach (var p in Process.GetProcessesByName(ProcessName(app)))
        {
            using (p) found.Add(p.Id);
        }
        return found;
    }
}

/// <summary>
/// Turns Word, Excel and PowerPoint files into PDFs with the user's own Microsoft Office, through late-bound COM.
/// Rules (step 08): never attach to an Office program the user has open; our own hidden instance only, quit when the
/// run ends (and ended by Windows if FolderToPaper itself is killed: our Office processes are in a kill-on-close job);
/// macros force-disabled, no alerts, no link updates, read-only, not added to recent files, never a password prompt;
/// one file at a time on one STA thread, at most <see cref="TimeLimit"/> per file, after which only our Office process
/// is ended. Never throws.
/// </summary>
public sealed class OfficeConverter : IOfficeConverter, IDisposable
{
    /// <summary>Passed as the password, so a protected file fails at once instead of asking (it is never right).</summary>
    internal const string NoPassword = "foldertopaper-no-password";

    private readonly IOfficeProcesses _processes;
    private readonly FileLogger? _log;
    private readonly object _gate = new();
    private readonly Dictionary<OfficeApp, Instance> _ours = [];
    private readonly KillOnCloseJob _job;
    private StaWorker _worker = new("FolderToPaper Office");

    public OfficeConverter(FileLogger? log = null, IOfficeProcesses? processes = null)
    {
        _log = log;
        _processes = processes ?? new WindowsOfficeProcesses();
        _job = new KillOnCloseJob(log);
    }

    /// <summary>The most one file may take (120 s). Starting Office counts toward the first file's time.</summary>
    public TimeSpan TimeLimit { get; set; } = TimeSpan.FromSeconds(120);

    public bool IsInstalled => Enum.GetValues<OfficeApp>().Any(_processes.IsInstalled);

    /// <summary>The process ids of Office programs we started (tests check that none are left).</summary>
    public IReadOnlyList<int> OurProcesses()
    {
        lock (_gate) return _ours.Values.Select(i => i.ProcessId).ToList();
    }

    public IReadOnlyList<OfficeApp> OpenByUser()
    {
        HashSet<int> ours;
        lock (_gate) ours = _ours.Values.Select(i => i.ProcessId).ToHashSet();
        return Enum.GetValues<OfficeApp>().Where(app => _processes.Running(app).Any(pid => !ours.Contains(pid))).ToList();
    }

    public async Task<ConvertResult> ConvertAsync(string sourcePath, string targetPdf, CancellationToken ct)
    {
        if (FileKinds.AppFor(sourcePath) is not { } app)
            return new ConvertResult(ConvertOutcome.Failed);
        try
        {
            // Office resolves a relative name against its own folder.
            sourcePath = Path.GetFullPath(sourcePath);
            targetPdf = Path.GetFullPath(targetPdf);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new ConvertResult(ConvertOutcome.CannotOpen, app);
        }
        if (!_processes.IsInstalled(app))
            return new ConvertResult(ConvertOutcome.NoOffice, app);
        if (OpenByUser().Contains(app))
            return new ConvertResult(ConvertOutcome.OfficeOpen, app);
        if (OfficeFiles.IsEncryptedPackage(sourcePath))
            return new ConvertResult(ConvertOutcome.NeedsPassword, app); // a protected .docx/.xlsx/.pptx: Office would ask
        if (ct.IsCancellationRequested)
            return new ConvertResult(ConvertOutcome.Cancelled, app);

        StaWorker worker;
        lock (_gate) worker = _worker;
        var work = worker.Run(() => ConvertOnWorker(app, sourcePath, targetPdf));
        var limit = Task.Delay(TimeLimit, CancellationToken.None);
        var cancelled = Task.Delay(Timeout.Infinite, ct);
        var first = await Task.WhenAny(work, limit, cancelled).ConfigureAwait(false);
        if (first == work)
        {
            try { return await work.ConfigureAwait(false); }
            catch (Exception ex)
            {
                _log?.Error("Office conversion failed unexpectedly.", ex);
                return new ConvertResult(ConvertOutcome.Failed, app);
            }
        }

        // Too long, or Stop now: end ONLY the Office process we started for this app; the waiting COM call then fails.
        var timedOut = first == limit;
        _log?.Warn(timedOut ? $"Office took longer than {TimeLimit.TotalSeconds:0} s; ending our {app}." : $"Stopped while Office prepared a file; ending our {app}.");
        KillOurs(app);
        if (await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(15), CancellationToken.None)).ConfigureAwait(false) != work)
        {
            // The thread did not come back: leave it and use a new one for the next file.
            lock (_gate)
            {
                if (ReferenceEquals(_worker, worker))
                {
                    _worker = new StaWorker("FolderToPaper Office");
                    worker.Abandon();
                }
            }
        }
        OfficeTemp.Delete(targetPdf, _log);
        return new ConvertResult(timedOut ? ConvertOutcome.TimedOut : ConvertOutcome.Cancelled, app);
    }

    public void EndSession()
    {
        StaWorker worker;
        List<Instance> instances;
        lock (_gate)
        {
            worker = _worker;
            instances = _ours.Values.ToList();
        }
        if (instances.Count == 0)
            return;
        try
        {
            // Quit on the thread that owns the COM objects; then make sure the processes are gone.
            worker.Run(() =>
            {
                foreach (var instance in instances)
                    QuitOnWorker(instance);
                return true;
            }).Wait(TimeSpan.FromSeconds(30));
        }
        catch (Exception ex)
        {
            _log?.Warn("Quitting Office did not finish.", ex);
        }
        foreach (var instance in instances)
        {
            if (!WaitForExit(instance.ProcessId, TimeSpan.FromSeconds(10)))
            {
                _log?.Warn($"Our {instance.App} did not quit; ending it.");
                Kill(instance.ProcessId);
            }
        }
        lock (_gate)
        {
            foreach (var instance in instances)
                _ours.Remove(instance.App);
        }
        _log?.Info("Office programs started by FolderToPaper were closed.");
    }

    public void Dispose()
    {
        EndSession();
        _worker.Abandon();
        _job.Dispose();
    }

    // ----------------------------------------------------------------- on the STA thread

    private sealed class Instance(OfficeApp app, object com, int processId)
    {
        public OfficeApp App { get; } = app;
        public object Com { get; set; } = com;
        public int ProcessId { get; } = processId;
    }

    private ConvertResult ConvertOnWorker(OfficeApp app, string source, string target)
    {
        Instance? instance;
        lock (_gate) _ours.TryGetValue(app, out instance);
        if (instance is not null && !IsAlive(instance.ProcessId))
        {
            Forget(instance);
            instance = null;
        }
        if (instance is null)
        {
            var started = Start(app);
            if (started.Result is { } failed)
                return failed;
            instance = started.Instance!;
        }

        var stage = "open";
        try
        {
            switch (app)
            {
                case OfficeApp.Word: Word(instance.Com, source, target, ref stage); break;
                case OfficeApp.Excel: Excel(instance.Com, source, target, ref stage); break;
                default: PowerPoint(instance.Com, source, target, ref stage); break;
            }
            if (!File.Exists(target) || new FileInfo(target).Length == 0)
                return new ConvertResult(ConvertOutcome.Failed, app);
            return new ConvertResult(ConvertOutcome.Converted, app);
        }
        catch (Exception ex)
        {
            OfficeTemp.Delete(target, _log);
            var outcome = OfficeFiles.Classify(ex, stage);
            _log?.Warn($"{app} could not {(stage == "open" ? "open" : "save")} a file ({outcome}).", ex);
            if (!IsAlive(instance.ProcessId))
                Forget(instance);
            return new ConvertResult(outcome, app);
        }
    }

    /// <summary>Starts our own hidden instance. Refuses if COM handed us a program that was already running.</summary>
    private (Instance? Instance, ConvertResult? Result) Start(OfficeApp app)
    {
        var before = _processes.Running(app).ToHashSet();
        if (before.Count > 0)
            return (null, new ConvertResult(ConvertOutcome.OfficeOpen, app));
        object com;
        try
        {
            var type = Type.GetTypeFromProgID(WindowsOfficeProcesses.ProgId(app), throwOnError: true)!;
            com = Activator.CreateInstance(type)!;
        }
        catch (Exception ex)
        {
            _log?.Error($"Could not start {app}.", ex);
            return (null, new ConvertResult(ConvertOutcome.NoOffice, app));
        }
        var mine = _processes.Running(app).Where(pid => !before.Contains(pid)).ToList();
        if (mine.Count != 1)
        {
            // Not exactly one new process: we may be talking to the user's own program. Let go without quitting it.
            _log?.Warn($"Starting {app} gave {mine.Count} new process(es); not used.");
            Release(com);
            return (null, new ConvertResult(ConvertOutcome.OfficeOpen, app));
        }
        var instance = new Instance(app, com, mine[0]);
        _job.Add(mine[0]);
        lock (_gate) _ours[app] = instance;
        try
        {
            Setup(app, com);
        }
        catch (Exception ex)
        {
            _log?.Warn($"Some {app} safety settings could not be set; not used.", ex);
            QuitOnWorker(instance);
            Forget(instance);
            return (null, new ConvertResult(ConvertOutcome.Failed, app));
        }
        _log?.Info($"Started a hidden {app} for printing.");
        return (instance, null);
    }

    private const int MsoAutomationSecurityForceDisable = 3;

    /// <summary>Hidden, no alerts, macros off. These must work, otherwise the instance is not used.</summary>
    private static void Setup(OfficeApp app, object com)
    {
        dynamic o = com;
        switch (app)
        {
            case OfficeApp.Word:
                o.Visible = false;
                o.DisplayAlerts = 0;                       // wdAlertsNone
                o.AutomationSecurity = MsoAutomationSecurityForceDisable;
                Try(() => o.Options.UpdateLinksAtOpen = false);
                Try(() => o.Options.ConfirmConversions = false);
                Try(() => o.Options.DoNotPromptForConvert = true);
                Try(() => o.Options.SaveNormalPrompt = false);
                Try(() => o.ScreenUpdating = false);
                break;
            case OfficeApp.Excel:
                o.Visible = false;
                o.DisplayAlerts = false;
                o.AutomationSecurity = MsoAutomationSecurityForceDisable;
                o.AskToUpdateLinks = false;
                Try(() => o.EnableEvents = false);
                Try(() => o.ScreenUpdating = false);
                Try(() => o.FeatureInstall = 0);           // msoFeatureInstallNone
                break;
            default:
                o.DisplayAlerts = 1;                       // ppAlertsNone (PowerPoint stays hidden until made visible)
                o.AutomationSecurity = MsoAutomationSecurityForceDisable;
                break;
        }
    }

    private static void Word(object com, string source, string target, ref string stage)
    {
        dynamic word = com;
        dynamic doc = word.Documents.Open(FileName: source, ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false,
            PasswordDocument: NoPassword, PasswordTemplate: NoPassword, Revert: false, Visible: false, OpenAndRepair: false,
            NoEncodingDialog: true);
        try
        {
            stage = "save";
            // wdExportFormatPDF, for print, the whole document, content only.
            doc.ExportAsFixedFormat(OutputFileName: target, ExportFormat: 17, OpenAfterExport: false, OptimizeFor: 0, Range: 0,
                Item: 0, IncludeDocProps: false, KeepIRM: true, CreateBookmarks: 0, DocStructureTags: false, BitmapMissingFonts: true,
                UseISO19005_1: false);
        }
        finally
        {
            Try(() => doc.Close(SaveChanges: 0));
            Release(doc);
        }
    }

    private static void Excel(object com, string source, string target, ref string stage)
    {
        dynamic excel = com;
        dynamic book = excel.Workbooks.Open(Filename: source, UpdateLinks: 0, ReadOnly: true, Password: NoPassword,
            IgnoreReadOnlyRecommended: true, Notify: false, AddToMru: false, CorruptLoad: 0);
        try
        {
            stage = "save";
            // The whole workbook as Excel would print it (each sheet's own page setup and print areas).
            book.ExportAsFixedFormat(Type: 0, Filename: target, Quality: 0, IncludeDocProperties: false, IgnorePrintAreas: false,
                OpenAfterPublish: false);
        }
        finally
        {
            Try(() => book.Close(SaveChanges: false));
            Release(book);
        }
    }

    private static void PowerPoint(object com, string source, string target, ref string stage)
    {
        dynamic ppt = com;
        // "file::password::" is PowerPoint's way to give an open password; a file without one ignores it.
        dynamic show = ppt.Presentations.Open(FileName: source + "::" + NoPassword + "::", ReadOnly: -1, Untitled: 0, WithWindow: 0);
        try
        {
            stage = "save";
            show.SaveAs(FileName: target, FileFormat: 32); // ppSaveAsPDF, standard settings
        }
        finally
        {
            Try(() => show.Close());
            Release(show);
        }
    }

    private void QuitOnWorker(Instance instance)
    {
        dynamic o = instance.Com;
        try
        {
            if (instance.App == OfficeApp.Word) o.Quit(SaveChanges: 0);
            else o.Quit();
        }
        catch (Exception ex)
        {
            _log?.Warn($"{instance.App} did not quit when asked.", ex);
        }
        Release(instance.Com);
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private void Forget(Instance instance)
    {
        Release(instance.Com);
        lock (_gate)
        {
            if (_ours.TryGetValue(instance.App, out var current) && ReferenceEquals(current, instance))
                _ours.Remove(instance.App);
        }
    }

    private void KillOurs(OfficeApp app)
    {
        Instance? instance;
        lock (_gate) _ours.TryGetValue(app, out instance);
        if (instance is null)
            return;
        Kill(instance.ProcessId);
        lock (_gate) _ours.Remove(app);
    }

    private void Kill(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill();
            p.WaitForExit(10_000);
        }
        catch (ArgumentException) { } // already gone
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            _log?.Warn("Could not end our Office process.", ex);
        }
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (Exception) { return false; }
    }

    private static bool WaitForExit(int pid, TimeSpan timeout)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.WaitForExit(timeout);
        }
        catch (Exception) { return true; }
    }

    private static void Release(object? com)
    {
        try
        {
            if (com is not null && Marshal.IsComObject(com))
                Marshal.FinalReleaseComObject(com);
        }
        catch (Exception) { }
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception) { }
    }
}

/// <summary>Plain checks on Office files that need no Office.</summary>
public static class OfficeFiles
{
    private static readonly byte[] CompoundFile = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    /// <summary>
    /// A password-protected .docx, .xlsx or .pptx is not a ZIP but an OLE compound file with an "EncryptionInfo" stream.
    /// (Old .doc, .xls and .ppt files are compound files anyway; for them Office's own error tells.)
    /// </summary>
    public static bool IsEncryptedPackage(string path)
    {
        if (!Path.GetExtension(path).EndsWith('x'))
            return false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var head = new byte[8];
            if (stream.Read(head, 0, 8) < 8 || !head.AsSpan().SequenceEqual(CompoundFile))
                return false;
            // The directory names are UTF-16; look for the stream name in the first 1 MB.
            var buffer = new byte[(int)Math.Min(stream.Length, 1 << 20)];
            stream.Position = 0;
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            var name = System.Text.Encoding.Unicode.GetBytes("EncryptionInfo");
            return buffer.AsSpan(0, read).IndexOf(name) >= 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>What an Office error means for the user. Office words its password errors with "password".</summary>
    public static ConvertOutcome Classify(Exception ex, string stage)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
                return ConvertOutcome.NeedsPassword;
        }
        return stage == "open" ? ConvertOutcome.CannotOpen : ConvertOutcome.Failed;
    }
}

/// <summary>One background STA thread that runs queued work in order (COM objects stay on the thread that made them).</summary>
internal sealed class StaWorker
{
    private readonly BlockingCollection<Action> _queue = [];

    public StaWorker(string name)
    {
        var thread = new Thread(() =>
        {
            foreach (var action in _queue.GetConsumingEnumerable())
                action();
        })
        {
            IsBackground = true,
            Name = name,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public Task<T> Run<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _queue.Add(() =>
            {
                try { done.TrySetResult(work()); }
                catch (Exception ex) { done.TrySetException(ex); }
            });
        }
        catch (InvalidOperationException)
        {
            done.TrySetException(new ObjectDisposedException(nameof(StaWorker)));
        }
        return done.Task;
    }

    public void Abandon() => _queue.CompleteAdding();
}
