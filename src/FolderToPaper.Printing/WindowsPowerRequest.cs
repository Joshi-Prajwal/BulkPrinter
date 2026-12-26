using System.Runtime.InteropServices;
using FolderToPaper.Core;

namespace FolderToPaper.Printing;

/// <summary>
/// Keeps Windows from sleeping while a run is active: SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED).
/// Never ES_DISPLAY_REQUIRED: the screen may still turn off. The setting belongs to the thread that made it, and the
/// runner moves between threads, so one small thread holds it: it sets the flag, sleeps on an event (no CPU),
/// clears the flag and ends. Windows also drops it when the process ends, so a crash cannot keep the PC awake.
/// </summary>
public sealed class WindowsPowerRequest : IPowerRequest, IDisposable
{
    private readonly object _gate = new();
    private readonly FileLogger? _log;
    private ManualResetEventSlim? _release;
    private Thread? _thread;

    public WindowsPowerRequest(FileLogger? log = null) => _log = log;

    public void Acquire()
    {
        lock (_gate)
        {
            if (_thread is not null)
                return;
            var release = _release = new ManualResetEventSlim(false);
            using var started = new ManualResetEventSlim(false);
            _thread = new Thread(() =>
            {
                if (SetThreadExecutionState(EsContinuous | EsSystemRequired) == 0)
                    _log?.Warn("Windows did not accept the keep-awake request.");
                started.Set();
                release.Wait();
                SetThreadExecutionState(EsContinuous);
            })
            { IsBackground = true, Name = "FolderToPaper keep awake" };
            _thread.Start();
            started.Wait();
        }
    }

    public void Release()
    {
        lock (_gate)
        {
            if (_thread is null)
                return;
            _release!.Set();
            _thread.Join(TimeSpan.FromSeconds(5));
            _release.Dispose();
            _release = null;
            _thread = null;
        }
    }

    public bool IsHeld { get { lock (_gate) return _thread is not null; } }

    public void Dispose() => Release();

    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
