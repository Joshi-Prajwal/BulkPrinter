using System.Globalization;
using System.Text;

namespace FolderToPaper.Core;

/// <summary>
/// Tiny thread-safe text logger. When the file passes maxBytes it is renamed to app.1.log
/// (older ones move up to app.N.log) and a new file is started. Never throws.
/// </summary>
public sealed class FileLogger
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly long _maxBytes;
    private readonly int _keepFiles;

    public FileLogger(string path, long maxBytes = 1024 * 1024, int keepFiles = 3)
    {
        _path = path;
        _maxBytes = maxBytes;
        _keepFiles = Math.Max(1, keepFiles);
    }

    public string Path => _path;

    public void Info(string message) => Write("INFO", message, null);
    public void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);
    public void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private void Write(string level, string message, Exception? ex)
    {
        var line = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(' ').Append(level).Append(' ').Append(message);
        if (ex is not null)
            line.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
        line.Append(Environment.NewLine);

        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
                RotateIfNeeded();
                File.AppendAllText(_path, line.ToString(), Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void RotateIfNeeded()
    {
        var info = new FileInfo(_path);
        if (!info.Exists || info.Length < _maxBytes)
            return;

        for (var i = _keepFiles - 1; i >= 1; i--)
        {
            var from = Numbered(i);
            if (File.Exists(from))
                File.Move(from, Numbered(i + 1), overwrite: true);
        }
        File.Move(_path, Numbered(1), overwrite: true);
    }

    private string Numbered(int n) =>
        System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(_path)!,
            $"{System.IO.Path.GetFileNameWithoutExtension(_path)}.{n}{System.IO.Path.GetExtension(_path)}");
}
