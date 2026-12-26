using System.Diagnostics;
using FolderToPaper.Core;

namespace FolderToPaper.App.Services;

/// <summary>
/// MEASUREMENT ONLY (step 10, memory growth in long runs): with FOLDERTOPAPER_MEASURE_MEMORY=1, every 60 seconds a full
/// garbage collection runs and one line is logged: live managed memory, what the managed heap holds from Windows,
/// and private bytes. Private bytes minus the managed heap is native memory (PDFium, GDI, WPF's native parts, drivers).
/// Off by default: a forced collection every minute is not something the product should do.
/// </summary>
public static class MemoryProbe
{
    public const string Variable = "FOLDERTOPAPER_MEASURE_MEMORY";

    public static Timer? StartIfAsked(FileLogger log)
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1") return null;
        log.Info("Measuring memory every 60 s (FOLDERTOPAPER_MEASURE_MEMORY=1).");
        return new Timer(_ => Sample(log), null, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
    }

    private static void Sample(FileLogger log)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        using var self = Process.GetCurrentProcess();
        var info = GC.GetGCMemoryInfo();
        var managed = GC.GetTotalMemory(false) / 1048576.0;
        var committed = info.TotalCommittedBytes / 1048576.0;
        var priv = self.PrivateMemorySize64 / 1048576.0;
        log.Info($"Memory: managed live {managed:F1} MB, managed heap committed {committed:F1} MB, private {priv:F1} MB, " +
                 $"native about {priv - committed:F1} MB.");
    }
}
