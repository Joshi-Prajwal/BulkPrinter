using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace FolderToPaper.Printing;

/// <summary>Small wrapper around the winspool functions that .NET does not expose.</summary>
internal static class NativeMethods
{
    internal sealed record RawPrinter(string Name, string? Driver, string? Port, uint Status, uint Attributes, uint Jobs = 0);

    private const uint PrinterEnumLocal = 0x2;
    private const uint PrinterEnumConnections = 0x4;
    private const int ErrorInsufficientBuffer = 122;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PRINTER_INFO_2
    {
        public string? pServerName;
        public string pPrinterName;
        public string? pShareName;
        public string? pPortName;
        public string? pDriverName;
        public string? pComment;
        public string? pLocation;
        public IntPtr pDevMode;
        public string? pSepFile;
        public string? pPrintProcessor;
        public string? pDatatype;
        public string? pParameters;
        public IntPtr pSecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint cJobs;
        public uint AveragePPM;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumPrinters(uint flags, string? name, uint level, IntPtr buffer, uint bufferSize, out uint needed, out uint returned);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string printerName, out IntPtr handle, IntPtr defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr handle);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetPrinter(IntPtr handle, uint level, IntPtr buffer, uint bufferSize, out uint needed);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDefaultPrinter(StringBuilder? buffer, ref uint size);

    /// <summary>All local printers and printer connections, one spooler call.</summary>
    internal static List<RawPrinter> EnumeratePrinters()
    {
        const uint flags = PrinterEnumLocal | PrinterEnumConnections;
        EnumPrinters(flags, null, 2, IntPtr.Zero, 0, out var needed, out _);
        if (needed == 0)
            return [];

        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!EnumPrinters(flags, null, 2, buffer, needed, out _, out var count))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            var size = Marshal.SizeOf<PRINTER_INFO_2>();
            var result = new List<RawPrinter>((int)count);
            for (var i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<PRINTER_INFO_2>(buffer + i * size);
                result.Add(new RawPrinter(info.pPrinterName, info.pDriverName, info.pPortName, info.Status, info.Attributes, info.cJobs));
            }
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Fresh status of one printer, or null if Windows could not open it.</summary>
    internal static RawPrinter? GetPrinterInfo(string name)
    {
        if (!OpenPrinter(name, out var handle, IntPtr.Zero))
            return null;
        try
        {
            GetPrinter(handle, 2, IntPtr.Zero, 0, out var needed);
            if (needed == 0)
                return null;
            var buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!GetPrinter(handle, 2, buffer, needed, out _))
                    return null;
                var info = Marshal.PtrToStructure<PRINTER_INFO_2>(buffer);
                return new RawPrinter(info.pPrinterName, info.pDriverName, info.pPortName, info.Status, info.Attributes, info.cJobs);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            ClosePrinter(handle);
        }
    }

    internal static string? GetDefaultPrinterName()
    {
        uint size = 0;
        GetDefaultPrinter(null, ref size);
        if (Marshal.GetLastWin32Error() != ErrorInsufficientBuffer || size == 0)
            return null; // no default printer
        var buffer = new StringBuilder((int)size);
        return GetDefaultPrinter(buffer, ref size) ? buffer.ToString() : null;
    }
}
