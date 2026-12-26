using System.Diagnostics;
using System.Windows.Threading;
using FolderToPaper.Core;

namespace FolderToPaper.App.Services;

/// <summary>
/// MEASUREMENT ONLY (step 10, tools\check-budgets.ps1): with FOLDERTOPAPER_MEASURE_UI=1 a 20 ms heartbeat on the screen
/// thread measures how long the screen could not react ("stall" = the beat came late). Every 10 seconds the longest stall
/// of those 10 seconds is logged ("UI stall: longest 35 ms ..."), and the longest of the whole session at exit.
/// Off by default: it would cost CPU while idle.
/// </summary>
public sealed class UiStallMonitor
{
    public const string Variable = "FOLDERTOPAPER_MEASURE_UI";
    private const int BeatMs = 20;

    private readonly FileLogger _log;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Stopwatch _window = Stopwatch.StartNew();
    private long _last;
    private long _windowMax;
    private long _sessionMax;

    private UiStallMonitor(Dispatcher dispatcher, FileLogger log)
    {
        _log = log;
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(BeatMs), DispatcherPriority.Input, (_, _) => Beat(), dispatcher);
        timer.Start();
    }

    public static UiStallMonitor? StartIfAsked(Dispatcher dispatcher, FileLogger log)
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1") return null;
        log.Info("Measuring UI stalls (FOLDERTOPAPER_MEASURE_UI=1).");
        return new UiStallMonitor(dispatcher, log);
    }

    private void Beat()
    {
        var now = _clock.ElapsedMilliseconds;
        if (_last > 0)
        {
            var stall = Math.Max(0, now - _last - BeatMs);
            _windowMax = Math.Max(_windowMax, stall);
            _sessionMax = Math.Max(_sessionMax, stall);
        }
        _last = now;
        if (_window.ElapsedMilliseconds >= 10_000)
        {
            _log.Info($"UI stall: longest {_windowMax} ms in the last 10 s (longest so far {_sessionMax} ms).");
            _windowMax = 0;
            _window.Restart();
        }
    }

    public void Report() => _log.Info($"UI stall: longest of the session {_sessionMax} ms.");
}
