using System.Security.Cryptography;
using System.Text;

namespace FolderToPaper.Core;

/// <summary>
/// Only one FolderToPaper per Windows user, in every session of that user (so two copies can never write the same
/// journal). A named mutex in the Global namespace, named after a hash of the user's name. The mutex is only held
/// open, never "owned", so it works from any thread; Windows removes it when the process ends, even after a crash.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private Mutex? _mutex;

    private SingleInstance(Mutex? mutex) => _mutex = mutex;

    public static string NameForCurrentUser(string prefix = "FolderToPaper")
    {
        var user = $"{Environment.UserDomainName}\\{Environment.UserName}".ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user)))[..16];
        return $"Global\\{prefix}.{hash}";
    }

    /// <summary>Null when another copy (of this user) already holds the name.</summary>
    public static SingleInstance? TryAcquire(string name, FileLogger? log = null)
    {
        try
        {
            var mutex = new Mutex(initiallyOwned: false, name, out var createdNew);
            if (createdNew)
                return new SingleInstance(mutex);
            mutex.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            // Someone else's object with this name that we may not open: another copy is surely not ours, but we
            // cannot prove there is none either. Refusing to start would lock the user out, so start and log it.
            log?.Warn("Could not check for another running copy; starting anyway.", ex);
            return new SingleInstance(null);
        }
    }

    public void Dispose()
    {
        _mutex?.Dispose();
        _mutex = null;
    }
}
