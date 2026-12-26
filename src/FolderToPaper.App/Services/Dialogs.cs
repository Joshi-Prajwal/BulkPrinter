namespace FolderToPaper.App.Services;

/// <summary>
/// A question with big buttons. Buttons[Default] is pressed by Enter, Buttons[Cancel] by Esc or closing the window.
/// Points are shown as a list under the message (warnings, for example).
/// </summary>
public sealed record AskRequest(string Title, string Message, IReadOnlyList<string> Buttons, int Default = 0, int Cancel = -1)
{
    public IReadOnlyList<string> Points { get; init; } = [];

    /// <summary>Icon resource key per point (for example "Icon.Printed"), shown in the text colour; null: a warning sign each.</summary>
    public IReadOnlyList<string>? PointIcons { get; init; }
}

/// <summary>Everything that opens a window or a Windows dialog, so view models can be tested without them.</summary>
public interface IDialogs
{
    /// <summary>Returns the index of the pressed button, or Cancel when closed with Esc or the window's X.</summary>
    int Ask(AskRequest request);

    /// <summary>Returns the chosen folder, or null.</summary>
    string? ChooseFolder(string title, string? initialFolder);

    /// <summary>
    /// A name box. <see cref="TextRequest.Check"/> returns a plain error (shown, the window stays open) or null.
    /// Returns the typed text (trimmed), or null when cancelled.
    /// </summary>
    string? AskText(TextRequest request);

    /// <summary>Where to save a file (Export), or null.</summary>
    string? ChooseSaveFile(string title, string fileName);

    /// <summary>A file to open (Import), or null.</summary>
    string? ChooseOpenFile(string title);
}

public sealed record TextRequest(string Title, string Message, string OkText, Func<string, string?> Check)
{
    public string Initial { get; init; } = "";
}

/// <summary>Opens FolderToPaper's own report files and the reports folder (never anything else).</summary>
public interface IShell
{
    void OpenReport(string reportPath);
    void OpenFolder(string folder);
}
