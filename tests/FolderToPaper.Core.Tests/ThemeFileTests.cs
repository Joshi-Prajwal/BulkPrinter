using System.Globalization;
using System.Xml.Linq;

namespace FolderToPaper.Core.Tests;

/// <summary>
/// Reads the WPF theme files as plain XML (they are copied next to the tests) and checks that both
/// themes define the same keys, that the required keys exist, and that text colours have at least
/// 4.5:1 contrast on the backgrounds they are used on (WCAG 2 formula).
/// </summary>
public class ThemeFileTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static readonly string[] RequiredKeys =
    [
        "BackgroundColor", "CardColor", "PrimaryColor", "OnPrimaryColor", "PrimaryHoverColor", "TextColor",
        "SecondaryTextColor", "DisabledTextColor", "BorderColor", "SubtleHoverColor", "SelectionColor", "SuccessColor", "WarningColor", "ErrorColor", "FocusColor",
        "BackgroundBrush", "CardBrush", "PrimaryBrush", "OnPrimaryBrush", "PrimaryHoverBrush", "TextBrush",
        "SecondaryTextBrush", "DisabledTextBrush", "BorderBrush", "SubtleHoverBrush", "SelectionBrush", "SuccessBrush", "WarningBrush", "ErrorBrush", "FocusBrush",
        "MainFont", "FontSizeBase", "FontSizeButton", "FontSizeTitle",
        "ButtonMinHeight", "PrimaryButtonHeight", "RowMinHeight", "CornerRadius", "FocusRingThickness",
        "Space1", "Space2", "Space3", "Space4", "CardPadding", "ButtonPadding",
    ];

    // (theme, foreground, background, minimum ratio). Body text 4.5:1; icons, scroll bar, focus ring and
    // disabled text 3:1. "Selection" is the semi-transparent selection colour blended over the list surface.
    public static readonly TheoryData<string, string, string, double> Pairs = BuildPairs();

    private static TheoryData<string, string, string, double> BuildPairs()
    {
        var data = new TheoryData<string, string, string, double>();
        string[] texts = ["TextColor", "SecondaryTextColor", "SuccessColor", "WarningColor", "ErrorColor"];
        string[] backgrounds = ["BackgroundColor", "CardColor", "SubtleHoverColor", "Selection"];
        foreach (var theme in new[] { "Light", "Dark" })
        {
            foreach (var t in texts)
                foreach (var b in backgrounds)
                    data.Add(theme, t, b, 4.5); // step 10: the light green was darkened (#1E7B3A -> #1D7939) to pass on hover and selection
            data.Add(theme, "OnPrimaryColor", "PrimaryColor", 4.5);
            data.Add(theme, "OnPrimaryColor", "PrimaryHoverColor", 4.5);
            foreach (var b in new[] { "BackgroundColor", "CardColor" })
            {
                data.Add(theme, "ScrollThumbColor", b, 3.0);
                data.Add(theme, "DisabledTextColor", b, 3.0);
            }
            // Step 10: the focus ring and the icons (which take the text colour, or the status colours) on every surface.
            foreach (var b in backgrounds)
            {
                data.Add(theme, "FocusColor", b, 3.0);
                data.Add(theme, "PrimaryColor", b, 3.0);
            }
        }
        // Links and the "Default" badge use the accent colour as text in dark mode.
        data.Add("Dark", "PrimaryColor", "BackgroundColor", 4.5);
        data.Add("Dark", "PrimaryColor", "CardColor", 4.5);
        return data;
    }

    private static Dictionary<string, XElement> Load(string theme)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Themes", theme + ".xaml");
        return XDocument.Load(path).Root!.Elements()
            .Where(e => e.Attribute(X + "Key") is not null)
            .ToDictionary(e => e.Attribute(X + "Key")!.Value, e => e);
    }

    [Fact]
    public void Both_themes_define_the_same_keys()
    {
        var light = Load("Light").Keys.Order().ToList();
        var dark = Load("Dark").Keys.Order().ToList();
        Assert.Equal(light, dark);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Theme_has_every_required_key(string theme)
    {
        var keys = Load(theme).Keys;
        var missing = RequiredKeys.Where(k => !keys.Contains(k)).ToList();
        Assert.Empty(missing);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Sizes_match_the_design(string theme)
    {
        var t = Load(theme);
        Assert.Equal("16", t["FontSizeBase"].Value);
        Assert.Equal("18", t["FontSizeButton"].Value);
        Assert.Equal("24", t["FontSizeTitle"].Value);
        Assert.Equal("48", t["ButtonMinHeight"].Value);
        Assert.Equal("56", t["PrimaryButtonHeight"].Value);
        Assert.Equal("44", t["RowMinHeight"].Value);
        Assert.Equal("8", t["CornerRadius"].Value);
        Assert.Equal("3", t["FocusRingThickness"].Value);
        Assert.Equal("Segoe UI", t["MainFont"].Value);
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Contrast_meets_the_minimum(string theme, string foreground, string background, double minimum)
    {
        var t = Load(theme);
        var bg = background == "Selection"
            ? Blend(t["SelectionColor"].Value, t["CardColor"].Value)
            : t[background].Value;
        var ratio = Contrast(t[foreground].Value, bg);
        Assert.True(ratio >= minimum, $"{theme}: {foreground} on {background} is {ratio:0.00}:1, needs {minimum}:1");
    }

    [Fact]
    public void Dark_window_background_is_true_black()
    {
        Assert.Equal("#000000", Load("Dark")["BackgroundColor"].Value.Trim().ToUpperInvariant());
    }

    /// <summary>Stops the old navy tint from coming back: neutral greys may not lean blue.</summary>
    [Theory]
    [InlineData("BackgroundColor")]
    [InlineData("CardColor")]
    [InlineData("SubtleHoverColor")]
    [InlineData("BorderColor")]
    [InlineData("TextColor")]
    [InlineData("SecondaryTextColor")]
    [InlineData("DisabledTextColor")]
    [InlineData("ScrollThumbColor")]
    [InlineData("ScrollThumbHoverColor")]
    public void Dark_neutral_colours_have_no_blue_tint(string key)
    {
        var (r, g, b) = Rgb(Load("Dark")[key].Value);
        Assert.True(b - r <= 8, $"{key}: blue {b} is more than 8 above red {r}");
        Assert.True(b - g <= 8, $"{key}: blue {b} is more than 8 above green {g}");
    }

    private static (int R, int G, int B) Rgb(string hex)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 8)
            hex = hex[2..];
        int P(int i) => int.Parse(hex.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (P(0), P(2), P(4));
    }

    /// <summary>Alpha-blends "#AARRGGBB" over an opaque background; returns "#RRGGBB".</summary>
    public static string Blend(string top, string bottom)
    {
        var hex = top.Trim().TrimStart('#');
        var alpha = hex.Length == 8 ? int.Parse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0 : 1.0;
        var (r1, g1, b1) = Rgb(top);
        var (r2, g2, b2) = Rgb(bottom);
        int Mix(int a, int b) => (int)Math.Round(a * alpha + b * (1 - alpha));
        return $"#{Mix(r1, r2):X2}{Mix(g1, g2):X2}{Mix(b1, b2):X2}";
    }

    [Fact]
    public void Contrast_formula_is_correct()
    {
        Assert.Equal(21.0, Contrast("#000000", "#FFFFFF"), 2);
        Assert.Equal(1.0, Contrast("#777777", "#777777"), 2);
    }

    public static double Contrast(string a, string b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(string hex)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 8)
            hex = hex[2..]; // drop alpha
        double Channel(int index)
        {
            var c = int.Parse(hex.AsSpan(index, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(0) + 0.7152 * Channel(2) + 0.0722 * Channel(4);
    }
}
