using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using FolderToPaper.App.Services;
using FolderToPaper.App.ViewModels;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Printing;

namespace FolderToPaper.App;

public partial class App : Application
{
    private const string ActivateEventName = @"Local\FolderToPaper.Activate";

    private SingleInstance? _singleInstance;
    private EventWaitHandle? _activateSignal;
    private RegisteredWaitHandle? _activateWait;
    private FileRunJournal? _journal;
    private WindowsPowerRequest? _power;
    private IOfficeConverter? _office;
    private IsolatedPdfInspector? _pdfReader;
    private MainViewModel? _vm;
    private UiStallMonitor? _stalls;
    private Timer? _memoryProbe;

    public static FileLogger Log { get; } = new(AppPaths.LogFile);

    protected override void OnStartup(StartupEventArgs e)
    {
        // TEST ONLY (step 10): FOLDERTOPAPER_TEST_CULTURE=tr-TR runs the app in that culture without changing Windows.
        if (Environment.GetEnvironmentVariable("FOLDERTOPAPER_TEST_CULTURE") is { Length: > 0 } testCulture)
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(testCulture);
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
            System.Globalization.CultureInfo.CurrentCulture = culture;
            System.Globalization.CultureInfo.CurrentUICulture = culture;
        }

        // "--selftest": checks without a window, then exits (installers and support use it). It takes no lock and
        // touches no settings, so it also works while FolderToPaper is open.
        if (e.Args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            Shutdown(SelfTest.Run(Log));
            return;
        }

        // One copy per Windows user (all sessions): protects the journal. A second copy wakes the first and exits.
        _singleInstance = SingleInstance.TryAcquire(SingleInstance.NameForCurrentUser(), Log);
        if (_singleInstance is null)
        {
            SignalFirstInstance();
            Shutdown();
            return;
        }

