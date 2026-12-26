namespace FolderToPaper.Core;

/// <summary>Whether an option can be used, and a short plain reason when it cannot.</summary>
public sealed record OptionState(bool Available, string? Reason)
{
    public static readonly OptionState Yes = new(true, null);
    public static OptionState No(string reason) => new(false, reason);
}

public sealed record AvailableOptions(
    int MaxCopies,
    OptionState BothSides,
    IReadOnlyList<DuplexMode> DuplexModes,
    OptionState Colour,
    OptionState FixedPaper,
    IReadOnlyList<string> PaperNames);

/// <summary>Pure rules: which options a printer allows, and how to correct saved options.</summary>
public static class OptionRules
{
    public const string UnknownReason = "We could not read what this printer can do. Press Refresh to try again.";
    public const string NoColourReason = "This printer prints in black and white only.";
    public const string NoDuplexReason = "This printer prints on one side only.";
    public const string NoPaperListReason = "This printer did not tell us its paper sizes.";

    public static AvailableOptions For(PrinterCapabilities caps)
    {
        if (!caps.IsKnown)
        {
            var unknown = OptionState.No(UnknownReason);
            return new AvailableOptions(1, unknown, [], unknown, unknown, []);
        }

        var paperNames = caps.PaperSizes.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new AvailableOptions(
            MaxCopies: Math.Max(1, caps.MaxCopies),
            BothSides: caps.CanDuplex ? OptionState.Yes : OptionState.No(NoDuplexReason),
            DuplexModes: caps.DuplexModes,
            Colour: caps.SupportsColour ? OptionState.Yes : OptionState.No(NoColourReason),
            FixedPaper: paperNames.Count > 0 ? OptionState.Yes : OptionState.No(NoPaperListReason),
            PaperNames: paperNames);
    }

    /// <summary>
    /// Returns saved options changed only where this printer cannot do them.
    /// If the capabilities are unknown, nothing is changed except an invalid copy count:
    /// a failed driver read must not throw away the user's saved choices.
    /// </summary>
    public static PrintOptions Correct(PrintOptions saved, PrinterCapabilities caps)
    {
        var copies = Math.Max(1, saved.Copies);
        if (!caps.IsKnown)
            return saved with { Copies = copies };

        var available = For(caps);
        return saved with
        {
            Copies = Math.Min(copies, available.MaxCopies),
            Duplex = saved.Duplex == DuplexMode.None || caps.DuplexModes.Contains(saved.Duplex)
                ? saved.Duplex
                : DuplexMode.None,
            Colour = caps.SupportsColour ? saved.Colour : ColourMode.BlackAndWhite,
            FixedPaperName = saved.FixedPaperName is null
                || available.PaperNames.Contains(saved.FixedPaperName, StringComparer.OrdinalIgnoreCase)
                ? saved.FixedPaperName
                : null,
        };
    }
}
