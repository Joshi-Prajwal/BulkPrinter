using FolderToPaper.Core;

namespace FolderToPaper.Core.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FolderToPaper.Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Logger_writes_a_line()
    {
        var path = Path.Combine(_dir, "logs", "app.log");
        var log = new FileLogger(path);
        log.Info("hello from the test");
        log.Error("something failed", new InvalidOperationException("boom"));

        var lines = File.ReadAllLines(path);
        Assert.Equal(2, lines.Length);
        Assert.Contains("INFO hello from the test", lines[0]);
        Assert.Contains("ERROR something failed | InvalidOperationException: boom", lines[1]);
    }

    [Fact]
    public void Logger_rotates_when_file_is_too_big_and_keeps_limited_files()
    {
        var path = Path.Combine(_dir, "app.log");
        var log = new FileLogger(path, maxBytes: 200, keepFiles: 2);
        for (var i = 0; i < 50; i++)
            log.Info($"line number {i} with some padding text");

        Assert.True(File.Exists(path));
        Assert.True(File.Exists(Path.Combine(_dir, "app.1.log")));
        Assert.True(File.Exists(Path.Combine(_dir, "app.2.log")));
        Assert.False(File.Exists(Path.Combine(_dir, "app.3.log")));
        Assert.True(new FileInfo(path).Length < 400);
        Assert.Contains("line number 49", File.ReadAllText(path));
    }

    [Fact]
    public void Settings_save_and_load_round_trip()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        store.Save(new AppSettings { Theme = ThemeChoice.Dark });
        Assert.Equal(ThemeChoice.Dark, store.Load().Theme);
        store.Save(new AppSettings { Theme = ThemeChoice.Light });
        Assert.Equal(ThemeChoice.Light, store.Load().Theme);
        Assert.Contains("\"Light\"", File.ReadAllText(Path.Combine(_dir, "settings.json")));
    }

    [Fact]
    public void Settings_save_leaves_no_temp_file()
    {
        var path = Path.Combine(_dir, "settings.json");
        new SettingsStore(path).Save(new AppSettings());
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void Missing_settings_file_gives_defaults()
    {
        Assert.Equal(ThemeChoice.System, new SettingsStore(Path.Combine(_dir, "none.json")).Load().Theme);
    }

    [Fact]
    public void Damaged_settings_file_gives_defaults_and_is_logged()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ this is not json");
        var log = new FileLogger(Path.Combine(_dir, "app.log"));

        Assert.Equal(ThemeChoice.System, new SettingsStore(path, log).Load().Theme);
        Assert.Contains("Settings file could not be read", File.ReadAllText(log.Path));
    }

    [Fact]
    public void Atomic_write_replaces_existing_file_completely()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "file.json");
        File.WriteAllText(path, new string('x', 10_000));
        AtomicFile.WriteAllText(path, "short");
        Assert.Equal("short", File.ReadAllText(path));
    }
}
