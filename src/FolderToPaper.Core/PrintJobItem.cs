using System.ComponentModel;
using System.Globalization;

namespace FolderToPaper.Core;

public enum JobStatus { Waiting, Printing, Sent, Printed, Skipped, Failed, CheckThePrinter, CannotOpen, NeedsPassword }

public static class StatusWords
{
    /// <summary>The exact words shown to the user (CLAUDE.md, Product behaviour).</summary>
    public static string For(JobStatus status) => status switch
    {
        JobStatus.Waiting => "Waiting",
        JobStatus.Printing => "Printing",
        JobStatus.Sent => "Sent",
        JobStatus.Printed => "Printed",
        JobStatus.Skipped => "Skipped",
        JobStatus.Failed => "Failed",
        JobStatus.CheckThePrinter => "Check the printer",
        JobStatus.CannotOpen => "Cannot open this file",
        JobStatus.NeedsPassword => "Needs a password",
        _ => status.ToString(),
    };

    public static bool IsProblem(JobStatus status) =>
        status is JobStatus.Failed or JobStatus.CheckThePrinter or JobStatus.CannotOpen or JobStatus.NeedsPassword;
}

/// <summary>One file in the list. Notifies changes so the screen updates (BCL only, no UI code).</summary>
public sealed class PrintJobItem : INotifyPropertyChanged
{
    private bool _isTicked = true;
    private JobStatus _status = JobStatus.Waiting;
    private PdfInfo? _info;

    private string? _errorText;

