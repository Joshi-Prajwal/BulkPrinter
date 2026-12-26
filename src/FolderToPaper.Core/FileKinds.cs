namespace FolderToPaper.Core;

/// <summary>What kind of file a list row is, from its extension. PDF is always printed; the others only when ticked.</summary>
public enum FileKind { Pdf, Picture, Office }

public enum OfficeApp { Word, Excel, PowerPoint }

/// <summary>Which kinds of file the folder scan lists besides PDF (the two tick boxes in step 1).</summary>
public sealed record FileTypes(bool Pictures, bool Office)
{
    public static readonly FileTypes PdfOnly = new(false, false);
}

public static class FileKinds
{
    /// <summary>Pictures FolderToPaper prints itself. HEIC, WebP and camera RAW files are not listed.</summary>
    public static readonly IReadOnlyList<string> PictureExtensions = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff"];

    /// <summary>Files that are turned into a PDF by the user's own Microsoft Office first.</summary>
    public static readonly IReadOnlyList<string> OfficeExtensions = [".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx"];

    /// <summary>Null for a file type FolderToPaper does not print.</summary>
    public static FileKind? Of(string path)
    {
        var ext = SafeExtension(path);
        if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return FileKind.Pdf;
        if (PictureExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) return FileKind.Picture;
        if (OfficeExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) return FileKind.Office;
        return null;
    }

    /// <summary>True when the scan should list this file name with these tick boxes.</summary>
    public static bool Includes(FileTypes types, string name) => Of(name) switch
    {
        FileKind.Pdf => true,
        FileKind.Picture => types.Pictures,
        FileKind.Office => types.Office,
        _ => false,
    };

    public static OfficeApp? AppFor(string path) => SafeExtension(path).ToLowerInvariant() switch
    {
        ".doc" or ".docx" => OfficeApp.Word,
        ".xls" or ".xlsx" => OfficeApp.Excel,
        ".ppt" or ".pptx" => OfficeApp.PowerPoint,
        _ => null,
    };

    /// <summary>The word in the report's Type column.</summary>
    public static string Word(FileKind kind) => kind switch
    {
        FileKind.Picture => "Picture",
        FileKind.Office => "Office",
        _ => "PDF",
    };

    public static string Name(OfficeApp app) => app.ToString();

    /// <summary>"Word", "Word and Excel", "Word, Excel and PowerPoint".</summary>
    public static string Names(IReadOnlyList<OfficeApp> apps)
    {
        var names = apps.Distinct().OrderBy(a => a).Select(Name).ToList();
        return names.Count switch
        {
            0 => "",
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
    }

    /// <summary>"PDF files", "PDF files or pictures", "PDF files, pictures or Office files" (for plain messages).</summary>
    public static string Describe(FileTypes types) => (types.Pictures, types.Office) switch
    {
        (false, false) => "PDF files",
        (true, false) => "PDF files or pictures",
        (false, true) => "PDF files or Office files",
        _ => "PDF files, pictures or Office files",
    };

    private static string SafeExtension(string path)
    {
        try { return Path.GetExtension(path); }
        catch (ArgumentException) { return ""; }
    }
}
