using FolderToPaper.Core;

namespace FolderToPaper.Pdf;

/// <summary>
/// An open PDF for printing and picture checks. Each call takes the process-wide PDFium lock for as long as
/// that call needs it, so inspection can continue between pages. Dispose closes every PDFium handle.
/// Not meant to be shared between threads.
/// </summary>
public sealed class PdfFile : IDisposable
{
    private readonly PdfiumDocument _document;

    private PdfFile(PdfiumDocument document, IReadOnlyList<PageSize> sizes)
    {
        _document = document;
        PageSizes = sizes;
    }

    public IReadOnlyList<PageSize> PageSizes { get; }
    public int PageCount => PageSizes.Count;

    /// <summary>Number of PDFium documents open in this process right now (leak checks).</summary>
    public static int OpenDocuments => Volatile.Read(ref PdfiumDocument.OpenCount);

    /// <summary>Opens read-only. Never throws: returns null and the problem instead.</summary>
    public static PdfFile? Open(string path, out PdfProblem problem, FileLogger? log = null)
    {
        Pdfium.Gate.Wait();
        try
        {
            var document = PdfiumDocument.Open(path, out problem, log);
            if (document is null)
                return null;
            var sizes = new PageSize[document.PageCount];
            for (var i = 0; i < sizes.Length; i++)
                sizes[i] = document.PageSize(i);
            return new PdfFile(document, sizes);
        }
        catch (Exception ex)
        {
            log?.Error("Could not open a PDF.", ex);
            problem = PdfProblem.Damaged;
            return null;
        }
        finally
        {
            Pdfium.Gate.Release();
        }
    }

    /// <summary>
    /// Draws a page straight onto a device context (a printer), in device pixels.
    /// rotate: 0 = as is, 1 = 90 degrees clockwise. Returns false if PDFium could not draw it.
    /// </summary>
    public bool RenderToDevice(int pageIndex, IntPtr hdc, int x, int y, int width, int height, int rotate, bool grayscale)
    {
        return WithPage(pageIndex, page =>
            Pdfium.FPDF_RenderPage(hdc, page, x, y, width, height, rotate,
                Pdfium.FlagAnnot | Pdfium.FlagPrinting | (grayscale ? Pdfium.FlagGrayscale : 0)) != 0);
    }

    /// <summary>
    /// Renders a page to a white 32-bit BGRx bitmap and hands the pixels to <paramref name="use"/>
    /// (buffer pointer and stride) while they are alive. The bitmap is freed afterwards.
    /// </summary>
    public bool RenderBitmap(int pageIndex, int width, int height, int rotate, bool grayscale, bool printing,
        Action<IntPtr, int> use)
    {
        if (width <= 0 || height <= 0)
            return false;
        IntPtr bitmap = IntPtr.Zero;
        var rendered = WithPage(pageIndex, page =>
        {
            bitmap = Pdfium.FPDFBitmap_Create(width, height, 0);
            if (bitmap == IntPtr.Zero)
                return false; // out of memory for this size
            Pdfium.FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
            Pdfium.FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, rotate,
                Pdfium.FlagAnnot | (printing ? Pdfium.FlagPrinting : 0) | (grayscale ? Pdfium.FlagGrayscale : 0));
            return true;
        });
        if (bitmap == IntPtr.Zero)
            return false;
        try
        {
            // The pixels belong to this bitmap only; reading them needs no PDFium call, so no lock.
            if (rendered)
                use(Pdfium.FPDFBitmap_GetBuffer(bitmap), Pdfium.FPDFBitmap_GetStride(bitmap));
            return rendered;
        }
        finally
        {
            Pdfium.Gate.Wait();
            try { Pdfium.FPDFBitmap_Destroy(bitmap); }
            finally { Pdfium.Gate.Release(); }
        }
    }

    /// <summary>Grey pixels (0 black .. 255 white), the page stretched to width x height. For picture checks.</summary>
    public unsafe byte[]? RenderGray(int pageIndex, int width, int height)
    {
        var gray = new byte[width * height];
        var ok = RenderBitmap(pageIndex, width, height, 0, grayscale: false, printing: false, (buffer, stride) =>
        {
            var p = (byte*)buffer;
            for (var y = 0; y < height; y++)
            {
                var row = p + (long)y * stride;
                for (var x = 0; x < width; x++)
                {
                    var px = row + x * 4; // B, G, R, x
                    gray[y * width + x] = (byte)((px[2] * 299 + px[1] * 587 + px[0] * 114) / 1000);
                }
            }
        });
        return ok ? gray : null;
    }

    private bool WithPage(int pageIndex, Func<IntPtr, bool> action)
    {
        if (pageIndex < 0 || pageIndex >= PageCount)
            return false;
        Pdfium.Gate.Wait();
        var page = IntPtr.Zero;
        try
        {
            page = Pdfium.FPDF_LoadPage(_document.Handle, pageIndex);
            return page != IntPtr.Zero && action(page);
        }
        finally
        {
            if (page != IntPtr.Zero)
                Pdfium.FPDF_ClosePage(page);
            Pdfium.Gate.Release();
        }
    }

    public void Dispose()
    {
        Pdfium.Gate.Wait();
        try { _document.Dispose(); }
        finally { Pdfium.Gate.Release(); }
    }
}
