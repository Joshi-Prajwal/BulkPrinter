namespace FolderToPaper.Core;

/// <summary>The visible size of one page as it will print (crop box, rotation applied), in millimetres.</summary>
public readonly record struct PageSize(double WidthMm, double HeightMm)
{
    public static PageSize FromPoints(double width, double height) =>
        new(Math.Round(width * 25.4 / 72, 1), Math.Round(height * 25.4 / 72, 1));
}

/// <summary>Why a PDF cannot be used. None means it is fine.</summary>
/// <summary>Why a PDF cannot be used. None means it is fine. Busy: another program has the file locked right now.</summary>
public enum PdfProblem { None, NeedsPassword, Damaged, EmptyFile, NotFound, NoAccess, TooLarge, TimedOut, Cancelled, Busy }

public sealed record PdfInfo(int PageCount, IReadOnlyList<PageSize> PageSizes, PdfProblem Problem)
{
    public bool IsOk => Problem == PdfProblem.None;
    public bool NeedsUserPassword => Problem == PdfProblem.NeedsPassword;
    public bool IsDamaged => Problem is not (PdfProblem.None or PdfProblem.NeedsPassword or PdfProblem.Cancelled);

    public static PdfInfo Failed(PdfProblem problem) => new(0, [], problem);
}

/// <summary>Names for common paper sizes, matched with about 3 mm tolerance in either orientation.</summary>
public static class PaperNames
{
    public const double ToleranceMm = 3;

    private static readonly (string Name, double W, double H)[] Known =
    [
        ("A5", 148, 210), ("A4", 210, 297), ("A3", 297, 420), ("A2", 420, 594),
        ("B5", 176, 250), ("B4", 250, 353),
        ("Letter", 215.9, 279.4), ("Legal", 215.9, 355.6), ("Tabloid", 279.4, 431.8),
    ];

    /// <summary>"A4", "Letter", or "210 x 330 mm" for a size we have no name for.</summary>
    public static string Describe(PageSize size)
    {
        var (w, h) = (size.WidthMm, size.HeightMm);
        foreach (var k in Known)
        {
            if ((Near(w, k.W) && Near(h, k.H)) || (Near(w, k.H) && Near(h, k.W)))
                return k.Name;
        }
        return $"{Math.Round(w):0} x {Math.Round(h):0} mm";
    }

    /// <summary>One name for a whole file: the shared name, or "Mixed".</summary>
    public static string DescribeFile(IReadOnlyList<PageSize> pages)
    {
        if (pages.Count == 0)
            return "";
        var names = pages.Select(Describe).Distinct().ToList();
        return names.Count == 1 ? names[0] : "Mixed";
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) <= ToleranceMm;
}
