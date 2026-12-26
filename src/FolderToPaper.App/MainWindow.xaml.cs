using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FolderToPaper.App.Services;
using FolderToPaper.App.ViewModels;
using FolderToPaper.Core;

namespace FolderToPaper.App;

public partial class MainWindow : Window
{
    private const int WmSettingChange = 0x001A;
    private readonly ThemeService _theme;
    private MainViewModel? _vm;
    private bool _closing;

    public static readonly DependencyProperty RightColumnWidthProperty =
        DependencyProperty.Register(nameof(RightColumnWidth), typeof(GridLength), typeof(MainWindow), new PropertyMetadata(new GridLength(380)));

    /// <summary>Width of the step 3 panel; grows with the text size so its words still fit.</summary>
    public GridLength RightColumnWidth
    {
        get => (GridLength)GetValue(RightColumnWidthProperty);
        set => SetValue(RightColumnWidthProperty, value);
    }

    public MainWindow(ThemeService theme)
    {
        _theme = theme;
        InitializeComponent();

        // Fit the screen: on a 1366 x 768 screen the window takes the whole work area (8+ list rows visible).
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);

        _theme.DarkChanged += ApplyTitleBarTheme;
        _theme.DarkChanged += UpdateEmptyStateImage;
        DpiChanged += (_, _) => UpdateEmptyStateImage();
        DataContextChanged += (_, _) => Attach(DataContext as MainViewModel);
        FileList.AddHandler(ScrollBar.ScrollEvent, new ScrollEventHandler((_, _) => UserScrolled()));
        Loaded += async (_, _) =>
        {
            if (_vm is not null)
                await _vm.StartAsync();
        };
        ContentRendered += (_, _) =>
        {
            var sinceStart = DateTime.Now - Process.GetCurrentProcess().StartTime;
            App.Log.Info($"Window shown {sinceStart.TotalMilliseconds:0} ms after process start.");
        };
    }

    private void Attach(MainViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.Print.AttentionNeeded -= FlashOnce;
            _vm.Print.CloseRequested -= CloseAfterRun;
            _vm.Print.CurrentItemChanged -= FollowCurrent;
        }
        _vm = vm;
        if (vm is null) return;
        vm.Print.AttentionNeeded += FlashOnce;
        vm.Print.CloseRequested += CloseAfterRun;
        vm.Print.CurrentItemChanged += FollowCurrent;
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == FontSizeProperty && e.NewValue is double size)
            RightColumnWidth = new GridLength(Math.Round(380 * Math.Max(1, size / 16)));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Windows broadcasts WM_SETTINGCHANGE when light/dark mode or text size changes.
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
        ApplyTitleBarTheme();
        UpdateEmptyStateImage();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // During a run: "Printing is in progress." Keep printing / Stop after this file and close.
        if (!_closing && _vm is not null && !_vm.Print.ConfirmClose())
            e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _theme.DarkChanged -= ApplyTitleBarTheme;
        _theme.DarkChanged -= UpdateEmptyStateImage;
        base.OnClosed(e);
    }

    private void CloseAfterRun()
    {
        _closing = true;
        Close();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmSettingChange)
            _theme.OnWindowsSettingChanged();
        return IntPtr.Zero;
    }

    private void ApplyTitleBarTheme() => TitleBar.Apply(this, _theme.IsDark);

    /// <summary>Empty-state picture: light or dark to match the theme, the 2x file on high-DPI screens.</summary>
    private void UpdateEmptyStateImage()
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var name = $"empty-state-{(_theme.IsDark ? "dark" : "light")}{(scale > 1 ? "@2x" : "")}.png";
        var image = new BitmapImage(new Uri($"pack://application:,,,/FolderToPaper;component/Assets/{name}"));
        image.Freeze();
        EmptyStateImage.Source = image;
    }

    /// <summary>Follow printing: keep the file being printed in view, until the user scrolls the list.</summary>
    private void FollowCurrent(PrintJobItem item)
    {
        if (_vm?.Print.FollowPrinting == true)
            FileList.ScrollIntoView(item);
    }

    private void FileList_UserScrolled(object sender, MouseWheelEventArgs e) => UserScrolled();

    private void UserScrolled()
    {
        if (_vm?.Print is { IsRunActive: true, FollowPrinting: true } print)
            print.FollowPrinting = false;
    }

    /// <summary>Flashes the taskbar button once when the run pauses or ends while the window is not in front.</summary>
    private void FlashOnce()
    {
        if (IsActive) return;
        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = new WindowInteropHelper(this).Handle,
            dwFlags = FlashwAll,
            uCount = 1,
            dwTimeout = 0,
        };
        FlashWindowEx(ref info);
    }

    /// <summary>Space ticks or unticks the selected file, so the list works with the keyboard alone.</summary>
    private void FileList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && sender is ListBox { SelectedItem: PrintJobItem item } && _vm?.Files.IsLocked != true)
        {
            item.IsTicked = !item.IsTicked;
            e.Handled = true;
        }
    }

    private const uint FlashwAll = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FLASHWINFO info);
}
