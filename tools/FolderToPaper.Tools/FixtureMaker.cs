using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace FolderToPaper.Tools;

/// <summary>
/// Creates the test PDFs. Developer and test use only (PDFsharp, MIT); never shipped.
/// Every file name is a constant so tests can refer to it.
/// </summary>
public static class FixtureMaker
{
    public const string Pages5 = "pages-5.pdf";
    public const string Pages20 = "pages-20.pdf";
    public const string Pages1 = "pages-1.pdf";
    public const string A4 = "a4.pdf";
    public const string A3 = "a3.pdf";
    public const string Letter = "letter.pdf";
    public const string Landscape = "landscape-a4.pdf";
    public const string MixedA4A3 = "mixed-a4-then-a3.pdf";
    public const string Rotate90 = "rotate-90.pdf";
    public const string CropBox = "cropbox-150x200.pdf";
    public const string Damaged = "damaged.pdf";
    public const string NotAPdf = "not-a-pdf.pdf";
    public const string Empty = "empty.pdf";
    public const string UserPassword = "user-password.pdf";
    public const string OwnerPasswordOnly = "owner-password-only.pdf";
    public const string Unicode = "Facture 日本語 ñandú é.pdf";
    public const string UpperCaseExtension = "UPPER-CASE.PDF";
    public const string Hidden = "hidden.pdf";
    public const string OfficeTemp = "~$temp.pdf";
    public const string TextFile = "notes.txt";
    public const string Numbered20 = "numbered-20.pdf";
    public const string Colour = "colour.pdf";
    public static readonly string NestedA = Path.Combine("nested", "sub-1", "nested-a.pdf");
    public static readonly string NestedB = Path.Combine("nested", "sub-1", "sub-2", "nested-b.pdf");
    public static readonly string LongPath = Path.Combine(
        "long-path", new string('a', 100), new string('b', 100), new string('c', 120) + ".pdf");

    public const double A4W = 210, A4H = 297, A3W = 297, A3H = 420, LetterW = 215.9, LetterH = 279.4;

    private static readonly object FontGate = new();
    private static bool _fontsReady;

    /// <summary>Deletes and recreates the folder with every fixture.</summary>
    public static void MakeAll(string folder)
    {
        ClearFolder(folder);
        Directory.CreateDirectory(folder);
        string P(string name) => Path.Combine(folder, name);

        Write(P(Pages5), Doc(Enumerable.Repeat((A4W, A4H), 5)));
        Write(P(Pages20), Doc(Enumerable.Repeat((A4W, A4H), 20)));
        Write(P(Pages1), Doc([(A4W, A4H)]));
        Write(P(A4), Doc([(A4W, A4H)]));
        Write(P(A3), Doc([(A3W, A3H)]));
        Write(P(Letter), Doc([(LetterW, LetterH)]));
        Write(P(Landscape), Doc([(A4H, A4W)]));
        Write(P(MixedA4A3), Doc([(A4W, A4H), (A3W, A3H)]));
        Write(P(Rotate90), Doc([(A4W, A4H)], page => page.Rotate = 90));
        Write(P(CropBox), Doc([(A4W, A4H)], page =>
        {
            // Visible area: 150 x 200 mm. Draw inside it (top-left based coordinates: x 30..180, y 57..257 mm),
            // so the picture check has something to compare.
            using (var gfx = XGraphics.FromPdfPage(page))
            {
                gfx.DrawRectangle(new XPen(XColors.Black, 4), Mm(35), Mm(62), Mm(140), Mm(190));
                gfx.DrawString("CROP", new XFont("Arial", 72, XFontStyleEx.Bold), XBrushes.Black,
                    new XRect(Mm(30), Mm(57), Mm(150), Mm(200)), XStringFormats.Center);
            }
            page.CropBox = new PdfRectangle(new XPoint(Mm(30), Mm(40)), new XPoint(Mm(180), Mm(240)));
        }));

        var damaged = new byte[4096];
        new Random(7).NextBytes(damaged);
        File.WriteAllBytes(P(Damaged), [.. Encoding.ASCII.GetBytes("%PDF-1.7\n"), .. damaged]);
        File.WriteAllText(P(NotAPdf), "This is a text file with a .pdf name.");
        File.WriteAllBytes(P(Empty), []);

        Write(P(UserPassword), Doc([(A4W, A4H)], doc: d =>
        {
            d.SecuritySettings.UserPassword = "user";
            d.SecuritySettings.OwnerPassword = "owner";
        }));
        Write(P(OwnerPasswordOnly), Doc(Enumerable.Repeat((A4W, A4H), 2), doc: d =>
        {
            d.SecuritySettings.OwnerPassword = "owner";
            d.SecuritySettings.PermitPrint = true;
            d.SecuritySettings.PermitModifyDocument = false;
        }));

        Write(P(Numbered20), Numbered(20));
        Write(P(Colour), ColourPage());
        Write(P(Unicode), Doc([(A4W, A4H)]));
        Write(P(UpperCaseExtension), Doc([(A4W, A4H)]));
        Write(P(NestedA), Doc([(A4W, A4H)]));
        Write(P(NestedB), Doc(Enumerable.Repeat((A4W, A4H), 3)));
        Write(P(LongPath), Doc(Enumerable.Repeat((A4W, A4H), 2)));
        Write(P(OfficeTemp), Doc([(A4W, A4H)]));
        File.WriteAllText(P(TextFile), "not a pdf");
        Write(P(Hidden), Doc([(A4W, A4H)]));
        File.SetAttributes(P(Hidden), FileAttributes.Hidden);
    }

