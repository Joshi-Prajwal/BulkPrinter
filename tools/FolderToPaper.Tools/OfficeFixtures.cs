using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace FolderToPaper.Tools;

/// <summary>
/// Office test files (developer and test use only). .docx, .xlsx and .pptx are written with DocumentFormat.OpenXml
/// (MIT) and need no Office. The legacy .doc/.xls/.ppt copies and the password-protected files can only be made by
/// Office itself: <see cref="MakeWithOffice"/> starts its own hidden Word, Excel and PowerPoint for that and refuses to
/// run while any of them is already open.
/// </summary>
public static class OfficeFixtures
{
    /// <summary>A Word file with this many A4 pages (one big line per page: "Word N, page P").</summary>
    public static void Docx(string path, int pages, int n = 1)
    {
        using var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = doc.AddMainDocumentPart();
        var body = new W.Body();
        for (var p = 1; p <= pages; p++)
        {
            var run = new W.Run(new W.RunProperties(new W.FontSize { Val = "72" }), new W.Text($"Word {n}, page {p}"));
            var para = new W.Paragraph(run);
            if (p < pages)
                para.AppendChild(new W.Run(new W.Break { Type = W.BreakValues.Page }));
            body.AppendChild(para);
        }
        body.AppendChild(new W.SectionProperties(new W.PageSize { Width = 11906, Height = 16838 }, // A4 in twentieths of a point
            new W.PageMargin { Top = 1440, Bottom = 1440, Left = 1440, Right = 1440, Header = 720, Footer = 720 }));
        main.Document = new W.Document(body);
        main.Document.Save();
    }

    /// <summary>An Excel file with <paramref name="sheets"/> sheets of a few rows each.</summary>
    public static void Xlsx(string path, int sheets = 2, int rows = 30, int n = 1)
    {
        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var book = doc.AddWorkbookPart();
        book.Workbook = new Workbook();
        var sheetList = book.Workbook.AppendChild(new Sheets());
        for (var s = 1; s <= sheets; s++)
        {
            var part = book.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            for (var r = 1; r <= rows; r++)
            {
                var row = new Row { RowIndex = (uint)r };
                row.Append(new Cell { CellReference = $"A{r}", DataType = CellValues.String, CellValue = new CellValue($"Excel {n} sheet {s} row {r}") });
                row.Append(new Cell { CellReference = $"B{r}", CellValue = new CellValue((r * s).ToString(System.Globalization.CultureInfo.InvariantCulture)) });
                data.Append(row);
            }
            part.Worksheet = new Worksheet(data,
                new PageSetup { PaperSize = 9, Orientation = OrientationValues.Portrait }); // 9 = A4
            sheetList.Append(new Sheet { Id = book.GetIdOfPart(part), SheetId = (uint)s, Name = $"Sheet{s}" });
        }
        book.Workbook.Save();
    }

    /// <summary>A PowerPoint file with this many 16:9 slides ("PowerPoint N, slide S").</summary>
    public static void Pptx(string path, int slides, int n = 1)
    {
        using var doc = PresentationDocument.Create(path, PresentationDocumentType.Presentation);
        var pres = doc.AddPresentationPart();
        var master = pres.AddNewPart<SlideMasterPart>("rIdM");
        var layout = master.AddNewPart<SlideLayoutPart>("rIdL");
        var theme = master.AddNewPart<ThemePart>("rIdT");
        pres.AddPart(theme, "rIdT");
        layout.AddPart(master, "rIdM");
        Feed(theme, ThemeXml);
        Feed(master, $"<p:sldMaster {Ns}><p:cSld>{EmptyTree}</p:cSld><p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/><p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rIdL\"/></p:sldLayoutIdLst></p:sldMaster>");
        Feed(layout, $"<p:sldLayout {Ns}><p:cSld>{EmptyTree}</p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>");
        var ids = new StringBuilder();
        for (var s = 1; s <= slides; s++)
        {
            var slide = pres.AddNewPart<SlidePart>($"rIdS{s}");
            slide.AddPart(layout, "rIdL");
            Feed(slide, $"<p:sld {Ns}><p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>" +
                $"<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Text\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"838200\" y=\"1500000\"/><a:ext cx=\"10515600\" cy=\"2500000\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>" +
                $"<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"en-GB\" sz=\"6000\"/><a:t>PowerPoint {n}, slide {s}</a:t></a:r></a:p></p:txBody></p:sp>" +
                "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>");
            ids.Append($"<p:sldId id=\"{255 + s}\" r:id=\"rIdS{s}\"/>");
        }
        Feed(pres, $"<p:presentation {Ns}><p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rIdM\"/></p:sldMasterIdLst>" +
            $"<p:sldIdLst>{ids}</p:sldIdLst><p:sldSz cx=\"12192000\" cy=\"6858000\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/></p:presentation>");
    }

    private const string Ns = "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
                              "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" " +
                              "xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\"";

    private const string EmptyTree = "<p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/></p:spTree>";

