using System.Globalization;
using System.Runtime.CompilerServices;

namespace FolderToPaper.Tests;

/// <summary>
/// Step 10 culture tests: FOLDERTOPAPER_TEST_CULTURE=tr-TR (de-DE, ar-SA, ...) runs the whole test project in that culture
/// (numbers, dates, sorting, the Turkish dotted i) without changing Windows settings. Without it nothing changes.
/// </summary>
internal static class TestCulture
{
    [ModuleInitializer]
    internal static void Apply()
    {
        if (Environment.GetEnvironmentVariable("FOLDERTOPAPER_TEST_CULTURE") is not { Length: > 0 } name) return;
        var culture = CultureInfo.GetCultureInfo(name);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
