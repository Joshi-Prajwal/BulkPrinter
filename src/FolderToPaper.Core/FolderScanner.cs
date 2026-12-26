namespace FolderToPaper.Core;

/// <summary>Size -1 means not known. NotOnThisPc: a OneDrive (cloud) file whose content is not on this PC.</summary>
public sealed record FoundFile(string Path, string RelativeName, DateTime LastWriteTime, long Size = -1, bool NotOnThisPc = false);

/// <summary>
/// Cloud files (OneDrive "online-only"): reading their content makes Windows download them, so the scan never reads
/// them. Windows marks them with "recall on data access" (or the older "recall on open" / "offline").
/// </summary>
public static class CloudFiles
{
    public const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    public const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

    public const string NotOnThisPcText = "Not on this PC yet (OneDrive)";

    public static bool IsNotOnThisPc(FileAttributes attributes) =>
        (attributes & (RecallOnDataAccess | RecallOnOpen | FileAttributes.Offline)) != 0;
}

/// <summary>RootUnreadable: the chosen folder itself could not be opened (missing, or no permission).</summary>
public sealed record ScanResult(IReadOnlyList<FoundFile> Files, int UnreadableFolders, bool RootUnreadable = false);

/// <summary>
/// Finds the files to print in a folder: PDFs always, pictures and Office files when <see cref="FileTypes"/> says so. Skips hidden and system files and folders, names starting with "~$",
/// and never follows folder links or junctions (so it cannot loop). Folders it may not read are counted.
/// </summary>
public static class FolderScanner
{
    public static ScanResult Find(string folder, bool includeSubfolders, CancellationToken ct = default, FileTypes? types = null)
    {
        types ??= FileTypes.PdfOnly;
        var files = new List<FoundFile>();
        var unreadable = 0;
        var rootUnreadable = false;
        var root = Path.GetFullPath(folder);
        var pending = new Stack<string>();
        pending.Push(root);

        // AttributesToSkip = 0: we decide ourselves (the default would also hide files we want to count).
        var options = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0, RecurseSubdirectories = false };

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var current = pending.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(current).EnumerateFileSystemInfos("*", options).ToList();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                unreadable++;
                rootUnreadable |= current == root;
                continue;
            }

            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                FileAttributes attributes;
                try
                {
                    attributes = entry.Attributes;
                }
                catch (IOException)
                {
                    continue;
                }
                if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                    continue;

                if (entry is DirectoryInfo dir)
                {
                    // LinkTarget is set for symbolic links and junctions, but not for OneDrive cloud folders.
                    if (includeSubfolders && dir.LinkTarget is null)
                        pending.Push(dir.FullName);
                }
                else if (FileKinds.Includes(types, entry.Name)
                         && !entry.Name.StartsWith("~$", StringComparison.Ordinal))
                {
                    files.Add(new FoundFile(entry.FullName, Path.GetRelativePath(root, entry.FullName), entry.LastWriteTime,
                        entry is FileInfo info ? info.Length : -1, CloudFiles.IsNotOnThisPc(attributes)));
                }
            }
        }
        return new ScanResult(files, unreadable, rootUnreadable);
    }
}

/// <summary>Natural order, as people expect: "file 2" before "file 10", ignoring case.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var si = i; while (i < x.Length && char.IsAsciiDigit(x[i])) i++;
                var sj = j; while (j < y.Length && char.IsAsciiDigit(y[j])) j++;
                var a = x.AsSpan(si, i - si).TrimStart('0');
                var b = y.AsSpan(sj, j - sj).TrimStart('0');
                if (a.Length != b.Length) return a.Length.CompareTo(b.Length);
                var c = a.SequenceCompareTo(b);
                if (c != 0) return c;
                var zeros = (i - si).CompareTo(j - sj); // "007" after "7"
                if (zeros != 0) return zeros;
            }
            else
            {
                var si = i; while (i < x.Length && !char.IsAsciiDigit(x[i])) i++;
                var sj = j; while (j < y.Length && !char.IsAsciiDigit(y[j])) j++;
                var c = CompareText(x[si..i], y[sj..j]);
                if (c != 0) return c;
            }
        }
        var rest = (x.Length - i).CompareTo(y.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(x, y);
    }

    private static int CompareText(string a, string b) => string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);
}
