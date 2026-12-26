using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace FolderToPaper.Core;

/// <summary>One file in a run report.</summary>
public sealed record ReportRow(int Number, string Name, string Folder, int? Pages, string Paper, JobStatus Status, string? Reason,
    DateTime? Time, int? QueuePagesPrinted, int? QueueTotalPages, FileKind Kind = FileKind.Pdf)
{
    /// <summary>PDF, Picture or Office (the Type column).</summary>
    public string Type => FileKinds.Word(Kind);
}

/// <summary>Everything a run report shows (built from the plan after the run).</summary>
public sealed record RunReportData(
    DateTime Started, DateTime Ended, string Printer, string? SavedSetting, RunSettings Settings, RunEnd End, IReadOnlyList<ReportRow> Rows)
{
    public int Printed => Rows.Count(r => r.Status == JobStatus.Printed);
    public int Sent => Rows.Count(r => r.Status == JobStatus.Sent);
    public int Failed => Rows.Count(r => r.Status is JobStatus.Failed or JobStatus.CannotOpen or JobStatus.NeedsPassword);
    public int NeedsChecking => Rows.Count(r => r.Status == JobStatus.CheckThePrinter);
    public int NotPrinted => Rows.Count(r => r.Status is JobStatus.Waiting or JobStatus.Printing or JobStatus.Skipped);
    public int Pages => Rows.Where(r => r.Status is JobStatus.Printed or JobStatus.Sent).Sum(r => r.Pages ?? 0);
    public bool HasQueuePages => Rows.Any(r => r.QueuePagesPrinted is not null || r.QueueTotalPages is not null);

    /// <summary>Files carried over from an interrupted earlier part come first (they were printed first), then this run in its order.</summary>
    public static RunReportData From(RunPlan plan, RunSummary summary)
    {
        var rows = new List<ReportRow>();
        foreach (var item in plan.CarriedOver.Concat(plan.Items))
        {
            string folder;
            try { folder = Path.GetDirectoryName(item.Path) ?? ""; }
            catch (ArgumentException) { folder = ""; }
            var problem = StatusWords.IsProblem(item.Status) ? item.ErrorText : null;
            rows.Add(new ReportRow(rows.Count + 1, item.Name, folder, item.Pages, item.Paper, item.Status, problem,
                item.FinishedAt, item.QueuePages?.Printed, item.QueuePages?.Total, item.Kind));
        }
        return new RunReportData(summary.StartedUtc.ToLocalTime(), summary.EndedUtc.ToLocalTime(), summary.Printer, summary.SavedSetting,
            plan.Settings, summary.End, rows);
    }
}

