namespace FolderToPaper.Core;

/// <summary>
/// Step 10 path safety. On Windows 10 a plain path to a file named like a device ("CON.pdf", "NUL.jpg", "COM1.pdf") opens
/// the DEVICE, not the file (reading the console could wait for ever). The extended form "\\?\C:\..." always means the
/// real file, so files with such names are opened that way. Output files never get a device name.
/// </summary>
public static class SafePath
{
    private static readonly HashSet<string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>"CON.pdf", "nul.tar.gz", "COM1 .pdf": the part before the first dot (trailing spaces ignored) is a device.</summary>
    public static bool IsDeviceName(string fileName)
    {
        var stem = fileName.Split('.')[0].TrimEnd(' ');
        return Devices.Contains(stem);
    }

    /// <summary>The path to open a file with: the extended "\\?\" form for device-like names, otherwise unchanged.</summary>
    public static string ForOpen(string path)
    {
        try
        {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || !IsDeviceName(Path.GetFileName(path)))
                return path;
            var full = Path.GetFullPath(path);
            return full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    /// <summary>A file name stem that is safe to create: "CON" becomes "CON_".</summary>
    public static string SafeStem(string stem) => IsDeviceName(stem) ? stem + "_" : stem;
}