        base.OnStartup(e);
        Log.Info($"Started FolderToPaper {typeof(App).Assembly.GetName().Version}.");
        // Any unhandled exception, anywhere: log it, keep the printing record safe, say so plainly, close (Fatal).
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            Fatal("the screen thread", args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Fatal("a background thread", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            args.SetObserved();
            Fatal("a background task", args.Exception);
        };

        // A second copy sets this event; we wait on it without a thread or a polling loop.
        _activateSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _activateWait = ThreadPool.RegisterWaitForSingleObject(
            _activateSignal, (_, _) => Dispatcher.BeginInvoke(BringToFront), null, Timeout.Infinite, executeOnlyOnce: false);

        if (Environment.GetEnvironmentVariable(AppPaths.DataDirVariable) is { Length: > 0 })
            Log.Info($"App data folder set by {AppPaths.DataDirVariable}.");
        else if (AppPaths.IsPortable)
            Log.Info("Portable mode: all data is kept in the Data folder next to FolderToPaper.exe.");
        if (SystemParameters.HighContrast)
            Log.Info("Windows high contrast is on; FolderToPaper keeps its own light or dark colours (all text 4.5:1 or more).");
        var store = new SettingsStore(AppPaths.SettingsFile, Log);
        var settings = store.Load();
        var theme = new ThemeService(this, Log, settings.Theme, settings.TextSize);
        theme.Apply();

        var useFake = Environment.GetEnvironmentVariable("FOLDERTOPAPER_FAKE_PRINTERS") == "1";
        // Every listed file: PDFs with PDFium, pictures with Windows Imaging, Office files only checked to exist.
        // PDFs are read in separate worker processes (a file that hangs or crashes PDFium cannot stop FolderToPaper).
        _pdfReader = new IsolatedPdfInspector(Log);
        var inspector = new FileInspector(_pdfReader, new PictureInspector(Log));

        // Office: the user's own Microsoft Office, or the demo switch FOLDERTOPAPER_FAKE_OFFICE=none|present.
        OfficeTemp.CleanStale(OfficeTemp.DefaultFolder, Log); // temporary PDFs left by a crash
        _office = Environment.GetEnvironmentVariable("FOLDERTOPAPER_FAKE_OFFICE")?.Trim().ToLowerInvariant() switch
        {
            "none" => null,
            "present" => new DemoOfficeConverter(Log),
            _ => new FolderToPaper.Convert.OfficeConverter(Log),
        };
        if (_office is DemoOfficeConverter) Log.Info("Using pretend Office (FOLDERTOPAPER_FAKE_OFFICE=present).");
        else if (_office is null) Log.Info("No Office (FOLDERTOPAPER_FAKE_OFFICE=none).");
        else Log.Info(_office.IsInstalled ? "Microsoft Office found." : "Microsoft Office not found.");
        IPrinterCatalog catalog;
        IPrintEngine engine;
        IPrinterQueueGate gate;
        if (useFake)
        {
            Log.Info("Using pretend printers (FOLDERTOPAPER_FAKE_PRINTERS=1); nothing is printed.");
            catalog = new FakePrinterCatalog();
            engine = new DemoPrintEngine(catalog);
            gate = new DemoQueueGate();
        }
        else
        {
            var windows = new WindowsPrinterCatalog(Log);
            catalog = windows;
            engine = new WindowsPrintEngine(windows, Log);
            if (CrashInjection.FromEnvironment(Log) is { } inject)
                engine = new CrashInjectingEngine(engine, inject, Dispatcher);
            gate = new QueueWatchGate(new WindowsPrintQueueReader(Log), Log); // one of our jobs in the queue at a time
        }

        // Recovery first: if the last run did not finish, its screen comes before anything else.
        var recoveryService = new RecoveryService(AppPaths.JournalFile, Log);
        var recovery = recoveryService.Inspect();
        if (recovery is not null)
            Log.Info($"Found an interrupted run {recovery.RunId}: {recovery.Sent} sent, {recovery.NeedsChecking} to check, {recovery.Waiting} waiting.");

        // Saved settings per printer. The single "last options" of step 05 move to their printer once (settings.json keeps them).
        var presets = new PresetStore(AppPaths.PresetsFile, Log);
        presets.Load();
        presets.MigrateOldOptions(settings);

        _journal = new FileRunJournal(AppPaths.JournalFile, Log);
        _power = new WindowsPowerRequest(Log);
        MainWindow? window = null;
        var services = new PrintServices
        {
            Catalog = catalog,
            Engine = engine,
            Gate = gate,
            Dialogs = new WpfDialogs(() => window, () => theme.IsDark),
            Presets = presets,
            PrintedFiles = new PrintedFilesIndex(AppPaths.PrintedFilesFile, Log),
            ReportsFolder = AppPaths.ReportsFolder,
            Shell = new WindowsShell(() => AppPaths.ReportsFolder, Log),
            Log = Log,
            Journal = _journal,
            History = new FileRunHistory(AppPaths.HistoryFile, Log),
            Power = _power,
            Inspect = inspector.InspectAsync,
            Office = _office,
            DefaultPdfFolder = AppPaths.PdfFolder,
            LogsFolder = AppPaths.LogsFolder,
            IsPrintToPdf = useFake ? _ => false : WindowsPrinterCatalog.IsPrintToPdf,
        };
        var vm = _vm = new MainViewModel(theme, store, settings, services, inspector, Log, Dispatcher, recovery, recoveryService, Shutdown);
        window = new MainWindow(theme) { DataContext = vm };
        // Windows shutting down, logging off or an installer asking to close (Restart Manager): never while printing.
        SessionEnding += (_, args) =>
        {
            if (vm.Print.IsRunActive)
            {
                args.Cancel = true;
                Log.Info("Windows asked FolderToPaper to close while printing; refused (the run goes on).");
            }
        };
        MainWindow = window;
        _stalls = UiStallMonitor.StartIfAsked(Dispatcher, Log);
        _memoryProbe = MemoryProbe.StartIfAsked(Log);
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _activateWait?.Unregister(null);
        _stalls?.Report();
        _memoryProbe?.Dispose();
        // Our own hidden Office programs (if a run used any) end with the app.
        try { (_office as IDisposable)?.Dispose(); }
        catch (Exception ex) { Log.Error("Closing Office failed.", ex); }
        OfficeTemp.CleanStale(OfficeTemp.DefaultFolder, Log);
        try { _pdfReader?.Dispose(); } catch (Exception ex) { Log.Error("Closing the PDF readers failed.", ex); }
        _journal?.Dispose();
        _power?.Dispose();
        _activateSignal?.Dispose();
        if (_singleInstance is not null)
        {
            _singleInstance.Dispose();
            Log.Info("Closed.");
        }
        base.OnExit(e);
    }

    private static void SignalFirstInstance()
    {
        try
        {
            // Let the first copy take the foreground, then wake it up.
            AllowSetForegroundWindow(AsfwAny);
            using var signal = EventWaitHandle.OpenExisting(ActivateEventName);
            signal.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // The first copy is still starting or just closing. Nothing to bring to front.
        }
    }

    private void BringToFront()
    {
        if (MainWindow is not { } window)
            return;
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Show();
        window.Activate();
        window.Topmost = true;
        window.Topmost = false;
        window.Focus();
    }

    public const string CrashMessage = "FolderToPaper hit a problem and needs to close. Your printing record is safe. Open it again to continue.";

    private int _fatal;

    /// <summary>
    /// The one way out after an unexpected exception: logged with its stack trace; the journal is closed (every line is
    /// already on disk, so the next start offers recovery and nothing prints twice); the keep-awake request is released;
    /// our hidden Office (if any) ends with the process; one plain message; then the process exits. Runs once.
    /// </summary>
    private void Fatal(string where, Exception? ex)
    {
        if (Interlocked.Exchange(ref _fatal, 1) != 0)
            return;
        try { Log.Error($"Unhandled exception on {where}; FolderToPaper closes.", ex); } catch { }
        try { _vm?.Print.HaltForCrash(); } catch { } // first: no more printing while the message is on screen
        try { _journal?.Close(); } catch { }
        try { _power?.Dispose(); } catch { }
        try
        {
            MessageBox.Show(CrashMessage, "FolderToPaper", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // No message possible (for example the screen thread is gone): the log has it.
        }
        try { (_office as IDisposable)?.Dispose(); } catch { }
        try { _singleInstance?.Dispose(); } catch { }
        Environment.Exit(3);
    }

    private const int AsfwAny = -1;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