/// <summary>
/// Writes the run report as an HTML file and a CSV file with the same name in the reports folder:
/// "yyyy-MM-dd HH-mm Printer.html/.csv", never overwriting (" (2)"). Never throws: null when it could not be written.
/// </summary>
public static class RunReportWriter
{
    public const string FolderName = "FolderToPaper Reports";

    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), FolderName);

    /// <summary>Returns the HTML path, or null (logged) when the report could not be written.</summary>
    public static string? Write(RunReportData data, string folder, FileLogger? log = null)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            Directory.CreateDirectory(folder);
            var stem = $"{data.Started.ToString("yyyy-MM-dd HH-mm", CultureInfo.InvariantCulture)} {SafeFileName(data.Printer)}";
            string html, csv;
            for (var n = 1; ; n++)
            {
                var name = n == 1 ? stem : $"{stem} ({n})";
                html = Path.Combine(folder, name + ".html");
                csv = Path.Combine(folder, name + ".csv");
                if (!File.Exists(html) && !File.Exists(csv)) break;
            }
            // CreateNew: never overwrite, even if another run picked the same name at the same moment.
            using (var stream = new FileStream(csv, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)))
                writer.Write(Csv(data));
            using (var stream = new FileStream(html, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(Html(data));
            log?.Info($"Run report written ({data.Rows.Count} rows) in {timer.ElapsedMilliseconds} ms.");
            return html;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or System.Security.SecurityException)
        {
            log?.Error("Could not write the run report.", ex);
            return null;
        }
    }

    /// <summary>A printer name safe for a file name: invalid characters become "_", no trailing dots or spaces, at most 60 characters.</summary>
    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var text = new string((name ?? "").Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        if (text.Length > 60) text = text[..60].TrimEnd('.', ' ');
        if (text.Length == 0) text = "printer";
        var upper = text.ToUpperInvariant();
        if (upper is "CON" or "PRN" or "AUX" or "NUL" || (upper.Length == 4 && (upper.StartsWith("COM") || upper.StartsWith("LPT")) && char.IsDigit(upper[3])))
            text = "_" + text;
        return text;
    }

    public static string SidesText(DuplexMode d) => d switch
    {
        DuplexMode.LongEdge => "Both sides, flip on long edge",
        DuplexMode.ShortEdge => "Both sides, flip on short edge",
        _ => "One side",
    };

    private static IEnumerable<(string Label, string Value)> Facts(RunReportData d)
    {
        var took = d.Ended - d.Started;
        yield return ("Started", d.Started.ToString("d MMM yyyy HH:mm", En));
        yield return ("Took", took.TotalMinutes < 1 ? $"{Math.Max(0, (int)took.TotalSeconds)} seconds" :
            took.TotalHours < 1 ? $"{(int)took.TotalMinutes} minutes {took.Seconds} seconds" : $"{(int)took.TotalHours} hours {took.Minutes} minutes");
        yield return ("Printer", d.Printer);
        yield return ("Saved settings", d.SavedSetting ?? "None");
        yield return ("Copies", d.Settings.Copies.ToString(CultureInfo.InvariantCulture));
        yield return ("Sides", SidesText(d.Settings.Duplex));
        yield return ("Colour", d.Settings.Colour == ColourMode.Colour ? "Colour" : "Black and white");
        yield return ("Paper", d.Settings.PaperMode == PaperMode.Fixed && d.Settings.FixedPaperName is { } p ? p : "Match each file");
        yield return ("Page fit", d.Settings.Scaling == ScalingMode.ActualSize ? "Actual size" : "Fit to page");
        yield return ("Result", d.End switch { RunEnd.Completed => "Finished", RunEnd.Stopped => "Stopped", _ => "Interrupted" });
        yield return ("Printed", N(d.Printed));
        yield return ("Sent (not confirmed)", N(d.Sent));
        yield return ("Failed", N(d.Failed));
        yield return ("Needs checking", N(d.NeedsChecking));
        yield return ("Not printed", N(d.NotPrinted));
        yield return ("Pages", N(d.Pages));
    }

    private static string N(int n) => n.ToString("N0", En);

    // ----------------------------------------------------------------- CSV

    /// <summary>
    /// UTF-8 with BOM (the writer adds it), comma separated, fields quoted when needed ("" inside). A text cell that starts
    /// with = + - @, a tab or a carriage return gets a leading apostrophe so a spreadsheet never runs it as a formula.
    /// </summary>
    public static string Csv(RunReportData d)
    {
        var sb = new StringBuilder();
        foreach (var (label, value) in Facts(d))
            Line(sb, label, value);
        sb.Append("\r\n");
        var header = new List<string> { "Number", "File name", "Type", "Folder", "Pages", "Paper", "Status", "Problem", "Time" };
        if (d.HasQueuePages) header.AddRange(["Pages printed (queue)", "Total pages (queue)"]);
        Line(sb, [.. header]);
        foreach (var r in d.Rows)
        {
            var cells = new List<string>
            {
                r.Number.ToString(CultureInfo.InvariantCulture), r.Name, r.Type, r.Folder,
                r.Pages?.ToString(CultureInfo.InvariantCulture) ?? "", r.Paper, StatusWords.For(r.Status), r.Reason ?? "",
                r.Time?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "",
            };
            if (d.HasQueuePages)
                cells.AddRange([r.QueuePagesPrinted?.ToString(CultureInfo.InvariantCulture) ?? "", r.QueueTotalPages?.ToString(CultureInfo.InvariantCulture) ?? ""]);
            Line(sb, [.. cells]);
        }
        return sb.ToString();
    }

    private static void Line(StringBuilder sb, params string[] cells)
    {
        for (var i = 0; i < cells.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(CsvCell(cells[i]));
        }
        sb.Append("\r\n");
    }

    public static string CsvCell(string value)
    {
        var v = value ?? "";
        if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            v = "'" + v; // formula injection: shown as text in Excel
        return v.IndexOfAny([',', '"', '\r', '\n']) >= 0 || v.StartsWith(' ') || v.EndsWith(' ')
            ? "\"" + v.Replace("\"", "\"\"") + "\""
            : v;
    }

    // ----------------------------------------------------------------- HTML

    /// <summary>Escapes the five HTML special characters; every other letter (accents, Japanese, ...) stays readable as it is.</summary>
    public static string E(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length + 16);
        foreach (var c in text)
        {
            sb.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                (char)39 => "&#39;",
                _ when char.IsControl(c) && c is not ((char)9 or (char)10 or (char)13) => " ",
                _ => c.ToString(),
            });
        }
        return sb.ToString();
    }

    private static string Symbol(JobStatus s) => s switch
    {
        JobStatus.Printed => "&#10004;",        // check mark
        JobStatus.Sent => "&#8594;",            // arrow
        JobStatus.Waiting or JobStatus.Printing => "&#9675;", // circle
        JobStatus.Skipped => "&#8211;",         // dash
        JobStatus.CheckThePrinter => "&#9888;", // warning sign
        _ => "&#10006;",                        // cross
    };

    /// <summary>One self-contained page: no scripts, no external links or fonts, everything escaped.</summary>
    public static string Html(RunReportData d)
    {
        var title = $"FolderToPaper report, {d.Started.ToString("d MMM yyyy HH:mm", En)}, {d.Printer}";
        var sb = new StringBuilder(64 * 1024 + d.Rows.Count * 300);
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n");
        sb.Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">\n");
        sb.Append("<title>").Append(E(title)).Append("</title>\n<style>\n");
        sb.Append("body{font-family:'Segoe UI',Arial,sans-serif;font-size:16px;color:#0F1B2D;background:#FFFFFF;margin:24px;}\n");
        sb.Append("h1{font-size:24px;margin:0 0 16px 0;}h2{font-size:18px;margin:24px 0 8px 0;}\n");
        sb.Append("table{border-collapse:collapse;width:100%;}th,td{border:1px solid #C9D6E8;padding:6px 8px;text-align:left;vertical-align:top;}\n");
        sb.Append("th{background:#F4F8FE;}td.n{text-align:right;}table.facts{width:auto;}table.facts th{width:14em;}\n");
        sb.Append(".problem{color:#B3261E;font-weight:600;}.check{color:#8A5A00;font-weight:600;}.note{color:#44546A;}\n");
        sb.Append("@media print{body{margin:0;}th{background:#EEEEEE;}tr{page-break-inside:avoid;}}\n</style>\n</head>\n<body>\n");
        sb.Append("<h1>").Append(E(title)).Append("</h1>\n<table class=\"facts\">\n");
        foreach (var (label, value) in Facts(d))
            sb.Append("<tr><th>").Append(E(label)).Append("</th><td>").Append(E(value)).Append("</td></tr>\n");
        sb.Append("</table>\n<p class=\"note\">").Append(E("Printed means: " + StatusHelp.PrintedMeaning)).Append("</p>\n");
        sb.Append("<h2>Files</h2>\n<table>\n<tr><th>Number</th><th>File name</th><th>Type</th><th>Folder</th><th>Pages</th><th>Paper</th><th>Status</th><th>Problem</th><th>Time</th>");
        if (d.HasQueuePages) sb.Append("<th>Pages printed (queue)</th><th>Total pages (queue)</th>");
        sb.Append("</tr>\n");
        foreach (var r in d.Rows)
        {
            var cls = r.Status == JobStatus.CheckThePrinter ? " class=\"check\"" : StatusWords.IsProblem(r.Status) ? " class=\"problem\"" : "";
            sb.Append("<tr><td class=\"n\">").Append(r.Number.ToString(CultureInfo.InvariantCulture))
              .Append("</td><td>").Append(E(r.Name))
              .Append("</td><td>").Append(E(r.Type))
              .Append("</td><td>").Append(E(r.Folder))
              .Append("</td><td class=\"n\">").Append(r.Pages?.ToString(CultureInfo.InvariantCulture) ?? "")
              .Append("</td><td>").Append(E(r.Paper))
              .Append("</td><td").Append(cls).Append('>').Append(Symbol(r.Status)).Append(' ').Append(E(StatusWords.For(r.Status)))
              .Append("</td><td>").Append(E(r.Reason))
              .Append("</td><td>").Append(r.Time?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "").Append("</td>");
            if (d.HasQueuePages)
                sb.Append("<td class=\"n\">").Append(r.QueuePagesPrinted?.ToString(CultureInfo.InvariantCulture) ?? "")
                  .Append("</td><td class=\"n\">").Append(r.QueueTotalPages?.ToString(CultureInfo.InvariantCulture) ?? "").Append("</td>");
            sb.Append("</tr>\n");
        }
        sb.Append("</table>\n</body>\n</html>\n");
        return sb.ToString();
    }
}
