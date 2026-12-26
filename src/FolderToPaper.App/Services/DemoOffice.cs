using System.IO;
using System.Text;
using FolderToPaper.Core;

namespace FolderToPaper.App.Services;

/// <summary>
/// Demo and test mode only (FOLDERTOPAPER_FAKE_OFFICE=present): pretends to be Microsoft Office, so the Office part of the
/// screen can be tried and photographed on a PC without Office, and nothing of the user's Office is touched.
/// "Converting" writes a small PDF of plain A4 pages ("-3p" in the name: 3 pages; otherwise 2). A name with "password"
/// needs a password, "broken" cannot be opened, "slow" takes 60 seconds. FOLDERTOPAPER_FAKE_OFFICE_OPEN=Word (or Excel,
/// PowerPoint) pretends that program is open, to show the "Close Word" message.
/// </summary>
public sealed class DemoOfficeConverter(FileLogger log) : IOfficeConverter
{
    public TimeSpan Delay { get; init; } = TimeSpan.FromSeconds(1.5);

    public bool IsInstalled => true;

    public IReadOnlyList<OfficeApp> OpenByUser() =>
        Enum.TryParse<OfficeApp>(Environment.GetEnvironmentVariable("FOLDERTOPAPER_FAKE_OFFICE_OPEN"), ignoreCase: true, out var app) ? [app] : [];

    public async Task<ConvertResult> ConvertAsync(string sourcePath, string targetPdf, CancellationToken ct)
    {
        var name = Path.GetFileName(sourcePath);
        var app = FileKinds.AppFor(sourcePath);
        if (OpenByUser().Contains(app ?? OfficeApp.Word))
            return new ConvertResult(ConvertOutcome.OfficeOpen, app);
        try
        {
            var delay = name.Contains("slow", StringComparison.OrdinalIgnoreCase) ? TimeSpan.FromSeconds(60) : Delay;
            await Task.Delay(delay, ct);
        }
        catch (OperationCanceledException)
        {
            return new ConvertResult(ConvertOutcome.Cancelled, app);
        }
        if (name.Contains("password", StringComparison.OrdinalIgnoreCase))
            return new ConvertResult(ConvertOutcome.NeedsPassword, app);
        if (name.Contains("broken", StringComparison.OrdinalIgnoreCase))
            return new ConvertResult(ConvertOutcome.CannotOpen, app);
        var pages = System.Text.RegularExpressions.Regex.Match(name, @"-(\d+)p\b") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 2;
        try
        {
            File.WriteAllBytes(targetPdf, SimplePdf(Path.GetFileNameWithoutExtension(name), Math.Clamp(pages, 1, 50)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error("The demo converter could not write its PDF.", ex);
            return new ConvertResult(ConvertOutcome.Failed, app);
        }
        return ConvertResult.Converted;
    }

    public void EndSession() { }

    /// <summary>A small valid PDF: A4 pages with one line of text each ("Office demo, page 1 of 3").</summary>
    public static byte[] SimplePdf(string title, int pages)
    {
        var safe = new string(title.Select(c => c is >= ' ' and <= '~' && c is not ('(' or ')' or '\\') ? c : '_').ToArray());
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [" + string.Join(" ", Enumerable.Range(0, pages).Select(p => $"{4 + p * 2} 0 R")) + $"] /Count {pages} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        for (var p = 0; p < pages; p++)
        {
            var text = $"BT /F1 28 Tf 72 740 Td ({safe}) Tj 0 -48 Td (Office demo, page {p + 1} of {pages}) Tj ET";
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {5 + p * 2} 0 R >>");
            objects.Add($"<< /Length {text.Length} >>\nstream\n{text}\nendstream");
        }
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets)
            pdf.Append($"{o:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