    private static string ThemeXml
    {
        get
        {
            string C(string name, string rgb) => $"<a:{name}><a:srgbClr val=\"{rgb}\"/></a:{name}>";
            var fill = "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>";
            var line = "<a:ln w=\"6350\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln>";
            var effect = "<a:effectStyle><a:effectLst/></a:effectStyle>";
            return "<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" name=\"Test\"><a:themeElements>" +
                   "<a:clrScheme name=\"Test\"><a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1><a:lt1><a:sysClr val=\"window\" lastClr=\"FFFFFF\"/></a:lt1>" +
                   C("dk2", "44546A") + C("lt2", "E7E6E6") + C("accent1", "4472C4") + C("accent2", "ED7D31") + C("accent3", "A5A5A5") +
                   C("accent4", "FFC000") + C("accent5", "5B9BD5") + C("accent6", "70AD47") + C("hlink", "0563C1") + C("folHlink", "954F72") +
                   "</a:clrScheme><a:fontScheme name=\"Test\"><a:majorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont>" +
                   "<a:minorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme>" +
                   $"<a:fmtScheme name=\"Test\"><a:fillStyleLst>{fill}{fill}{fill}</a:fillStyleLst><a:lnStyleLst>{line}{line}{line}</a:lnStyleLst>" +
                   $"<a:effectStyleLst>{effect}{effect}{effect}</a:effectStyleLst><a:bgFillStyleLst>{fill}{fill}{fill}</a:bgFillStyleLst></a:fmtScheme>" +
                   "</a:themeElements></a:theme>";
        }
    }

    private static void Feed(OpenXmlPart part, string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml));
        part.FeedData(stream);
    }

    /// <summary>The OpenXml files: docx (3 pages), xlsx (2 sheets), pptx (4 slides), a corrupt docx, an empty xlsx file.</summary>
    public static void MakeBasic(string folder)
    {
        Directory.CreateDirectory(folder);
        Docx(Path.Combine(folder, "letter.docx"), 3);
        Xlsx(Path.Combine(folder, "figures.xlsx"));
        Pptx(Path.Combine(folder, "slides.pptx"), 4);
        var junk = new byte[4000];
        new Random(3).NextBytes(junk);
        junk[0] = (byte)'P'; junk[1] = (byte)'K'; // looks like a ZIP at first sight, is not
        File.WriteAllBytes(Path.Combine(folder, "corrupt.docx"), junk);
        File.WriteAllText(Path.Combine(folder, "not-really.xlsx"), "This is a text file named like a spreadsheet.");
    }

    /// <summary>
    /// With the real Office: old-format copies (letter.doc, figures.xls, slides.ppt) and password-protected files
    /// (password.docx, password.xlsx, password.pptx, password.doc). Makes the OpenXml files first.
    /// Throws if Word, Excel or PowerPoint is open (never touches the user's Office).
    /// </summary>
    public static void MakeWithOffice(string folder)
    {
        MakeBasic(folder);
        foreach (var name in (string[])["WINWORD", "EXCEL", "POWERPNT"])
            if (Process.GetProcessesByName(name).Length > 0)
                throw new InvalidOperationException($"{name} is running; close it before making Office fixtures.");
        string F(string name) => Path.Combine(Path.GetFullPath(folder), name);

        WithApp("Word.Application", word =>
        {
            word.DisplayAlerts = 0;
            word.AutomationSecurity = 3;
            dynamic doc = word.Documents.Open(FileName: F("letter.docx"), ReadOnly: true, AddToRecentFiles: false, Visible: false);
            doc.SaveAs2(FileName: F("letter.doc"), FileFormat: 0, AddToRecentFiles: false);                // wdFormatDocument
            doc.SaveAs2(FileName: F("password.docx"), FileFormat: 16, Password: "secret", AddToRecentFiles: false);
            doc.SaveAs2(FileName: F("password.doc"), FileFormat: 0, Password: "secret", AddToRecentFiles: false);
            doc.Close(SaveChanges: 0);
            Marshal.FinalReleaseComObject(doc);
        });
        WithApp("Excel.Application", excel =>
        {
            excel.DisplayAlerts = false;
            excel.AutomationSecurity = 3;
            dynamic book = excel.Workbooks.Open(Filename: F("figures.xlsx"), ReadOnly: true, AddToMru: false);
            book.SaveAs(Filename: F("figures.xls"), FileFormat: 56, AddToMru: false);                       // xlExcel8
            book.SaveAs(Filename: F("password.xlsx"), FileFormat: 51, Password: "secret", AddToMru: false);
            book.Close(SaveChanges: false);
            Marshal.FinalReleaseComObject(book);
        });
        WithApp("PowerPoint.Application", ppt =>
        {
            ppt.DisplayAlerts = 1;
            ppt.AutomationSecurity = 3;
            dynamic show = ppt.Presentations.Open(FileName: F("slides.pptx"), ReadOnly: 0, Untitled: 0, WithWindow: 0);
            show.SaveAs(FileName: F("slides.ppt"), FileFormat: 1);                                          // ppSaveAsPresentation
            show.Password = "secret";
            show.SaveAs(FileName: F("password.pptx"), FileFormat: 24);                                      // ppSaveAsOpenXMLPresentation
            show.Close();
            Marshal.FinalReleaseComObject(show);
        });
    }

    private static void WithApp(string progId, Action<dynamic> work)
    {
        var exe = progId.StartsWith("Word") ? "WINWORD" : progId.StartsWith("Excel") ? "EXCEL" : "POWERPNT";
        var before = Process.GetProcessesByName(exe).Select(p => p.Id).ToHashSet();
        dynamic app = Activator.CreateInstance(Type.GetTypeFromProgID(progId, throwOnError: true)!)!;
        var mine = Process.GetProcessesByName(exe).Where(p => !before.Contains(p.Id)).ToList();
        try
        {
            work(app);
        }
        finally
        {
            try { app.Quit(); } catch (Exception) { }
            Marshal.FinalReleaseComObject(app);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            // Office can take several seconds to go after Quit; never leave it running.
            foreach (var p in mine)
            {
                using (p)
                {
                    if (!p.WaitForExit(30_000))
                        p.Kill();
                }
            }
        }
    }
}
