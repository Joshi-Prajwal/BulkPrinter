using System.Text.Json;
using System.Text.Json.Serialization;

namespace FolderToPaper.Core;

/// <summary>
/// The print options a saved setting holds (never the files, ticks or folder). Also used for a printer's last used
/// options. PdfOutputFolder only matters for Microsoft Print to PDF; null there means Documents\FolderToPaper PDFs.
/// </summary>
public sealed record PrintChoices
{
    public int Copies { get; init; } = 1;
    public DuplexMode Duplex { get; init; } = DuplexMode.None;
    public ColourMode Colour { get; init; } = ColourMode.Colour;

    /// <summary>Null: "Match each file".</summary>
    public string? FixedPaperName { get; init; }

    public ScalingMode Scaling { get; init; } = ScalingMode.FitToPrintableArea;

    /// <summary>Bitmap300 = "Compatibility mode".</summary>
    public RenderMode Render { get; init; } = RenderMode.DirectToPrinter;

    public string? PdfOutputFolder { get; init; }

    /// <summary>1 copy, one side, colour, Match each file, Fit to page.</summary>
    public static readonly PrintChoices Factory = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }

    /// <summary>Equal for the user: the options only (unknown extra fields from a newer version do not count).</summary>
    public bool SameOptions(PrintChoices other) =>
        Copies == other.Copies && Duplex == other.Duplex && Colour == other.Colour
        && string.Equals(FixedPaperName, other.FixedPaperName, StringComparison.OrdinalIgnoreCase)
        && Scaling == other.Scaling && Render == other.Render
        && string.Equals(PdfOutputFolder, other.PdfOutputFolder, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One named set of options for one printer, for example "Invoices".</summary>
public sealed record SavedSetting(string Name, PrintChoices Choices)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>Plain-word rules for saved-setting names.</summary>
public static class SavedSettingNames
{
    public const int MaxLength = 40;
    public const int MaxPerPrinter = 50;

    /// <summary>Null when the name may be used; otherwise what is wrong, in plain words.</summary>
    public static string? Problem(string? name, IEnumerable<string> existing, string? except = null)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) return "Type a name.";
        if (n.Length > MaxLength) return $"The name is too long. Use at most {MaxLength} letters.";
        if (n.Any(char.IsControl)) return "The name has a character that cannot be used. Use letters, numbers and spaces.";
        var others = existing.Where(e => except is null || !string.Equals(e, except, StringComparison.OrdinalIgnoreCase)).ToList();
        if (others.Any(e => string.Equals(e, n, StringComparison.OrdinalIgnoreCase)))
            return $"There are already saved settings called '{n}' for this printer. Choose another name.";
        if (except is null && others.Count >= MaxPerPrinter)
            return $"This printer already has {MaxPerPrinter} saved settings. Delete one first.";
        return null;
    }

    /// <summary>"Invoices", "Invoices (2)", "Invoices (3)" ... the first name not in use (for "Keep both").</summary>
    public static string Unique(string name, IEnumerable<string> existing)
    {
        var taken = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(name)) return name;
        for (var i = 2; ; i++)
        {
            var suffix = $" ({i})";
            var candidate = (name.Length + suffix.Length > MaxLength ? name[..(MaxLength - suffix.Length)].TrimEnd() : name) + suffix;
            if (!taken.Contains(candidate)) return candidate;
        }
    }
}

/// <summary>
/// Checks saved options against what the printer can do NOW. Anything it cannot do is changed to the nearest safe
/// value, with one plain sentence each, so nothing ever differs silently and nothing unsupported reaches the driver.
/// </summary>
public static class SavedSettingCheck
{
    public sealed record Result(PrintChoices Choices, IReadOnlyList<string> Messages);

    /// <summary>Most copies FolderToPaper allows: the driver's limit, or 99 when the driver cannot make copies (pages are repeated).</summary>
    public static int CopiesLimit(PrinterCapabilities caps) => caps.MaxCopies > 1 ? Math.Min(caps.MaxCopies, 999) : 99;

    public static Result Apply(PrintChoices wanted, PrinterCapabilities caps)
    {
        var messages = new List<string>();
        var c = wanted;

        var limit = CopiesLimit(caps);
        if (c.Copies < 1)
            c = c with { Copies = 1 };
        else if (c.Copies > limit)
        {
            messages.Add($"These saved settings asked for {c.Copies:N0} copies, but this printer can make at most {limit:N0}. {limit:N0} copies will be used.");
            c = c with { Copies = limit };
        }

        if (!caps.IsKnown)
            return new Result(c, messages); // a failed driver read must not throw away the saved choices (OptionRules)

        if (c.Duplex != DuplexMode.None && !caps.DuplexModes.Contains(c.Duplex))
        {
            var asked = c.Duplex == DuplexMode.LongEdge ? "both sides, flip on long edge" : "both sides, flip on short edge";
            if (caps.DuplexModes.Count == 0)
            {
                messages.Add("These saved settings asked for both sides, but this printer cannot do that. One side will be used.");
                c = c with { Duplex = DuplexMode.None };
            }
            else
            {
                var other = caps.DuplexModes[0];
                var instead = other == DuplexMode.LongEdge ? "Both sides, flip on long edge" : "Both sides, flip on short edge";
                messages.Add($"These saved settings asked for {asked}, but this printer cannot do that. {instead} will be used.");
                c = c with { Duplex = other };
            }
        }

        if (c.Colour == ColourMode.Colour && !caps.SupportsColour)
        {
            messages.Add("These saved settings asked for colour, but this printer prints in black and white only. Black and white will be used.");
            c = c with { Colour = ColourMode.BlackAndWhite };
        }

        if (c.FixedPaperName is { } paper && !caps.PaperSizes.Any(p => string.Equals(p.Name.Trim(), paper.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            messages.Add($"The paper '{paper}' is not in this printer. Match each file will be used.");
            c = c with { FixedPaperName = null };
        }
        return new Result(c, messages);
    }
}
