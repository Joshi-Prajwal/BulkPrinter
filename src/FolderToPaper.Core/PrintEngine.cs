namespace FolderToPaper.Core;

public enum PaperMode { MatchEachFile, Fixed }

/// <summary>
/// PDF pages: FitToPrintableArea only ever shrinks a page, never enlarges it. Pictures ("Fit to page"): fitted inside the
/// printable area and centred, small pictures enlarged too; ActualSize uses the picture's DPI and shrinks only if cut off.
/// </summary>
public enum ScalingMode { FitToPrintableArea, ActualSize }

public enum MissingPaperAction { Fail, FitToDefaultPaper }

public enum RenderMode { DirectToPrinter, Bitmap300 }

/// <summary>Driver: ask the driver for N copies. Repeat: send the pages N times in one job (collated).
/// Auto: Driver when the driver says it can make that many copies, otherwise Repeat.</summary>
public enum CopiesMode { Auto, Driver, Repeat }

public enum PrintOutcome { NotSent, Sent, Unknown }

public enum PrintErrorCode
{
    None, PrinterNotFound, PrinterUnavailable, PaperNotAvailable, CannotOpenFile, NeedsPassword,
    RenderFailed, InvalidOptions, Cancelled, Unknown,

    /// <summary>Another program has the file locked. Nothing was sent, so the runner may try again.</summary>
    FileBusy,

    /// <summary>The file is no longer where it was when the folder was checked (set by the job runner).</summary>
    FileMissing,

    /// <summary>A picture over about 250 megapixels (refused before decoding).</summary>
    PictureTooLarge,

    /// <summary>Office files (set by the job runner while turning the file into a PDF).</summary>
    OfficeCannotOpen, OfficeTimedOut, OfficeFailed, NoOffice,

    /// <summary>The temporary folder (%TEMP%\FolderToPaper) cannot be written (step 10).</summary>
    TempNotWritable,
}

public sealed record PrintRequest(string FilePath, string PrinterName)
{
    public int Copies { get; init; } = 1;
    public bool Collate { get; init; } = true;
    public DuplexMode Duplex { get; init; } = DuplexMode.None;
    public ColourMode Colour { get; init; } = ColourMode.Colour;
    public PaperMode PaperMode { get; init; } = PaperMode.MatchEachFile;
    public string? FixedPaperName { get; init; }
    public ScalingMode Scaling { get; init; } = ScalingMode.FitToPrintableArea;
    public MissingPaperAction WhenPaperMissing { get; init; } = MissingPaperAction.Fail;
    public RenderMode Render { get; init; } = RenderMode.DirectToPrinter;
    public CopiesMode CopiesMode { get; init; } = CopiesMode.Auto;

    /// <summary>Tests only: print to this file (Microsoft Print to PDF) instead of paper.</summary>
    public string? OutputFile { get; init; }

    /// <summary>
    /// The name in the Windows print queue. Null: the file's own name. An Office file prints from a temporary PDF,
    /// so the runner passes the original name ("report.docx").
    /// </summary>
    public string? DocumentName { get; init; }
}

public sealed record PrintProgress(int PagesSent, int TotalPages);

public sealed record PrintFileResult
{
    public PrintOutcome Outcome { get; init; }
    public PrintErrorCode ErrorCode { get; init; }

    /// <summary>Plain words for the user, or null when everything went well.</summary>
    public string? Message { get; init; }

    public int PagesSent { get; init; }
    public int ScaledPages { get; init; }
    public int PaperChanges { get; init; }
    public int Jobs { get; init; }
    public string DocumentName { get; init; } = "";
    public DateTime? SubmittedAtUtc { get; init; }
    public TimeSpan Elapsed { get; init; }
    public TimeSpan RenderTime { get; init; }

    /// <summary>Options the printer could not do and that were changed, in plain words.</summary>
    public IReadOnlyList<string> Adjustments { get; init; } = [];

    public static PrintFileResult NotSent(PrintErrorCode code, string documentName) => new()
    {
        Outcome = PrintOutcome.NotSent,
        ErrorCode = code,
        Message = PrintMessages.For(code),
        DocumentName = documentName,
    };
}

public interface IPrintEngine
{
    /// <summary>Prints one file. Never throws; every problem comes back in the result.</summary>
    Task<PrintFileResult> PrintFileAsync(PrintRequest request, IProgress<PrintProgress>? progress, CancellationToken ct);
}

public static class PrintMessages
{
    public static string? For(PrintErrorCode code, string? paperName = null) => code switch
    {
        PrintErrorCode.None => null,
        PrintErrorCode.PrinterNotFound => "This printer could not be found. Check that it is still installed in Windows, then choose it again.",
        PrintErrorCode.PrinterUnavailable => "The printer is not responding. Check that it is on and has paper, then try again.",
        PrintErrorCode.PaperNotAvailable => paperName is null
            ? "This printer does not have the paper this file needs."
            : $"This printer does not have {paperName} paper.",
        PrintErrorCode.CannotOpenFile => "This file cannot be opened. It may be damaged or no longer in the folder.",
        PrintErrorCode.NeedsPassword => "This file needs a password, so it cannot be printed.",
        PrintErrorCode.RenderFailed => "A page of this file could not be prepared for printing. Check the printer for what came out.",
        PrintErrorCode.InvalidOptions => "The print settings are not valid. Check the number of copies.",
        PrintErrorCode.Cancelled => "Printing was stopped.",
        PrintErrorCode.FileBusy => "This file is open in another program. Close it there, then print it again.",
        PrintErrorCode.FileMissing => "This file was moved or deleted.",
        PrintErrorCode.PictureTooLarge => "This picture is too large to print.",
        PrintErrorCode.OfficeCannotOpen => "Office could not open this file. Open it in Office yourself to check it.",
        PrintErrorCode.OfficeTimedOut => "Office took too long to prepare this file, so it was not printed. Try printing it again.",
        PrintErrorCode.OfficeFailed => "Office could not prepare this file for printing. Open it in Office yourself to check it.",
        PrintErrorCode.NoOffice => "This file needs Microsoft Office, which was not found on this PC.",
        PrintErrorCode.TempNotWritable => "FolderToPaper could not make a temporary copy of this file. Check that the computer has free disk space, then print it again.",
        _ => "Something went wrong while printing. Check the printer to see what came out.",
    };

    /// <summary>Outcome is Unknown: never retry by itself, tell the user to look.</summary>
    public const string CheckPrinter = "We are not sure whether this file printed. Check the printer before printing it again.";
}
