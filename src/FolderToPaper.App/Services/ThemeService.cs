using System.Windows;
using FolderToPaper.Core;
using Microsoft.Win32;

namespace FolderToPaper.App.Services;

/// <summary>
/// Applies Themes/Light.xaml or Themes/Dark.xaml. "System" follows the Windows app mode
/// (AppsUseLightTheme) and Windows text size. The main window calls <see cref="OnWindowsSettingChanged"/>
/// when Windows broadcasts a settings change, so there is no polling.
/// </summary>
public sealed class ThemeService : FolderToPaper.App.ViewModels.IThemeSettings
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AccessibilityKey = @"Software\Microsoft\Accessibility";

    private static readonly (string Key, double Size)[] FontSizes =
        [("FontSizeBase", 16), ("FontSizeButton", 18), ("FontSizeTitle", 24)];

    private readonly Application _app;
    private readonly FileLogger _log;
    private ResourceDictionary? _themeDictionary;
    private bool? _appliedDark;
    private double _appliedTextScale;

    public ThemeService(Application app, FileLogger log, ThemeChoice choice, TextSize textSize = TextSize.Normal)
    {
        TextSize = textSize;
        _app = app;
        _log = log;
        Choice = choice;
    }

    public ThemeChoice Choice { get; private set; }

    /// <summary>FolderToPaper's own text size (Normal, Large, Extra large), on top of the Windows text size.</summary>
    public TextSize TextSize { get; private set; }

    /// <summary>The font sizes in use now, after Windows text size and FolderToPaper text size.</summary>
    public double FontSizeBase => _app.Resources["FontSizeBase"] is double d ? d : 16;

    public void SetTextSize(TextSize size)
    {
        TextSize = size;
        Apply();
    }

    /// <summary>Base, button and title sizes for a scale, rounded to 0.1 px (tested).</summary>
    public static IReadOnlyList<(string Key, double Size)> ScaledFontSizes(double scale) =>
        FontSizes.Select(f => (f.Key, Math.Round(f.Size * scale, 1))).ToList();

    public bool IsDark => _appliedDark == true;

    /// <summary>Raised after switching between light and dark (the window uses it for its title bar).</summary>
    public event Action? DarkChanged;

    public void SetChoice(ThemeChoice choice)
    {
        Choice = choice;
        Apply();
    }

    public void OnWindowsSettingChanged() => Apply();

    public void Apply()
    {
        var dark = Choice switch
        {
            ThemeChoice.Light => false,
            ThemeChoice.Dark => true,
            _ => !WindowsUsesLightTheme(),
        };
        // Scaling the font size resources makes the layout reflow (no blurry transform). Buttons keep MinHeight 48.
        var textScale = WindowsTextScale() * TextSizes.Factor(TextSize);

        if (dark != _appliedDark)
        {
            var theme = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/FolderToPaper;component/Themes/{(dark ? "Dark" : "Light")}.xaml"),
            };
            // The theme sits first; Styles.xaml after it refers to theme keys with DynamicResource.
            var dictionaries = _app.Resources.MergedDictionaries;
            if (_themeDictionary is not null)
                dictionaries.Remove(_themeDictionary);
            dictionaries.Insert(0, theme);
            _themeDictionary = theme;
            _appliedDark = dark;
            _log.Info($"Theme applied: {(dark ? "dark" : "light")} (choice {Choice}).");
            DarkChanged?.Invoke();
        }

        if (textScale != _appliedTextScale)
        {
            // Values set directly on Application.Resources win over the merged theme dictionaries.
            foreach (var (key, size) in ScaledFontSizes(textScale))
                _app.Resources[key] = size;
            _app.Resources["IconSize"] = Math.Round(20 * textScale); // icons next to words grow with the words
            _appliedTextScale = textScale;
        }
    }

    private bool WindowsUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch (Exception ex)
        {
            _log.Warn("Could not read the Windows light/dark setting; using light.", ex);
            return true;
        }
    }

    /// <summary>Windows Settings > Accessibility > Text size, 100% to 225%.</summary>
    private double WindowsTextScale()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AccessibilityKey);
            return key?.GetValue("TextScaleFactor") is int percent && percent is >= 100 and <= 225 ? percent / 100.0 : 1.0;
        }
        catch (Exception ex)
        {
            _log.Warn("Could not read the Windows text size; using 100%.", ex);
            return 1.0;
        }
    }
}
