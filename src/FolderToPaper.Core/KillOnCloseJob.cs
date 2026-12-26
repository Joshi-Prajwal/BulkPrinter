using System.Runtime.InteropServices;

namespace FolderToPaper.Core;

/// <summary>
/// A Windows job object that ends its processes when FolderToPaper ends, however it ends (even killed). Our hidden Office
/// programs and the PDF reader workers are put in it, so they can never be left running after a crash.
/// </summary>
public sealed class KillOnCloseJob : IDisposable
{
    private readonly IntPtr _job;
    private readonly FileLogger? _log;

    public KillOnCloseJob(FileLogger? log)
    {
        _log = log;
        _job = CreateJobObject(IntPtr.Zero, null);
        if (_job == IntPtr.Zero)
            return;
        var info = new JobObjectExtendedLimitInformation { BasicLimitInformation = new JobObjectBasicLimitInformation { LimitFlags = KillOnJobClose } };
        var length = Marshal.SizeOf<JobObjectExtendedLimitInformation>();
        var ptr = Marshal.AllocHGlobal(length);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            if (!SetInformationJobObject(_job, ExtendedLimitInformation, ptr, (uint)length))
                _log?.Warn("Could not set up the Office clean-up job.");
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public void Add(int pid)
    {
        if (_job == IntPtr.Zero) return;
        var process = OpenProcess(ProcessSetQuota | ProcessTerminate, false, pid);
        if (process == IntPtr.Zero)
        {
            _log?.Warn("Could not open our Office process for clean-up.");
            return;
        }
        try
        {
            if (!AssignProcessToJobObject(_job, process))
                _log?.Warn($"Could not add our Office process to the clean-up job (error {Marshal.GetLastWin32Error()}).");
        }
        finally
        {
            CloseHandle(process);
        }
    }

    public void Dispose()
    {
        if (_job != IntPtr.Zero) CloseHandle(_job); // ends anything still in it
    }

    private const int ExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;
    private const uint ProcessSetQuota = 0x0100, ProcessTerminate = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
