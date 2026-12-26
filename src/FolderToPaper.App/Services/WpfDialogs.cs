using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;

namespace FolderToPaper.App.Services;

/// <summary>The real dialogs: one question window with big buttons, and the Windows folder picker.</summary>
public sealed class WpfDialogs(Func<Window?> owner, Func<bool> isDark) : IDialogs
{
    public int Ask(AskRequest request)
    {
        var result = request.Cancel;
        var window = NewWindow(request.Title);
        var panel = new StackPanel { Margin = new Thickness(24) };
        var message = new TextBlock { Text = request.Message, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 16) };
        message.SetResourceReference(TextBlock.FontSizeProperty, "FontSizeButton");
        AutomationProperties.SetName(message, request.Message);
        panel.Children.Add(message);

        for (var k = 0; k < request.Points.Count; k++)
        {
            var point = request.Points[k];
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var icon = new ContentControl { Margin = new Thickness(0, 2, 8, 0), VerticalAlignment = VerticalAlignment.Top };
            icon.SetResourceReference(FrameworkElement.StyleProperty, "InlineIcon");
            var iconKey = request.PointIcons is { } keys && k < keys.Count ? keys[k] : null;
            icon.SetResourceReference(ContentControl.ContentProperty, iconKey ?? "Icon.Warning");
            icon.SetResourceReference(Control.ForegroundProperty, iconKey is null ? "WarningBrush" : "TextBrush");
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var text = new TextBlock { Text = point, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetName(text, point);
            row.Children.Add(text);
            panel.Children.Add(row);
        }

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        Button? first = null;
        for (var i = 0; i < request.Buttons.Count; i++)
        {
            var index = i;
            var button = new Button
            {
                Content = request.Buttons[i],
                MinWidth = 160,
                Margin = new Thickness(16, 8, 0, 0),
                IsDefault = i == request.Default,
                IsCancel = i == request.Cancel,
            };
            AutomationProperties.SetName(button, request.Buttons[i]);
            if (i == request.Default)
            {
                button.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
                first = button;
            }
            button.Click += (_, _) =>
            {
                result = index;
                window.Close();
            };
            buttons.Children.Add(button);
        }
        panel.Children.Add(buttons);
        window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        window.Loaded += (_, _) => first?.Focus();
        window.ShowDialog();
        return result;
    }

    public string? AskText(TextRequest request)
    {
        string? result = null;
        var window = NewWindow(request.Title);
        var panel = new StackPanel { Margin = new Thickness(24) };
        var message = new TextBlock { Text = request.Message, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
        message.SetResourceReference(TextBlock.FontSizeProperty, "FontSizeButton");
        panel.Children.Add(message);
        var box = new TextBox { Text = request.Initial, MaxLength = 200 };
        AutomationProperties.SetName(box, "Name");
        panel.Children.Add(box);
        var errorRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        var icon = new ContentControl { Margin = new Thickness(0, 2, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(FrameworkElement.StyleProperty, "InlineIcon");
        icon.SetResourceReference(ContentControl.ContentProperty, "Icon.Warning");
        icon.SetResourceReference(Control.ForegroundProperty, "WarningBrush");
        DockPanel.SetDock(icon, Dock.Left);
        errorRow.Children.Add(icon);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
        errorRow.Children.Add(error);
        panel.Children.Add(errorRow);

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var ok = new Button { Content = request.OkText, MinWidth = 160, Margin = new Thickness(16, 8, 0, 0), IsDefault = true };
        ok.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        AutomationProperties.SetName(ok, request.OkText);
        var cancel = new Button { Content = "Cancel", MinWidth = 160, Margin = new Thickness(16, 8, 0, 0), IsCancel = true };
        AutomationProperties.SetName(cancel, "Cancel");
        ok.Click += (_, _) =>
        {
            // A plain error keeps the window open (B6).
            if (request.Check(box.Text) is { } problem)
            {
                error.Text = problem;
                AutomationProperties.SetName(error, problem);
                errorRow.Visibility = Visibility.Visible;
                box.Focus();
                box.SelectAll();
                return;
            }
            result = box.Text.Trim();
            window.Close();
        };
        cancel.Click += (_, _) => window.Close();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        window.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        window.ShowDialog();
        return result;
    }

    public string? ChooseSaveFile(string title, string fileName)
    {
        var dialog = new SaveFileDialog { Title = title, FileName = fileName, Filter = "Saved settings (*.json)|*.json", DefaultExt = ".json", AddExtension = true };
        return dialog.ShowDialog(owner()) == true ? dialog.FileName : null;
    }

    public string? ChooseOpenFile(string title)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = "Saved settings (*.json)|*.json", Multiselect = false };
        return dialog.ShowDialog(owner()) == true ? dialog.FileName : null;
    }

    private Window NewWindow(string title)
    {
        var window = new Window
        {
            Title = title,
            Owner = owner(),
            Width = 600,
            SizeToContent = SizeToContent.Height,
            MaxHeight = SystemParameters.WorkArea.Height - 32,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        if (window.Owner is null)
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        window.SetResourceReference(Control.BackgroundProperty, "BackgroundBrush");
        window.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        window.SetResourceReference(Control.FontFamilyProperty, "MainFont");
        window.SetResourceReference(Control.FontSizeProperty, "FontSizeBase");
        window.SourceInitialized += (_, _) => TitleBar.Apply(window, isDark());
        return window;
    }

    public string? ChooseFolder(string title, string? initialFolder)
    {
        var dialog = new OpenFolderDialog { Title = title };
        if (initialFolder is not null)
            dialog.InitialDirectory = initialFolder;
        return dialog.ShowDialog(owner()) == true ? dialog.FolderName : null;
    }
}

/// <summary>The title bar is drawn by Windows; ask it to use dark colours in the dark theme.</summary>
public static class TitleBar
{
    private const int DwmUseImmersiveDarkMode = 20;    // Windows 10 20H1 and later, Windows 11
    private const int DwmUseImmersiveDarkModeOld = 19; // older Windows 10 builds
    private const int DwmCaptionColor = 35;            // Windows 11 only; ignored (error) on Windows 10
    private const int DwmColorDefault = unchecked((int)0xFFFFFFFF);

    public static void Apply(Window window, bool isDark)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;
        var dark = isDark ? 1 : 0;
        if (DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(handle, DwmUseImmersiveDarkModeOld, ref dark, sizeof(int));
        // Dark: black title bar to match the window (COLORREF 0x00000000). Light: Windows default, unchanged.
        var caption = isDark ? 0x00000000 : DwmColorDefault;
        DwmSetWindowAttribute(handle, DwmCaptionColor, ref caption, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
