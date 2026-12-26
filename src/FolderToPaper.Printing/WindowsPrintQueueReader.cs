using System.Runtime.InteropServices;
using FolderToPaper.Core;

namespace FolderToPaper.Printing;

/// <summary>
/// Reads a printer's Windows queue with EnumJobs (level 1). Read only: the printer is opened with default
/// (use) access and no job is ever paused, changed or deleted. Never throws.
/// </summary>
public sealed class WindowsPrintQueueReader : IPrintQueueReader
{
    private readonly FileLogger? _log;
    private bool _loggedFailure;

    public WindowsPrintQueueReader(FileLogger? log = null) => _log = log;

    public IReadOnlyList<QueueJob>? ReadJobs(string printerName)
    {
        IntPtr handle = IntPtr.Zero;
        try
        {
            if (!OpenPrinter(printerName, out handle, IntPtr.Zero))
                return Fail(printerName, "OpenPrinter", Marshal.GetLastWin32Error());

            EnumJobs(handle, 0, MaxJobs, 1, IntPtr.Zero, 0, out var needed, out _);
            if (needed == 0)
                return [];
            var buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!EnumJobs(handle, 0, MaxJobs, 1, buffer, needed, out _, out var returned))
                    return Fail(printerName, "EnumJobs", Marshal.GetLastWin32Error());
                var jobs = new List<QueueJob>((int)returned);
                var size = Marshal.SizeOf<JOB_INFO_1>();
                for (var i = 0; i < returned; i++)
                {
                    var info = Marshal.PtrToStructure<JOB_INFO_1>(buffer + i * size);
                    jobs.Add(new QueueJob((int)info.JobId, info.pDocument ?? "", info.pUserName, ToUtc(info.Submitted),
                        (QueueJobFlags)info.Status)
                    { PagesPrinted = (int)Math.Min(info.PagesPrinted, int.MaxValue), TotalPages = (int)Math.Min(info.TotalPages, int.MaxValue) });
                }
                return jobs;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception ex)
        {
            if (!_loggedFailure) _log?.Warn($"Could not read the print queue of '{printerName}'.", ex);
            _loggedFailure = true;
            return null;
        }
        finally
        {
            if (handle != IntPtr.Zero)
                ClosePrinter(handle);
        }
    }

    private IReadOnlyList<QueueJob>? Fail(string printer, string call, int error)
    {
        if (!_loggedFailure) _log?.Warn($"Could not read the print queue of '{printer}' ({call} error {error}).");
        _loggedFailure = true;
        return null;
    }

    /// <summary>JOB_INFO_1.Submitted is a SYSTEMTIME in UTC.</summary>
    private static DateTime ToUtc(SYSTEMTIME t)
    {
        try { return new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, t.Milliseconds, DateTimeKind.Utc); }
        catch (ArgumentOutOfRangeException) { return DateTime.MinValue; }
    }

    private const uint MaxJobs = 1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEMTIME
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JOB_INFO_1
    {
        public uint JobId;
        public string? pPrinterName;
        public string? pMachineName;
        public string? pUserName;
        public string? pDocument;
        public string? pDatatype;
        public string? pStatus;
        public uint Status;
        public uint Priority;
        public uint Position;
        public uint TotalPages;
        public uint PagesPrinted;
        public SYSTEMTIME Submitted;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string printerName, out IntPtr handle, IntPtr defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr handle);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumJobs(IntPtr handle, uint firstJob, uint noJobs, uint level, IntPtr buffer, uint bufferSize,
        out uint needed, out uint returned);
}
