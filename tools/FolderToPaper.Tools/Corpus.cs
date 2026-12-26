using System.Diagnostics;
using System.Globalization;
using System.Text;
using FolderToPaper.Core;
using FolderToPaper.Pdf;
using FolderToPaper.Printing;

namespace FolderToPaper.Tools;

/// <summary>
/// Step 10: damaged PDFs on purpose (developer and test use only). Mutations of the real fixtures (byte flips,
/// truncation, deleted xref, absurd numbers) plus hand-built hostile structures (circular page trees, deep nesting,
/// zero-size pages, huge claimed page counts and sizes). Deterministic: the same seed gives the same files.
/// </summary>
public static class Corpus
{
    public static int MakePdfs(string folder, string fixtures, int seed = 10)
    {
        Directory.CreateDirectory(folder);
        var rnd = new Random(seed);
        var sources = new[] { FixtureMaker.Pages5, FixtureMaker.Numbered20, FixtureMaker.Rotate90, FixtureMaker.CropBox,
                              FixtureMaker.MixedA4A3, FixtureMaker.Landscape, FixtureMaker.Pages1, FixtureMaker.Colour }
            .Select(n => (Name: Path.GetFileNameWithoutExtension(n), Bytes: File.ReadAllBytes(Path.Combine(fixtures, n)))).ToList();
        var count = 0;
        void Save(string name, byte[] bytes) { File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), bytes); count++; }

        foreach (var (name, bytes) in sources)
        {
            // Random byte flips: 1 to 200 bytes, 80 variants per source.
            for (var v = 0; v < 150; v++)
            {
                var b = (byte[])bytes.Clone();
                var flips = 1 + rnd.Next(v < 75 ? 10 : 200);
                for (var f = 0; f < flips; f++) b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
                Save($"flip-{name}-{v:000}", b);
            }
            // Truncation at 60 points spread over the file.
            for (var t = 0; t < 80; t++)
                Save($"cut-{name}-{t:000}", bytes[..Math.Max(1, (int)((long)bytes.Length * (t + 1) / 81))]);
            // Text-level changes in the PDF syntax.
            var text = Encoding.Latin1.GetString(bytes);
            void Edit(string tag, string changed) { if (changed != text) Save($"edit-{name}-{tag}", Encoding.Latin1.GetBytes(changed)); }
            Edit("no-xref", Cut(text, "xref", "trailer"));
            Edit("no-startxref", text.Replace("startxref", "startxrxf"));
            Edit("no-trailer", text.Replace("trailer", "trailex"));
            Edit("bad-xref-offsets", System.Text.RegularExpressions.Regex.Replace(text, @"\b\d{10} 00000 n", m => $"{rnd.Next(int.MaxValue):D10} 00000 n"));
            Edit("count-huge", System.Text.RegularExpressions.Regex.Replace(text, @"/Count \d+", "/Count 2147483647"));
            Edit("count-negative", System.Text.RegularExpressions.Regex.Replace(text, @"/Count \d+", "/Count -5"));
            Edit("mediabox-huge", System.Text.RegularExpressions.Regex.Replace(text, @"/MediaBox \[[^\]]*\]", "/MediaBox [0 0 1e30 1e30]"));
            Edit("mediabox-14400", System.Text.RegularExpressions.Regex.Replace(text, @"/MediaBox \[[^\]]*\]", "/MediaBox [0 0 14400 14400]"));
            Edit("mediabox-zero", System.Text.RegularExpressions.Regex.Replace(text, @"/MediaBox \[[^\]]*\]", "/MediaBox [0 0 0 0]"));
            Edit("mediabox-negative", System.Text.RegularExpressions.Regex.Replace(text, @"/MediaBox \[[^\]]*\]", "/MediaBox [500 800 -1 -1]"));
            Edit("mediabox-nan", System.Text.RegularExpressions.Regex.Replace(text, @"/MediaBox \[[^\]]*\]", "/MediaBox [0 0 nan inf]"));
            Edit("rotate-absurd", text.Replace("/Type /Page", "/Rotate 123456789 /Type /Page").Replace("/Type/Page", "/Rotate 123456789/Type/Page"));
            Edit("rotate-45", text.Replace("/Type /Page", "/Rotate 45 /Type /Page").Replace("/Type/Page", "/Rotate 45/Type/Page"));
            Edit("rotate-negative", text.Replace("/Type /Page", "/Rotate -270 /Type /Page").Replace("/Type/Page", "/Rotate -270/Type/Page"));
            Edit("length-huge", System.Text.RegularExpressions.Regex.Replace(text, @"/Length \d+", "/Length 2147483647"));
            Edit("filter-wrong", text.Replace("/FlateDecode", "/DCTDecode"));
        }

        // Hand-built hostile structures (valid syntax, absurd meaning).
        Save("hostile-circular-kids", Pdf(["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [2 0 R 3 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>"]));
        Save("hostile-page-is-own-parent", Pdf(["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 /Parent 3 0 R >>"]));
        Save("hostile-catalog-loop", Pdf(["<< /Type /Catalog /Pages 1 0 R >>"]));
        Save("hostile-two-trees-loop", Pdf(["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Pages /Kids [2 0 R] /Count 1 >>"]));
        Save("hostile-count-billion", Pdf(["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1000000000 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>"]));
        Save("hostile-zero-page", Pdf(["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 0 0] >>"]));
        Save("hostile-huge-page", Pdf(["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 1e38 1e38] /UserUnit 75000 >>"]));
        Save("hostile-no-pages", Pdf(["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [] /Count 0 >>"]));
        foreach (var depth in (int[])[100, 1_000, 10_000, 100_000, 1_000_000])
        {
            Save($"hostile-nested-arrays-{depth}", Pdf(["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Junk {new string('[', depth)}{new string(']', depth)} >>"]));
            Save($"hostile-nested-dicts-{depth}", Pdf(["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Junk {Repeat("<< /A ", depth)}1{Repeat(" >>", depth)} >>"]));
        }
        // A deep page tree: each Pages node has one child, 5,000 levels.
        var deep = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>" };
        for (var i = 0; i < 5000; i++) deep.Add($"<< /Type /Pages /Kids [{i + 3} 0 R] /Count 1 {(i > 0 ? $"/Parent {i + 1} 0 R" : "")} >>");
        deep.Add("<< /Type /Page /Parent 5001 0 R /MediaBox [0 0 595 842] >>");
        Save("hostile-deep-tree-5000", Pdf(deep));
        // Many real pages claimed by one Pages node pointing at the same page 100,000 times.
        Save("hostile-same-page-100000", Pdf(["<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{Repeat("3 0 R ", 100_000)}] /Count 100000 >>", "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>"]));
        // Content stream that never ends (no endstream).
        Save("hostile-unterminated-stream", Encoding.Latin1.GetBytes("%PDF-1.4\n1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj\n3 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R >> endobj\n4 0 obj << /Length 99999999 >> stream\n" + new string('q', 5000)));
        // Mutations of the hostile ones too.
        foreach (var file in Directory.GetFiles(folder, "hostile-*.pdf").ToList())
        {
            var bytes = File.ReadAllBytes(file);
            for (var v = 0; v < 5; v++)
            {
                var b = (byte[])bytes.Clone();
                for (var f = 0; f < 5; f++) b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
                Save($"{Path.GetFileNameWithoutExtension(file)}-flip{v}", b);
            }
        }
        return count;
    }

    private static string Repeat(string s, int n) => new StringBuilder(s.Length * n).Insert(0, s, n).ToString();

    private static string Cut(string text, string from, string to)
    {
        var a = text.IndexOf(from, StringComparison.Ordinal);
        var b = a < 0 ? -1 : text.IndexOf(to, a, StringComparison.Ordinal);
        return a < 0 || b < 0 ? text : text[..a] + text[b..];
    }

    /// <summary>Step 10, C: a 2,000-page A4 PDF and a one-page PDF of 200 x 200 inches (the largest page PDF allows).</summary>
    public static void MakeBig(string folder)
    {
        Directory.CreateDirectory(folder);
        const int pages = 2000;
        var objects = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{4 + 2 * i} 0 R"))}] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>" };
        for (var i = 0; i < pages; i++)
        {
            var text = $"BT /F1 48 Tf 100 700 Td (Page {i + 1}) Tj ET";
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {5 + 2 * i} 0 R >>");
            objects.Add($"<< /Length {text.Length} >>\nstream\n{text}\nendstream");
        }
        File.WriteAllBytes(Path.Combine(folder, "pages-2000.pdf"), Pdf(objects));
        var big = "0 0 1 rg 0 0 14400 14400 re f 1 1 1 rg 1000 1000 12400 12400 re f BT /F1 2000 Tf 1500 7000 Td (Huge page) Tj ET";
        File.WriteAllBytes(Path.Combine(folder, "huge-200in.pdf"), Pdf([
            "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Count 1 /Kids [4 0 R] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 14400 14400] /Resources << /Font << /F1 3 0 R >> >> /Contents 5 0 R >>",
            $"<< /Length {big.Length} >>\nstream\n{big}\nendstream"]));
    }

    /// <summary>A PDF with these objects (1-based) and a correct cross-reference table.</summary>
    public static byte[] Pdf(IReadOnlyList<string> objects)
    {
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(sb.Length);
            sb.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = sb.Length;
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append(CultureInfo.InvariantCulture, $"{o:D10} 00000 n \n");
        sb.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    /// <summary>
    /// Inspects every file (sorted) and writes one JSON line before ("start") and after ("done") each, flushed, so a
    /// harness can tell which file crashed or hung the process. Skips files already done (resume after a crash).
    /// </summary>
    public static async Task<int> InspectAll(string folder, string results, IPdfInspector inspector)
    {
        var done = File.Exists(results)
            ? File.ReadAllLines(results).Where(l => l.StartsWith("{\"done\"")).Select(l => l.Split('"')[3]).ToHashSet()
            : [];
        var started = File.Exists(results)
            ? File.ReadAllLines(results).Where(l => l.StartsWith("{\"start\"")).Select(l => l.Split('"')[3]).ToHashSet()
            : [];
        using var output = new StreamWriter(results, append: true) { AutoFlush = true };
        using var self = Process.GetCurrentProcess();
        foreach (var file in Directory.GetFiles(folder).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            if (done.Contains(name) || started.Contains(name)) continue; // a started-not-done file crashed or hung last time
            output.WriteLine($"{{\"start\":\"{name}\"}}");
            var timer = Stopwatch.StartNew();
            var info = await inspector.InspectAsync(file);
            self.Refresh();
            output.WriteLine($"{{\"done\":\"{name}\",\"problem\":\"{info.Problem}\",\"pages\":{info.PageCount},\"ms\":{timer.ElapsedMilliseconds},\"privateMb\":{self.PrivateMemorySize64 / 1048576},\"peakMb\":{self.PeakWorkingSet64 / 1048576}}}");
        }
        return 0;
    }

    /// <summary>Prints each listed file to Microsoft Print to PDF (files only), same start/done protocol.</summary>
    public static async Task<int> PrintAll(IReadOnlyList<string> files, string outFolder, string results)
    {
        var printer = PrintCheck.RequirePrintToPdf();
        var engine = new WindowsPrintEngine(new WindowsPrinterCatalog());
        Directory.CreateDirectory(outFolder);
        var done = File.Exists(results) ? File.ReadAllLines(results).Where(l => l.Contains("\"start\"")).Select(l => l.Split('"')[3]).ToHashSet() : [];
        using var output = new StreamWriter(results, append: true) { AutoFlush = true };
        using var self = Process.GetCurrentProcess();
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            if (done.Contains(name)) continue;
            output.WriteLine($"{{\"start\":\"{name}\"}}");
            var target = Path.Combine(outFolder, Path.GetFileNameWithoutExtension(file) + "-out.pdf");
            var timer = Stopwatch.StartNew();
            var r = await engine.PrintFileAsync(new PrintRequest(file, printer) { OutputFile = target }, null, CancellationToken.None);
            var pages = -1;
            if (r.Outcome == PrintOutcome.Sent && await PrintCheck.WaitForFileAsync(target, TimeSpan.FromSeconds(60)))
            {
                using var pdf = PdfFile.Open(target, out _);
                pages = pdf?.PageCount ?? -1;
                try { File.Delete(target); } catch (IOException) { }
            }
            self.Refresh();
            output.WriteLine($"{{\"done\":\"{name}\",\"outcome\":\"{r.Outcome}\",\"code\":\"{r.ErrorCode}\",\"sent\":{r.PagesSent},\"outPages\":{pages},\"ms\":{timer.ElapsedMilliseconds},\"privateMb\":{self.PrivateMemorySize64 / 1048576}}}");
        }
        return 0;
    }
}
