using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FolderToPaper.Core;

namespace FolderToPaper.Pdf;

/// <summary>
/// The few PDFium functions we use, called directly (no third-party wrapper).
/// PDFium is not thread-safe: every call must happen while holding <see cref="Gate"/>.
/// </summary>
internal static unsafe class Pdfium
{
    private const string Dll = "pdfium";

    public const uint ErrPassword = 4;
    public const int FlagAnnot = 0x01;
    public const int FlagGrayscale = 0x08;
    public const int FlagPrinting = 0x800;

    /// <summary>One PDFium user at a time, for the whole process.</summary>
    public static readonly SemaphoreSlim Gate = new(1, 1);

    private static bool _initialised;

    [StructLayout(LayoutKind.Sequential)]
    public struct FileAccess
    {
        public uint FileLength; // "unsigned long" is 32-bit on Windows
        public delegate* unmanaged[Cdecl]<IntPtr, uint, byte*, uint, int> GetBlock;
        public IntPtr Param;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SizeF
    {
        public float Width;
        public float Height;
    }

    [DllImport(Dll)] private static extern void FPDF_InitLibrary();
    [DllImport(Dll)] public static extern IntPtr FPDF_LoadCustomDocument(FileAccess* access, byte* password);
    [DllImport(Dll)] public static extern uint FPDF_GetLastError();
    [DllImport(Dll)] public static extern int FPDF_GetPageCount(IntPtr document);
    [DllImport(Dll)] public static extern int FPDF_GetPageSizeByIndexF(IntPtr document, int index, SizeF* size);
    [DllImport(Dll)] public static extern void FPDF_CloseDocument(IntPtr document);
    [DllImport(Dll)] public static extern IntPtr FPDF_LoadPage(IntPtr document, int index);
    [DllImport(Dll)] public static extern void FPDF_ClosePage(IntPtr page);
    [DllImport(Dll)] public static extern int FPDF_RenderPage(IntPtr hdc, IntPtr page, int x, int y, int width, int height, int rotate, int flags);
    [DllImport(Dll)] public static extern IntPtr FPDFBitmap_Create(int width, int height, int alpha);
    [DllImport(Dll)] public static extern int FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint colour);
    [DllImport(Dll)] public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int x, int y, int width, int height, int rotate, int flags);
    [DllImport(Dll)] public static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);
    [DllImport(Dll)] public static extern int FPDFBitmap_GetStride(IntPtr bitmap);
    [DllImport(Dll)] public static extern void FPDFBitmap_Destroy(IntPtr bitmap);

    /// <summary>Call with <see cref="Gate"/> held.</summary>
    public static void EnsureInitialised()
    {
        if (_initialised)
            return;
        FPDF_InitLibrary();
        _initialised = true;
    }

    /// <summary>
    /// PDFium asks for file bytes through this callback, so the file is opened by .NET:
    /// read-only, Unicode names and paths longer than 260 characters all work.
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int ReadBlock(IntPtr param, uint position, byte* buffer, uint size)
    {
        try
        {
            var stream = (Stream)GCHandle.FromIntPtr(param).Target!;
            stream.Position = position;
            stream.ReadExactly(new Span<byte>(buffer, checked((int)size)));
            return 1;
        }
        catch
        {
            return 0; // PDFium then reports the file as damaged; an exception must never cross into native code
        }
    }
}

/// <summary>
/// An open PDFium document plus the .NET stream it reads from. Not thread-safe:
/// every method must be called while holding <see cref="Pdfium.Gate"/>.
/// </summary>
internal sealed unsafe class PdfiumDocument : IDisposable
{
    private readonly FileStream _stream;
    private readonly GCHandle _handle;
    private readonly Pdfium.FileAccess* _access;
    private IntPtr _document;

    /// <summary>Number of documents currently open (for leak tests).</summary>
    public static int OpenCount;

    private PdfiumDocument(FileStream stream, GCHandle handle, Pdfium.FileAccess* access, IntPtr document)
    {
        _stream = stream;
        _handle = handle;
        _access = access;
        _document = document;
        Interlocked.Increment(ref OpenCount);
    }

    public IntPtr Handle => _document;

    /// <summary>ERROR_SHARING_VIOLATION (32) or ERROR_LOCK_VIOLATION (33): another program holds the file.</summary>
    private static bool IsSharingViolation(Exception ex) => ex is IOException && (ex.HResult & 0xFFFF) is 32 or 33;

    /// <summary>Opens a file read-only. Returns null and a problem when it cannot.</summary>
    public static PdfiumDocument? Open(string path, out PdfProblem problem, FileLogger? log = null)
    {
        problem = PdfProblem.None;
        FileStream stream;
        try
        {
            path = SafePath.ForOpen(path); // "CON.pdf" on Windows 10: the file, not the device
            var info = new FileInfo(path);
            if (!info.Exists) { problem = PdfProblem.NotFound; return null; }
            if (info.Length == 0) { problem = PdfProblem.EmptyFile; return null; }
            if (info.Length > uint.MaxValue) { problem = PdfProblem.TooLarge; return null; }
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.RandomAccess);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            log?.Warn("Could not open a PDF for reading.", ex);
            problem = ex is FileNotFoundException or DirectoryNotFoundException ? PdfProblem.NotFound
                : IsSharingViolation(ex) ? PdfProblem.Busy
                : PdfProblem.NoAccess;
            return null;
        }

        var handle = GCHandle.Alloc(stream);
        var access = (Pdfium.FileAccess*)NativeMemory.Alloc((nuint)sizeof(Pdfium.FileAccess));
        try
        {
            Pdfium.EnsureInitialised();
            access->FileLength = (uint)stream.Length;
            access->GetBlock = &Pdfium.ReadBlock;
            access->Param = GCHandle.ToIntPtr(handle);
            var document = Pdfium.FPDF_LoadCustomDocument(access, null);
            if (document == IntPtr.Zero)
            {
                problem = Pdfium.FPDF_GetLastError() == Pdfium.ErrPassword ? PdfProblem.NeedsPassword : PdfProblem.Damaged;
            }
            else if (Pdfium.FPDF_GetPageCount(document) <= 0)
            {
                Pdfium.FPDF_CloseDocument(document);
                problem = PdfProblem.Damaged;
            }
            else
            {
                return new PdfiumDocument(stream, handle, access, document);
            }
        }
        catch (Exception ex)
        {
            log?.Error("PDFium failed to open a PDF.", ex);
            problem = PdfProblem.Damaged;
        }
        NativeMemory.Free(access);
        handle.Free();
        stream.Dispose();
        return null;
    }

    public int PageCount => Pdfium.FPDF_GetPageCount(_document);

    /// <summary>Visible size (crop box, /Rotate applied), or default if PDFium cannot tell.</summary>
    public PageSize PageSize(int index)
    {
        Pdfium.SizeF size;
        return Pdfium.FPDF_GetPageSizeByIndexF(_document, index, &size) != 0
            ? Core.PageSize.FromPoints(size.Width, size.Height)
            : default;
    }

    public void Dispose()
    {
        if (_document == IntPtr.Zero)
            return;
        Pdfium.FPDF_CloseDocument(_document);
        _document = IntPtr.Zero;
        NativeMemory.Free(_access);
        _handle.Free();
        _stream.Dispose();
        Interlocked.Decrement(ref OpenCount);
    }
}
