namespace FolderToPaper.Core;

/// <summary>
/// File names for Microsoft Print to PDF: each file is saved as "&lt;original name&gt;.pdf" in the chosen folder and never
/// overwrites anything: "invoice.pdf", then "invoice (2).pdf", "invoice (3).pdf" and so on.
/// </summary>
public sealed class PdfOutputNames
{
    public const string DefaultFolderName = "FolderToPaper PDFs";

    private readonly string _folder;
    private readonly Func<string, bool> _exists;
    private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public PdfOutputNames(string folder, Func<string, bool>? exists = null)
    {
        _folder = folder;
        _exists = exists ?? (p => File.Exists(p) || Directory.Exists(p));
    }

    /// <summary>Documents\FolderToPaper PDFs.</summary>
    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), DefaultFolderName);

    /// <summary>The next free name for this file. Names handed out in this run are never given twice.</summary>
    public string For(string originalPath)
    {
        var stem = SafePath.SafeStem(Path.GetFileNameWithoutExtension(originalPath)); // never an output named like a device
        if (string.IsNullOrWhiteSpace(stem))
            stem = "document";
        lock (_gate)
        {
            for (var n = 1; ; n++)
            {
                var name = n == 1 ? $"{stem}.pdf" : $"{stem} ({n}).pdf";
                var path = Path.Combine(_folder, name);
                if (_used.Contains(path) || _exists(path))
                    continue;
                _used.Add(path);
                return path;
            }
        }
    }
}