    /// <param name="size">File size in bytes when it was listed; -1 if not known.</param>
    public PrintJobItem(string path, string name, DateTime lastWriteTime, long size = -1)
    {
        Path = path;
        Name = name;
        Kind = FileKinds.Of(path) ?? FileKind.Pdf;
        LastWriteTime = lastWriteTime;
        Size = size;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Path { get; }
    public string Name { get; }

    /// <summary>PDF, picture or Office file (from the extension).</summary>
    public FileKind Kind { get; }

    private string? _detail;

    /// <summary>A short second line under the status, for example "Preparing..." while Office turns the file into a PDF.</summary>
    public string? Detail
    {
        get => _detail;
        set
        {
            if (_detail == value) return;
            _detail = value;
            Raise(nameof(Detail), nameof(AccessibleText));
        }
    }
    public DateTime LastWriteTime { get; private set; }
    public long Size { get; private set; }

    /// <summary>Plain words about the last problem with this file (no codes, no paths), or null.</summary>
    public string? ErrorText
    {
        get => _errorText;
        set
        {
            if (_errorText == value) return;
            _errorText = value;
            Raise(nameof(ErrorText));
        }
    }

    /// <summary>When the file got its final status in a run (for the report).</summary>
    public DateTime? FinishedAt { get; set; }

    /// <summary>Page counts the Windows queue showed while printing, when it showed any (information only).</summary>
    public (int? Printed, int? Total)? QueuePages { get; set; }

    private bool _printedBefore;

    /// <summary>This exact file (path, size, time) ended Printed in an earlier run.</summary>
    public bool PrintedBefore
    {
        get => _printedBefore;
        set
        {
            if (_printedBefore == value) return;
            _printedBefore = value;
            Raise(nameof(PrintedBefore), nameof(ShowPrintedBefore));
        }
    }

    /// <summary>The "Printed before" note shows only while the file is Waiting.</summary>
    public bool ShowPrintedBefore => PrintedBefore && Status == JobStatus.Waiting;

    /// <summary>The file changed on disk and was inspected again: remember its new size and time.</summary>
    public void UpdateStamp(long size, DateTime lastWriteTime)
    {
        Size = size;
        LastWriteTime = lastWriteTime;
    }

    public bool IsInspected => _info is not null;

    /// <summary>
    /// PDF: its pages. Picture: its frames (a TIFF can have several). Office file: not known until Office has turned it
    /// into a PDF while printing (null until then).
    /// </summary>
    public int? Pages => _info is { IsOk: true } && !PagesUnknown ? _info.PageCount : null;

    /// <summary>An Office file whose pages are not known yet ("?" in the list).</summary>
    public bool PagesUnknown => Kind == FileKind.Office && _info is { IsOk: true, PageSizes.Count: 0 };

    /// <summary>Page sizes for the paper check before printing. Pictures have none: they print on the printer's own paper.</summary>
    public IReadOnlyList<PageSize> PageSizes => Kind == FileKind.Picture ? [] : _info?.PageSizes ?? [];

    /// <summary>The different paper names used by this file's pages (worked out once).</summary>
    public IReadOnlyList<string> PaperLabels { get; private set; } = [];
    public string PagesText => PagesUnknown ? "?" : Pages?.ToString("N0", CultureInfo.CurrentCulture) ?? (IsInspected ? "-" : "");
    public string Paper => _info is not { IsOk: true } ? (IsInspected ? "-" : "")
        : Kind == FileKind.Picture ? "Picture"
        : PagesUnknown ? "Set when printing"
        : Kind == FileKind.Office && PaperNames.DescribeFile(_info.PageSizes) is var office && office.EndsWith(" mm", StringComparison.Ordinal)
            ? office + " (fits the paper)" // PowerPoint slides: fitted onto the printer's paper when printing
        : PaperNames.DescribeFile(_info.PageSizes);
    public PdfProblem Problem => _info?.Problem ?? PdfProblem.None;

    public JobStatus Status
    {
        get => _status;
        set
        {
            if (_status == value) return;
            _status = value;
            Raise(nameof(Status), nameof(StatusText), nameof(IsProblem), nameof(AccessibleText), nameof(ShowPrintedBefore));
        }
    }

    public string StatusText => StatusWords.For(Status);
    public bool IsProblem => StatusWords.IsProblem(Status);

    /// <summary>Files that cannot be opened, and cloud files not on this PC, can never be ticked.</summary>
    public bool CanTick => !NotOnThisPc && Status is not (JobStatus.CannotOpen or JobStatus.NeedsPassword);

    /// <summary>A OneDrive file whose content is not on this PC: never read (that would download it), left out.</summary>
    public bool NotOnThisPc { get; private set; }

    public void MarkNotOnThisPc()
    {
        NotOnThisPc = true;
        _isTicked = false;
        Status = JobStatus.Skipped;
        Detail = CloudFiles.NotOnThisPcText;
        ErrorText = CloudFiles.NotOnThisPcText + ". Open it once in OneDrive or choose \"Always keep on this device\", then choose the folder again.";
        Raise(nameof(CanTick), nameof(IsTicked));
    }

    public bool IsTicked
    {
        get => _isTicked && CanTick;
        set
        {
            var wanted = value && CanTick;
            if (_isTicked == wanted) return;
            _isTicked = wanted;
            Raise(nameof(IsTicked));
        }
    }

    /// <summary>What a screen reader says for the row.</summary>
    public string AccessibleText =>
        $"{Name}, {(Pages is { } p ? $"{p} {(p == 1 ? "page" : "pages")}" : PagesUnknown ? "pages known when printing" : "pages not known")}, " +
        $"{(Paper is "" or "-" ? "paper not known" : Paper)}, {StatusText}" + (Detail is { } d ? $", {d}" : "");

    /// <summary>Applies the inspection result. Damaged and password files become unticked and cannot be ticked.</summary>
    public void Apply(PdfInfo info)
    {
        _info = info;
        PaperLabels = Kind == FileKind.Picture ? [] : info.PageSizes.Select(PaperNames.Describe).Distinct().ToList();
        Status = info.Problem switch
        {
            PdfProblem.None => JobStatus.Waiting,
            PdfProblem.NeedsPassword => JobStatus.NeedsPassword,
            _ => JobStatus.CannotOpen,
        };
        if (info.Problem == PdfProblem.TimedOut)
            ErrorText = "This file took too long to open, so it cannot be printed. It may be damaged.";
        if (Kind == FileKind.Picture && info.Problem == PdfProblem.TooLarge)
            ErrorText = PrintMessages.For(PrintErrorCode.PictureTooLarge);
        if (!CanTick)
            _isTicked = false;
        Raise(nameof(Pages), nameof(PagesText), nameof(PagesUnknown), nameof(Paper), nameof(PageSizes), nameof(IsInspected),
            nameof(CanTick), nameof(IsTicked), nameof(AccessibleText));
    }

    private void Raise(params string[] names)
    {
        foreach (var n in names)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }
}

public enum SortOrder { Name, Date }

/// <param name="UnknownPages">Ticked Office files: their pages are known only when printing.</param>
public sealed record JobTotals(int Files, int Ticked, int PagesTicked, int PaperSizes, int Problems, int UnknownPages = 0)
{
    /// <summary>For example "500 files, 4,213 pages to print (ticked files only), 3 paper sizes, 2 problems".</summary>
    public string Describe()
    {
        var c = CultureInfo.CurrentCulture;
        string Count(int n, string one, string many) => $"{n.ToString("N0", c)} {(n == 1 ? one : many)}";
        var parts = new List<string>
        {
            Count(Files, "file", "files"),
            $"{Count(PagesTicked, "page", "pages")} to print (ticked files only)",
            Count(PaperSizes, "paper size", "paper sizes"),
            Count(Problems, "problem", "problems"),
        };
        if (UnknownPages > 0)
            parts.Add($"{Count(UnknownPages, "Office file", "Office files")}: pages known when printing");
        return string.Join(", ", parts);
    }
}

/// <summary>List rules that do not need a screen: totals, select all/none, sorting.</summary>
public static class JobList
{
    public static JobTotals Totals(IEnumerable<PrintJobItem> items)
    {
        int files = 0, ticked = 0, pages = 0, problems = 0, unknown = 0;
        var papers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            files++;
            if (item.IsProblem) problems++;
            foreach (var label in item.PaperLabels)
                papers.Add(label);
            if (!item.IsTicked) continue;
            ticked++;
            pages += item.Pages ?? 0;
            if (item.PagesUnknown) unknown++;
        }
        return new JobTotals(files, ticked, pages, papers.Count, problems, unknown);
    }

    public static void SelectAll(IEnumerable<PrintJobItem> items)
    {
        foreach (var item in items) item.IsTicked = true; // files that cannot be ticked stay unticked
    }

    public static void SelectNone(IEnumerable<PrintJobItem> items)
    {
        foreach (var item in items) item.IsTicked = false;
    }

    /// <summary>Name: natural order. Date: oldest first, then by name.</summary>
    public static List<PrintJobItem> Sort(IEnumerable<PrintJobItem> items, SortOrder order) => order switch
    {
        SortOrder.Date => items.OrderBy(i => i.LastWriteTime).ThenBy(i => i.Name, NaturalComparer.Instance).ToList(),
        _ => items.OrderBy(i => i.Name, NaturalComparer.Instance).ToList(),
    };
}
