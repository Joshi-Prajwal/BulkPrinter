using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using FolderToPaper.App.Services;
using FolderToPaper.App.ViewModels;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Printing;

namespace FolderToPaper.App.Tests;

/// <summary>Runs a test body on its own STA thread with a WPF dispatcher, like the app's screen thread.</summary>
internal static class Ui
{
    public static void Run(Func<Task> body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.InvokeAsync(async () =>
            {
                try { await body().WaitAsync(TimeSpan.FromSeconds(60)); }
                catch (Exception e) { error = e; }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    /// <summary>Waits on the screen thread (it keeps running) until the condition is true.</summary>
    public static async Task Until(Func<bool> condition, string what, int timeoutMs = 10000)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException("Timed out waiting for: " + what);
            await Task.Delay(10);
        }
    }
}

/// <summary>Answers each question with the next scripted answer (button index) and records it.</summary>
internal sealed class FakeDialogs : IDialogs
{
    public Queue<int> Answers { get; } = new();
    public List<AskRequest> Asked { get; } = [];
    public string? FolderToChoose { get; set; }
    public Func<AskRequest, int>? Answer { get; set; }

    public int Ask(AskRequest request)
    {
        Asked.Add(request);
        if (Answers.Count > 0) return Answers.Dequeue();
        return Answer?.Invoke(request) ?? request.Default;
    }

    public string? ChooseFolder(string title, string? initialFolder) => FolderToChoose;

    /// <summary>Typed answers for name boxes. A text the check rejects is recorded and the next one is "typed", like the real window that stays open.</summary>
    public Queue<string?> Texts { get; } = new();
    public List<string> TextErrors { get; } = [];
    public List<TextRequest> TextAsked { get; } = [];

    public string? AskText(TextRequest request)
    {
        TextAsked.Add(request);
        while (Texts.Count > 0)
        {
            var text = Texts.Dequeue();
            if (text is null) return null; // Cancel
            if (request.Check(text) is { } problem) { TextErrors.Add(problem); continue; }
            return text.Trim();
        }
        return null;
    }

    public string? SaveFile { get; set; }
    public string? OpenFile { get; set; }
    public string? ChooseSaveFile(string title, string fileName) => SaveFile;
    public string? ChooseOpenFile(string title) => OpenFile;
}

internal sealed class FakeTheme : IThemeSettings
{
    public ThemeChoice Choice { get; private set; }
    public TextSize TextSize { get; private set; }
    public void SetChoice(ThemeChoice choice) => Choice = choice;
    public void SetTextSize(TextSize size) => TextSize = size;
}

/// <summary>Pretend PDF reader: pages from the name ("x-5p.pdf" has 5 pages), "a3" in the name gives A3 pages.</summary>
internal sealed class NameInspector : IPdfInspector
{
    public TimeSpan Delay { get; set; }
    public int Calls;

    public async Task<PdfInfo> InspectAsync(string path, CancellationToken ct = default)
    {
        Interlocked.Increment(ref Calls);
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
        if (!File.Exists(path)) return PdfInfo.Failed(PdfProblem.NotFound);
        if (FileKinds.Of(path) == FileKind.Office) return new PdfInfo(0, [], PdfProblem.None); // as FileInspector: pages known when printing
        var name = Path.GetFileNameWithoutExtension(path);
        if (name.Contains("damaged") || File.ReadAllText(path).Contains("damaged")) return PdfInfo.Failed(PdfProblem.Damaged);
        var pages = 1;
        var m = System.Text.RegularExpressions.Regex.Match(name, @"(\d+)p");
        if (m.Success) pages = int.Parse(m.Groups[1].Value);
        var size = name.Contains("a3") ? new PageSize(297, 420) : new PageSize(210, 297);
        return new PdfInfo(pages, Enumerable.Repeat(size, pages).ToList(), PdfProblem.None);
    }
}

/// <summary>Engine whose answer per call is decided by the test; records every request.</summary>
internal sealed class TestEngine : IPrintEngine
{
    private readonly object _gate = new();
    public Func<int, PrintRequest, CancellationToken, Task<PrintFileResult>> Handler { get; set; } = (_, r, _) => Task.FromResult(Sent(r));
    public List<PrintRequest> Requests { get; } = [];
    public List<string> Names { get { lock (_gate) return Requests.Select(r => Path.GetFileName(r.FilePath)).ToList(); } }
    public int Count { get { lock (_gate) return Requests.Count; } }

    public async Task<PrintFileResult> PrintFileAsync(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct)
    {
        int n;
        lock (_gate) { Requests.Add(request); n = Requests.Count - 1; }
        await Task.Yield();
        try
        {
            return await Handler(n, request, ct);
        }
        catch (OperationCanceledException)
        {
            return PrintFileResult.NotSent(PrintErrorCode.Cancelled, Path.GetFileName(request.FilePath));
        }
    }

    public static PrintFileResult Sent(PrintRequest r) => new()
    {
        Outcome = PrintOutcome.Sent, PagesSent = 1, Jobs = 1, DocumentName = Path.GetFileName(r.FilePath), SubmittedAtUtc = DateTime.UtcNow,
    };

    public static PrintFileResult NotSent(PrintErrorCode code) => PrintFileResult.NotSent(code, "x.pdf");