    /// <summary>Many files with mixed page counts (1 to 20) for timing. Same files every time.</summary>
    public static void MakeMany(string folder, int count, bool tiny)
    {
        ClearFolder(folder);
        Directory.CreateDirectory(folder);
        var random = new Random(42);
        var template1 = Doc([(A4W, A4H)], text: !tiny);
        for (var i = 1; i <= count; i++)
        {
            var bytes = tiny ? template1 : Doc(Enumerable.Repeat((A4W, A4H), random.Next(1, 21)));
            File.WriteAllBytes(Path.Combine(folder, $"document-{i}.pdf"), bytes);
        }
    }

    /// <summary>One A4 file per entry, with that many pages: "doc-01-5p.pdf", "doc-02-1p.pdf", ...</summary>
    public static List<string> MakePages(string folder, IReadOnlyList<int> pageCounts)
    {
        ClearFolder(folder);
        Directory.CreateDirectory(folder);
        var paths = new List<string>();
        for (var i = 0; i < pageCounts.Count; i++)
        {
            var path = Path.Combine(folder, $"doc-{i + 1:00}-{pageCounts[i]}p.pdf");
            File.WriteAllBytes(path, Doc(Enumerable.Repeat((A4W, A4H), pageCounts[i])));
            paths.Add(path);
        }
        return paths;
    }

    private static void ClearFolder(string folder)
    {
        if (!Directory.Exists(folder))
            return;
        foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions
        { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, recursive: true);
    }

    private static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static double Mm(double mm) => mm * 72 / 25.4;

    private static byte[] Doc(IEnumerable<(double W, double H)> pages, Action<PdfPage>? page = null,
        Action<PdfDocument>? doc = null, bool text = true)
    {
        EnsureFonts();
        using var document = new PdfDocument();
        var sizes = pages.ToList();
        for (var i = 0; i < sizes.Count; i++)
        {
            var p = document.AddPage();
            p.Width = XUnit.FromMillimeter(sizes[i].W);
            p.Height = XUnit.FromMillimeter(sizes[i].H);
            if (text)
            {
                using var gfx = XGraphics.FromPdfPage(p);
                gfx.DrawRectangle(XPens.Black, Mm(10), Mm(10), p.Width.Point - Mm(20), p.Height.Point - Mm(20));
                gfx.DrawString($"Page {i + 1} of {sizes.Count}  ({sizes[i].W:0.#} x {sizes[i].H:0.#} mm)",
                    new XFont("Arial", 20), XBrushes.Black, new XPoint(Mm(20), Mm(30)));
            }
            page?.Invoke(p);
        }
        doc?.Invoke(document);
        using var stream = new MemoryStream();
        document.Save(stream);
        return stream.ToArray();
    }

    /// <summary>20 A4 pages, each with its own huge number, so a page in the wrong place is easy to see.</summary>
    private static byte[] Numbered(int count)
    {
        EnsureFonts();
        using var document = new PdfDocument();
        for (var i = 1; i <= count; i++)
        {
            var p = document.AddPage();
            p.Width = XUnit.FromMillimeter(A4W);
            p.Height = XUnit.FromMillimeter(A4H);
            using var gfx = XGraphics.FromPdfPage(p);
            gfx.DrawRectangle(new XPen(XColors.Black, 3), Mm(10), Mm(10), p.Width.Point - Mm(20), p.Height.Point - Mm(20));
            gfx.DrawString(i.ToString(), new XFont("Arial", 300, XFontStyleEx.Bold), XBrushes.Black,
                new XRect(0, 0, p.Width.Point, p.Height.Point), XStringFormats.Center);
            // A bar whose position depends on the page number: catches swapped pages even for similar digits.
            gfx.DrawRectangle(XBrushes.Black, Mm(15 + (i - 1) * 8.5), Mm(260), Mm(8), Mm(20));
            gfx.DrawString($"Page {i} of {count}", new XFont("Arial", 14), XBrushes.Black, new XPoint(Mm(20), Mm(25)));
        }
        using var stream = new MemoryStream();
        document.Save(stream);
        return stream.ToArray();
    }

    /// <summary>One A4 page with strong red, green and blue areas, to check black-and-white output.</summary>
    private static byte[] ColourPage()
    {
        EnsureFonts();
        using var document = new PdfDocument();
        var p = document.AddPage();
        p.Width = XUnit.FromMillimeter(A4W);
        p.Height = XUnit.FromMillimeter(A4H);
        using (var gfx = XGraphics.FromPdfPage(p))
        {
            gfx.DrawRectangle(XBrushes.Red, Mm(20), Mm(30), Mm(170), Mm(70));
            gfx.DrawRectangle(XBrushes.Green, Mm(20), Mm(110), Mm(170), Mm(70));
            gfx.DrawRectangle(XBrushes.Blue, Mm(20), Mm(190), Mm(170), Mm(70));
            gfx.DrawString("Colour test", new XFont("Arial", 24), XBrushes.Black, new XPoint(Mm(20), Mm(20)));
        }
        using var stream = new MemoryStream();
        document.Save(stream);
        return stream.ToArray();
    }

    private static void EnsureFonts()
    {
        lock (FontGate)
        {
            if (_fontsReady)
                return;
            GlobalFontSettings.UseWindowsFontsUnderWindows = true;
            _fontsReady = true;
        }
    }
}
