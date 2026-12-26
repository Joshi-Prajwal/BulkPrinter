using System.Diagnostics;
using System.Runtime.InteropServices;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Printing;

namespace FolderToPaper.Tools;

/// <summary>
/// Step 10, B: where does memory grow during a long run? Runs one part of printing many times and writes, every
/// 100 files, private bytes, the managed heap after a full collection, GDI/USER objects, handles and threads.
/// Modes: print (the real engine to Microsoft Print to PDF), pdfium (open, read and draw each page to a bitmap, no
/// printer), open (open and close only).
/// </summary>
public static class LeakProbe
{
    [DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr process, int flags);

    public static async Task<int> Run(string mode, string folder, int count, string outFolder)
    {
        var files = Directory.GetFiles(folder, "*.pdf").Order(StringComparer.Ordinal).Take(count).ToList();
        Directory.CreateDirectory(outFolder);
        var engine = new WindowsPrintEngine(new WindowsPrinterCatalog());
        var printer = mode == "print" ? PrintCheck.RequirePrintToPdf() : "";
        using var self = Process.GetCurrentProcess();
        var timer = Stopwatch.StartNew();
        void Line(string what)
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            self.Refresh();
            var info = GC.GetGCMemoryInfo();
            Console.WriteLine($"{what,-10} private {self.PrivateMemorySize64 / 1048576.0,7:F1} MB  managed {GC.GetTotalMemory(false) / 1048576.0,6:F1} MB  " +
                $"gc-committed {info.TotalCommittedBytes / 1048576.0,6:F1} MB  GDI {GetGuiResources(self.Handle, 0),3}  USER {GetGuiResources(self.Handle, 1),3}  " +
                $"handles {self.HandleCount,5}  threads {self.Threads.Count,3}  {timer.Elapsed.TotalSeconds,6:F0} s");
        }
        Line("start");
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            switch (mode)
            {
                case "print":
                    var target = Path.Combine(outFolder, $"out-{i % 4}.pdf");
                    var r = await engine.PrintFileAsync(new PrintRequest(file, printer) { OutputFile = target }, null, CancellationToken.None);
                    if (r.Outcome != PrintOutcome.Sent) Console.WriteLine($"  {Path.GetFileName(file)}: {r.Outcome} {r.ErrorCode}");
                    await PrintCheck.WaitForFileAsync(target, TimeSpan.FromSeconds(60));
                    break;
                case "pdfium":
                    using (var pdf = PdfFile.Open(file, out _))
                        for (var p = 0; p < (pdf?.PageCount ?? 0); p++)
                            pdf!.RenderBitmap(p, 200, 280, 0, false, printing: true, (_, _) => { });
                    break;
                default:
                    using (PdfFile.Open(file, out _)) { }
                    break;
            }
            if ((i + 1) % 100 == 0) Line($"{i + 1} files");
        }
        Line("end");
        return 0;
    }
}