    public static PrintFileResult Unknown() => new() { Outcome = PrintOutcome.Unknown, ErrorCode = PrintErrorCode.Unknown, Message = PrintMessages.CheckPrinter };
}

internal sealed class TestGate(Func<PrintFileResult, IProgress<string?>?, CancellationToken, Task<QueueWaitResult>>? confirm = null) : IPrinterQueueGate
{
    public int Calls;
    public Task WaitUntilReadyAsync(string printerName, CancellationToken ct) => Task.CompletedTask;
    public Task<QueueWaitResult> ConfirmAsync(string printerName, PrintFileResult result, IProgress<string?>? attention, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        return confirm?.Invoke(result, attention, ct) ?? Task.FromResult(QueueWaitResult.LeftNormally);
    }
}

internal sealed class FakeShell : IShell
{
    public List<string> Reports { get; } = [];
    public List<string> Folders { get; } = [];
    public void OpenReport(string reportPath) => Reports.Add(reportPath);
    public void OpenFolder(string folder) => Folders.Add(folder);
}

/// <summary>A main screen with fakes around it, on a temp folder of empty PDF files.</summary>
internal sealed class Screen : IDisposable
{
    public string Folder { get; }
    public string Data { get; }
    public FakeDialogs Dialogs { get; } = new();
    public FakeTheme Theme { get; } = new();
    public TestEngine Engine { get; } = new();
    public FakePrinterCatalog Catalog { get; } = new();
    public NameInspector Inspector { get; } = new();
    public IPrinterQueueGate Gate { get; set; } = new TestGate();
    public HashSet<string> PdfPrinters { get; } = [];
    public string PdfFolder { get; }
    public FileRunJournal Journal { get; }
    public MainViewModel Vm { get; private set; } = null!;
    public PrintViewModel Print => Vm.Print;
    public FilesViewModel Files => Vm.Files;
    public SettingsStore Store { get; }
    public PresetStore Presets { get; private set; } = null!;
    public FakeShell Shell { get; } = new();
    public string ReportsFolder => Path.Combine(Data, "Reports");
    public PrintedFilesIndex PrintedFiles { get; private set; } = null!;
    public string PresetsPath => Path.Combine(Data, "presets.json");

    /// <summary>Office for step 08 tests; null: no Office on this pretend PC.</summary>
    public IOfficeConverter? Office { get; set; }
    public string ConvertFolder => Path.Combine(Data, "convert");

    public Screen(params string[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", "screen-" + Guid.NewGuid().ToString("N")[..8]);
        Folder = Path.Combine(root, "in");
        Data = Path.Combine(root, "data");
        PdfFolder = Path.Combine(root, "pdfs");
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory(Data);
        foreach (var f in files)
            File.WriteAllText(Path.Combine(Folder, f), "%PDF-1.4 test");
        Store = new SettingsStore(Path.Combine(Data, "settings.json"));
        Journal = new FileRunJournal(Path.Combine(Data, "journal.jsonl"));
    }

    public string JournalPath => Path.Combine(Data, "journal.jsonl");

    public MainViewModel Build(AppSettings? settings = null, RecoveryReport? recovery = null, Action? shutdown = null)
    {
        settings ??= Store.Load();
        Presets = new PresetStore(PresetsPath);
        Presets.Load();
        Presets.MigrateOldOptions(settings);
        var services = new PrintServices
        {
            Catalog = Catalog,
            Engine = Engine,
            Gate = Gate,
            Dialogs = Dialogs,
            Log = new FileLogger(Path.Combine(Data, "logs", "app.log")),
            Journal = Journal,
            History = new FileRunHistory(Path.Combine(Data, "history.jsonl")),
            Power = new FakePowerRequest(),
            Inspect = Inspector.InspectAsync,
            IsPrintToPdf = PdfPrinters.Contains,
            DefaultPdfFolder = PdfFolder,
            Presets = Presets,
            PrintedFiles = PrintedFiles = new PrintedFilesIndex(Path.Combine(Data, "printed-files.jsonl")),
            ReportsFolder = ReportsFolder,
            Shell = Shell,
            Office = Office,
            ConvertFolder = ConvertFolder,
            LogsFolder = Path.Combine(Data, "logs"),
        };
        Vm = new MainViewModel(Theme, Store, settings, services, Inspector, services.Log, Dispatcher.CurrentDispatcher,
            recovery, new RecoveryService(JournalPath, services.Log), shutdown);
        return Vm;
    }

    /// <summary>Lists the printers, chooses one, loads the folder and waits until the screen is ready.</summary>
    public async Task ReadyAsync(string printer = FakePrinterCatalog.Canon, bool loadFolder = true)
    {
        await Vm.StartAsync();
        Print.SelectedPrinter = Print.Printers.First(p => p.Name == printer);
        await Ui.Until(() => !Print.IsLoadingCapabilities, "capabilities");
        if (loadFolder)
        {
            await Files.LoadFolderAsync(Folder);
            await Ui.Until(() => !Files.IsBusy, "files read");
        }
        await Task.Delay(30); // let queued totals run
        Print.RefreshPrintButton();
    }

    public PrintJobItem Item(string name) => Files.Items.Single(i => i.Name == name);

    public async Task PrintAndWaitAsync()
    {
        Dialogs.Answers.Enqueue(0); // Print
        await Print.PrintCommand.ExecuteAsync(null);
    }

    public void Dispose()
    {
        Journal.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(Folder)!, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
