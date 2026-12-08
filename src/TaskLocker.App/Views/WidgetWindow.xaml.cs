using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TaskLocker.App.ViewModels;
using TaskLocker.Core.Models;
using TaskLocker.Platform.Windows.Ui;
using TaskLocker.Platform.Windows.Windowing;

namespace TaskLocker.App.Views;

/// <summary>
/// Widget nổi: cửa sổ không viền, nền Mica (Win11 22H2+), kéo ở header để di chuyển,
/// tự hít vào cạnh màn hình, nhớ vị trí. Nút X / Esc chỉ ẩn xuống khay.
/// </summary>
public partial class WidgetWindow : Window
{
    /// <summary>Khoảng cách (DIP) tới cạnh màn hình mà widget sẽ tự hít vào.</summary>
    private const double SnapDistance = 24;
    private const double EdgeMargin = 8;

    private readonly WidgetViewModel _viewModel;
    private readonly AppSettings _settings;
    private readonly Action _savePosition;
    private readonly DispatcherTimer _saveDebounce;
    private bool _allowClose;

    public WidgetWindow(WidgetViewModel viewModel, AppSettings settings, Action savePosition)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _settings = settings;
        _savePosition = savePosition;
        DataContext = viewModel;

        _saveDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveDebounce.Tick += (_, _) =>
        {
            _saveDebounce.Stop();
            RememberPosition();
        };

        RestorePosition();

        SourceInitialized += (_, _) => ApplyWindowEffects();
        IsVisibleChanged += (_, e) => _viewModel.OnWidgetVisibilityChanged((bool)e.NewValue);
        LocationChanged += (_, _) => DebounceSave();
        SizeChanged += (_, _) => DebounceSave();
        DpiChanged += (_, e) => UpdateIconSize(e.NewDpi.DpiScaleX);
        Loaded += (_, _) => UpdateIconSize(VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    public nint Handle => new WindowInteropHelper(this).Handle;

    /// <summary>Đóng thật (khi thoát ứng dụng).</summary>
    public void CloseForExit()
    {
        _allowClose = true;
        RememberPosition();
        Close();
    }

    /// <summary>Hiện, đưa lên trước và focus.</summary>
    public void ShowAndActivate()
    {
        EnsureOnScreen();
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Focus();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true; // Alt+F4 trên widget = ẩn xuống khay.
            Hide();
        }

        base.OnClosing(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _viewModel.HandleEscape();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 1)
        {
            return;
        }

        DragMove(); // Chặn cho tới khi thả chuột.
        SnapToEdges();
    }

    private void ApplyWindowEffects()
    {
        var hwnd = Handle;
        var dark = IsSystemDark();
        WindowEffects.SetDarkMode(hwnd, dark);
        WindowEffects.SetRoundedCorners(hwnd);

        if (WindowEffects.TrySetBackdrop(hwnd, BackdropType.Mica))
        {
            // Nền WPF phải trong suốt hoàn toàn để Mica của DWM hiện ra phía sau.
            if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
            {
                target.BackgroundColor = Colors.Transparent;
            }

            Background = Brushes.Transparent;
        }
        else
        {
            // Windows 10 / Win11 cũ: nền đặc theo theme.
            SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        }
    }

    private static bool IsSystemDark()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    private void UpdateIconSize(double dpiScale) =>
        _viewModel.IconPixelSize = (int)Math.Round(28 * dpiScale);

    // ---- Vị trí ------------------------------------------------------------------------

    private void RestorePosition()
    {
        if (_settings.WidgetHeight is { } h && h >= MinHeight)
        {
            Height = h;
        }

        if (_settings.WidgetLeft is { } left && _settings.WidgetTop is { } top
            && left >= SystemParameters.VirtualScreenLeft - 50
            && top >= SystemParameters.VirtualScreenTop - 50
            && left + 100 <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
            && top + 100 <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
            return;
        }

        // Mặc định: góc dưới phải của màn hình chính, phía trên taskbar.
        var area = SystemParameters.WorkArea;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Height = Math.Min(Height, area.Height - 2 * EdgeMargin);
        Left = area.Right - Width - EdgeMargin;
        Top = area.Bottom - Height - EdgeMargin;
    }

    /// <summary>Nếu màn hình chứa widget đã bị rút (laptop tháo màn phụ) → đưa về màn hình chính.</summary>
    private void EnsureOnScreen()
    {
        var right = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
        var bottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        if (Left + 60 > right || Top + 60 > bottom || Left + Width < SystemParameters.VirtualScreenLeft + 60 || Top < SystemParameters.VirtualScreenTop - 20)
        {
            _settings.WidgetLeft = null;
            _settings.WidgetTop = null;
            RestorePosition();
        }
    }

    /// <summary>Hít vào cạnh vùng làm việc của màn hình hiện tại khi thả gần cạnh.</summary>
    private void SnapToEdges()
    {
        if (WindowUtilities.GetWorkArea(Handle) is not { } pixels)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var area = new Rect(pixels.Left / dpi.DpiScaleX, pixels.Top / dpi.DpiScaleY, pixels.Width / dpi.DpiScaleX, pixels.Height / dpi.DpiScaleY);

        if (Math.Abs(Left - area.Left) < SnapDistance) Left = area.Left + EdgeMargin;
        if (Math.Abs(area.Right - (Left + ActualWidth)) < SnapDistance) Left = area.Right - ActualWidth - EdgeMargin;
        if (Math.Abs(Top - area.Top) < SnapDistance) Top = area.Top + EdgeMargin;
        if (Math.Abs(area.Bottom - (Top + ActualHeight)) < SnapDistance) Top = area.Bottom - ActualHeight - EdgeMargin;
    }

    private void DebounceSave()
    {
        if (!IsLoaded)
        {
            return;
        }

        _saveDebounce.Stop();
        _saveDebounce.Start();
    }

    private void RememberPosition()
    {
        if (WindowState != WindowState.Normal || double.IsNaN(Left) || double.IsNaN(Top))
        {
            return;
        }

        _settings.WidgetLeft = Math.Round(Left);
        _settings.WidgetTop = Math.Round(Top);
        _settings.WidgetHeight = Math.Round(ActualHeight > 0 ? ActualHeight : Height);
        _savePosition();
    }
}
