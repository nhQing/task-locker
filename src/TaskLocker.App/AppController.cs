using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Interop;
using System.Windows.Threading;
using TaskLocker.App.Infrastructure;
using TaskLocker.App.Taskbar;
using TaskLocker.App.ViewModels;
using TaskLocker.App.Views;
using TaskLocker.Core.Filtering;
using TaskLocker.Core.Models;
using TaskLocker.Core.Services;
using TaskLocker.Persistence;
using TaskLocker.Platform.Windows.Guard;
using TaskLocker.Platform.Windows.Icons;
using TaskLocker.Platform.Windows.Input;
using TaskLocker.Platform.Windows.Processes;
using TaskLocker.Platform.Windows.Shell;
using TaskLocker.Platform.Windows.SystemInfo;
using TaskLocker.Platform.Windows.Windowing;

namespace TaskLocker.App;

/// <summary>Tham số dòng lệnh.</summary>
public sealed record StartupArgs(bool StartInTray, int? WaitForProcessId)
{
    public static StartupArgs Parse(string[] args)
    {
        var tray = args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        int? wait = null;
        var index = Array.FindIndex(args, a => string.Equals(a, "--wait-pid", StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out var pid))
        {
            wait = pid;
        }

        return new StartupArgs(tray, wait);
    }
}

/// <summary>
/// Composition root + "vỏ" ứng dụng: dựng toàn bộ dịch vụ, quản lý widget, icon khay,
/// phím tắt toàn cục, Anti-Close Guard và vòng đời tiến trình.
/// </summary>
internal sealed class AppController : IAppShell, IDisposable
{
    private const uint WM_APP = 0x8000;
    private const uint TrayCallbackMessage = WM_APP + 1;

    private const int HotkeyCleanId = 1;
    private const int HotkeyLockId = 2;
    private const int HotkeyToggleId = 3;

    private const int MenuShow = 1;
    private const int MenuClean = 2;
    private const int MenuBackground = 3;
    private const int MenuAutoStart = 10;
    private const int MenuElevate = 11;
    private const int MenuTaskbarMeter = 12;
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const int MenuExit = 99;
    private const int MenuProfileBase = 100;

    private readonly System.Windows.Application _app;
    private readonly StartupArgs _args;
    private readonly bool _firstRun;
    private readonly LockService _locks;
    private readonly Win32WindowSource _windowSource;
    private readonly RunningAppsService _runningApps;
    private readonly AppServices _services;
    private readonly Dictionary<nint, (string AppId, string Name, long Tick)> _windowAppCache = [];
    private readonly DispatcherTimer _guardTimer;
    private readonly DispatcherTimer _trimTimer;

    private WidgetViewModel? _viewModel;
    private WidgetWindow? _widget;
    private HwndSource? _host;
    private TrayIcon? _tray;
    private nint _trayHIcon;
    private HotkeyRegistrar? _hotkeys;
    private CloseGuard? _guard;
    private TaskbarMeterController? _meter;
    private long _lastAltF4NoticeTick;

    public AppController(System.Windows.Application app, StartupArgs args)
    {
        _app = app;
        _args = args;

        var store = new JsonSettingsStore(JsonSettingsStore.DefaultFilePath);
        _firstRun = !File.Exists(store.FilePath);
        _locks = new LockService(store);
        _locks.SaveFailed += (_, ex) => Log.Error("Không lưu được cấu hình", ex);

        _windowSource = new Win32WindowSource();
        var filter = new WindowFilter(new WindowFilterOptions { OwnProcessId = Environment.ProcessId });
        _runningApps = new RunningAppsService(_windowSource, filter);

        using var self = Process.GetCurrentProcess();
        var scanner = new SystemScanner(_runningApps, new Win32ProcessSource(), _locks, new SystemScannerOptions
        {
            OwnProcessId = Environment.ProcessId,
            OwnSessionId = self.SessionId,
            WindowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        });

        var controller = new Win32ProcessController();
        var memory = new Win32SystemMemory();
        _services = new AppServices(
            _locks,
            scanner,
            new CleanupService(controller, memory, _locks),
            new Win32IconProvider(),
            memory,
            controller);

        _guardTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _guardTimer.Tick += (_, _) => SyncCloseButtonsFromQuickScan();

        _trimTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _trimTimer.Tick += (_, _) =>
        {
            _trimTimer.Stop();
            if (_widget is not { IsVisible: true })
            {
                Win32SystemMemory.TrimOwnWorkingSet();
            }
        };
    }

    public bool IsElevated => Win32WindowSource.IsSelfElevated;

    public string SettingsFolder
    {
        get
        {
            Directory.CreateDirectory(JsonSettingsStore.DefaultDirectory);
            return JsonSettingsStore.DefaultDirectory;
        }
    }

    public void Start()
    {
        CreateHostWindow();

        _viewModel = new WidgetViewModel(_services, this);
        _widget = new WidgetWindow(_viewModel, _locks.Settings, _locks.SaveSettings);
        _widget.IsVisibleChanged += (_, e) =>
        {
            if (!(bool)e.NewValue)
            {
                ScheduleTrim();
            }
        };

        _guard = new CloseGuard(IsLockedWindow, Path.Combine(JsonSettingsStore.DefaultDirectory, "guarded-windows.txt"));
        _guard.AltF4Blocked += OnAltF4Blocked;
        _locks.Changed += (_, _) =>
        {
            _windowAppCache.Clear();
            // Đồng bộ ngay (quét nhanh ~1–2ms) thay vì chờ vòng làm mới của widget — lần quét đang chạy dở
            // có thể vẫn mang trạng thái khóa cũ.
            SyncCloseButtonsFromQuickScan(force: true);
            UpdateTrayTooltip();
            _meter?.RefreshNow();
        };
        ApplyGuard();

        _meter = new TaskbarMeterController(_runningApps, _locks, _services.Memory, _app.Dispatcher, ShowWidget, ShowTrayMenu);
        _meter.StatusChanged += (_, _) => _viewModel.Settings.RefreshTaskbarMeterStatus();
        ApplyTaskbarMeter();

        _viewModel.Settings.ShowHotkeyStatus(ApplyHotkeys());
        UpdateTrayTooltip();

        try
        {
            AutoStartManager.RepairPath(Environment.ProcessPath!);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Warn("Không cập nhật được đường dẫn khởi động: " + ex.Message);
        }

        // Ô chỉ số khởi tạo WPF/UI Automation trên luồng riêng và .NET còn JIT nền trong ~1 phút đầu → nhả thêm một lần
        // các trang chỉ dùng lúc khởi động (bỏ qua nếu widget đang mở).
        _ = Task.Delay(TimeSpan.FromSeconds(90))
            .ContinueWith(_ => _app.Dispatcher.BeginInvoke(ScheduleTrim), TaskScheduler.Default);

        if (_args.StartInTray)
        {
            ScheduleTrim();
        }
        else
        {
            ShowWidget();
        }

        if (_firstRun)
        {
            Notify("TaskLocker đang chạy", "Biểu tượng ổ khóa nằm ở khay hệ thống. Ctrl+Alt+X: dọn dẹp nhanh, Ctrl+Alt+L: khóa cửa sổ đang dùng.");
        }
    }

    // ---- IAppShell ----------------------------------------------------------------------

    public void ShowWidget() => _widget?.ShowAndActivate();

    public void HideWidget() => _widget?.Hide();

    public void Notify(string title, string message, bool warning = false) => _tray?.ShowBalloon(title, message, warning);

    public IReadOnlyDictionary<string, string> ApplyHotkeys()
    {
        var result = new Dictionary<string, string>();
        if (_hotkeys is null)
        {
            return result;
        }

        var hotkeys = _locks.Settings.Hotkeys;
        Register("Dọn dẹp", HotkeyCleanId, hotkeys.CleanApps);
        Register("Khóa nhanh", HotkeyLockId, hotkeys.LockActiveWindow);
        Register("Hiện/ẩn", HotkeyToggleId, hotkeys.ToggleWidget);
        return result;

        void Register(string name, int id, string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                _hotkeys.Unregister(id);
                result[name] = "tắt";
                return;
            }

            if (!HotkeyGesture.TryParse(text, out var gesture))
            {
                _hotkeys.Unregister(id);
                result[name] = "sai cú pháp";
                return;
            }

            var status = _hotkeys.Register(id, gesture);
            result[name] = status switch
            {
                HotkeyRegistrationResult.Registered => $"{gesture} ✓",
                HotkeyRegistrationResult.Conflict => $"{gesture} bị app khác chiếm",
                _ => $"{gesture} lỗi",
            };

            if (status == HotkeyRegistrationResult.Conflict)
            {
                Log.Warn($"Phím tắt {gesture} đã bị app khác đăng ký.");
            }
        }
    }

    public void ApplyGuard()
    {
        if (_guard is null)
        {
            return;
        }

        var settings = _locks.Settings;
        if (!_guard.SetAltF4Guard(settings.GuardAltF4) && settings.GuardAltF4)
        {
            Log.Warn("Không cài được keyboard hook để chặn Alt+F4.");
        }

        if (settings.GuardCloseButton)
        {
            _guardTimer.Start();
            SyncCloseButtonsFromQuickScan();
        }
        else
        {
            _guardTimer.Stop();
            _guard.RestoreAllCloseButtons();
        }
    }

    public void ApplyTaskbarMeter()
    {
        if (_meter is null)
        {
            return;
        }

        if (_locks.Settings.ShowTaskbarMeter)
        {
            _meter.Start();
        }
        else
        {
            _meter.Stop();
        }
    }

    public string TaskbarMeterStatus => _meter?.Status ?? string.Empty;

    public bool TaskbarMeterSupported => TaskbarMeterController.IsSupported;

    public void SyncGuardWindows(SystemScan scan)
    {
        if (_guard is not null && _locks.Settings.GuardCloseButton)
        {
            _guard.SyncCloseButtons(scan.Apps
                .Where(a => scan.LockedAppIds.Contains(a.AppId))
                .SelectMany(a => a.Windows.Select(w => w.Handle)));
        }
    }

    public void RestartElevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"--wait-pid {Environment.ProcessId}",
            })?.Dispose();
            ExitApplication();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // Người dùng bấm "No" ở hộp thoại UAC — tiếp tục chạy quyền thường.
        }
    }

    public void ExitApplication()
    {
        _widget?.CloseForExit();
        _app.Shutdown();
    }

    // ---- Cửa sổ ẩn: nhận message của khay hệ thống và phím tắt ---------------------------

    private void CreateHostWindow()
    {
        const int WS_POPUP = unchecked((int)0x80000000);
        const int WS_EX_TOOLWINDOW = 0x00000080;

        _host = new HwndSource(new HwndSourceParameters("TaskLockerHost")
        {
            Width = 0,
            Height = 0,
            WindowStyle = WS_POPUP,
            ExtendedWindowStyle = WS_EX_TOOLWINDOW,
        });
        _host.AddHook(HostWndProc);

        _hotkeys = new HotkeyRegistrar(_host.Handle);

        _trayHIcon = Win32IconProvider.LoadExecutableHIcon(Environment.ProcessPath!, WindowUtilities.SmallIconSize);
        _tray = new TrayIcon(_host.Handle, TrayCallbackMessage, _trayHIcon, "TaskLocker");
        _tray.LeftClick += (_, _) => ToggleWidget();
        _tray.RightClick += (_, _) => ShowTrayMenu();
        _tray.BalloonClick += (_, _) => ShowWidget();
        _tray.TaskbarRecreated += (_, _) => _meter?.OnTaskbarRecreated();
        _tray.Show();
        if (!_tray.IsShown)
        {
            Log.Warn("Không thêm được icon vào khay hệ thống (Explorer chưa sẵn sàng?) — sẽ thử lại khi nhận TaskbarCreated.");
        }
    }

    private nint HostWndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_tray?.HandleMessage((uint)msg, wParam, lParam) == true)
        {
            handled = true;
            return 0;
        }

        // Đổi theme sáng/tối của Windows → ô chỉ số đổi màu chữ theo taskbar.
        if ((uint)msg == WM_SETTINGCHANGE && lParam != 0
            && System.Runtime.InteropServices.Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
        {
            _meter?.OnThemeChanged();
        }

        if (HotkeyRegistrar.TryGetHotkeyId((uint)msg, wParam, out var id))
        {
            handled = true;
            OnHotkey(id);
        }

        return 0;
    }

    private void OnHotkey(int id)
    {
        switch (id)
        {
            case HotkeyCleanId:
                _ = _viewModel?.CleanFromHotkeyAsync();
                break;
            case HotkeyLockId:
                ToggleLockForegroundWindow();
                break;
            case HotkeyToggleId:
                ToggleWidget();
                break;
        }
    }

    private void ToggleWidget()
    {
        if (_widget is { IsVisible: true })
        {
            HideWidget();
        }
        else
        {
            ShowWidget();
        }
    }

    private void ShowTrayMenu()
    {
        if (_tray is null)
        {
            return;
        }

        var settings = _locks.Settings;
        var items = new List<TrayMenuItem>
        {
            new(MenuShow, "Mở TaskLocker", IsDefault: true),
            new(MenuClean, "Dọn dẹp ngay" + Shortcut(settings.Hotkeys.CleanApps)),
            new(MenuBackground, "Dọn tiến trình nền…"),
            TrayMenuItem.Separator,
        };

        var profiles = _locks.ProfileNames;
        for (var i = 0; i < profiles.Count && i < 50; i++)
        {
            items.Add(new TrayMenuItem(MenuProfileBase + i, "Hồ sơ: " + profiles[i], IsChecked: profiles[i] == _locks.ActiveProfile));
        }

        items.Add(TrayMenuItem.Separator);
        items.Add(new TrayMenuItem(MenuAutoStart, "Khởi động cùng Windows", IsChecked: SafeIsAutoStart()));
        if (TaskbarMeterController.IsSupported)
        {
            items.Add(new TrayMenuItem(MenuTaskbarMeter, "Hiện chỉ số trên taskbar", IsChecked: settings.ShowTaskbarMeter));
        }

        items.Add(new TrayMenuItem(MenuElevate, "Khởi động lại với quyền Admin", IsEnabled: !IsElevated));
        items.Add(TrayMenuItem.Separator);
        items.Add(new TrayMenuItem(MenuExit, "Thoát"));

        switch (_tray.ShowMenu(items))
        {
            case MenuShow:
                ShowWidget();
                break;
            case MenuClean:
                _ = _viewModel?.CleanFromHotkeyAsync();
                break;
            case MenuBackground:
                _viewModel?.SelectTab(WidgetTab.Background);
                ShowWidget();
                break;
            case MenuAutoStart:
                if (_viewModel is not null)
                {
                    _viewModel.Settings.AutoStart = !SafeIsAutoStart();
                }

                break;
            case MenuTaskbarMeter:
                if (_viewModel is not null)
                {
                    _viewModel.Settings.ShowTaskbarMeter = !settings.ShowTaskbarMeter;
                }

                break;
            case MenuElevate:
                RestartElevated();
                break;
            case MenuExit:
                ExitApplication();
                break;
            case int profile when profile >= MenuProfileBase && profile - MenuProfileBase < profiles.Count:
                _locks.SwitchProfile(profiles[profile - MenuProfileBase]);
                Notify("TaskLocker", $"Đã chuyển sang hồ sơ \"{_locks.ActiveProfile}\".");
                break;
        }

        static string Shortcut(string hotkey) => string.IsNullOrWhiteSpace(hotkey) ? string.Empty : "\t" + hotkey;
    }

    private static bool SafeIsAutoStart()
    {
        try
        {
            return AutoStartManager.IsEnabled();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    private void UpdateTrayTooltip()
    {
        var count = _locks.GetLockedAppIds().Count;
        _tray?.Update(_trayHIcon, $"TaskLocker — hồ sơ \"{_locks.ActiveProfile}\", {count} app đang khóa");
    }

    // ---- Khóa nhanh cửa sổ đang dùng -----------------------------------------------------

    private void ToggleLockForegroundWindow()
    {
        var foreground = WindowUtilities.GetForegroundWindow();
        if (foreground == 0 || (_widget is not null && foreground == _widget.Handle))
        {
            return;
        }

        var process = _windowSource.GetProcessForWindow(foreground);
        if (process is null || process.ProcessId == Environment.ProcessId
            || SystemCatalog.ExcludedProcesses.Contains(process.ExecutableName))
        {
            Notify("TaskLocker", "Cửa sổ này thuộc Windows — không cần (và không thể) khóa.");
            return;
        }

        var locked = _locks.ToggleLocked(process.ExecutableName);
        var name = process.Description ?? Path.GetFileNameWithoutExtension(process.ExecutableName);
        Notify(locked ? "Đã khóa " + name : "Đã mở khóa " + name,
            locked ? $"{name} sẽ không bị Dọn dẹp (hồ sơ \"{_locks.ActiveProfile}\")."
                   : $"{name} sẽ bị đóng ở lần Dọn dẹp tiếp theo.");
    }

    // ---- Anti-Close Guard ---------------------------------------------------------------

    /// <summary>Chạy BÊN TRONG keyboard hook → phải nhanh. Cache hwnd → AppId 30 giây.</summary>
    private bool IsLockedWindow(nint hwnd)
    {
        var now = Environment.TickCount64;
        if (!_windowAppCache.TryGetValue(hwnd, out var entry) || now - entry.Tick > 30_000)
        {
            var process = _windowSource.GetProcessForWindow(hwnd);
            if (process is null)
            {
                return false;
            }

            entry = (AppIdentity.FromExecutableName(process.ExecutableName),
                process.Description ?? Path.GetFileNameWithoutExtension(process.ExecutableName), now);
            if (_windowAppCache.Count > 256)
            {
                _windowAppCache.Clear();
            }

            _windowAppCache[hwnd] = entry;
        }

        return _locks.IsLocked(entry.AppId);
    }

    private void OnAltF4Blocked(object? sender, nint hwnd)
    {
        // Đang ở trong hook: chỉ xếp lịch thông báo rồi trả về ngay.
        var now = Environment.TickCount64;
        if (now - _lastAltF4NoticeTick < 4000)
        {
            return;
        }

        _lastAltF4NoticeTick = now;
        var name = _windowAppCache.TryGetValue(hwnd, out var entry) ? entry.Name : "Ứng dụng";
        _app.Dispatcher.BeginInvoke(() =>
            Notify("Đã chặn Alt+F4", $"{name} đang được khóa. Mở khóa trong TaskLocker nếu muốn đóng."));
    }

    private void SyncCloseButtonsFromQuickScan(bool force = false)
    {
        if (_guard is null || !_locks.Settings.GuardCloseButton)
        {
            return;
        }

        // Khi widget đang mở, vòng làm mới của widget đã đồng bộ định kỳ rồi.
        if (!force && _widget is { IsVisible: true })
        {
            return;
        }

        var locked = _locks.GetLockedAppIds();
        _guard.SyncCloseButtons(_runningApps.GetRunningApps()
            .Where(a => locked.Contains(a.AppId))
            .SelectMany(a => a.Windows.Select(w => w.Handle)));
    }

    // ---- RAM ----------------------------------------------------------------------------

    private void ScheduleTrim()
    {
        _trimTimer.Stop();
        _trimTimer.Start();
    }

    /// <summary>Gọi khi app sắp sập: trả lại nút X cho các cửa sổ bị làm mờ.</summary>
    public void EmergencyCleanup()
    {
        _meter?.Dispose();
        _guard?.Dispose();
        _tray?.Dispose();
    }

    public void Dispose()
    {
        _guardTimer.Stop();
        _trimTimer.Stop();
        _meter?.Dispose();
        _guard?.Dispose();
        _hotkeys?.Dispose();
        _tray?.Dispose();
        Win32IconProvider.DestroyHIcon(_trayHIcon);
        _host?.Dispose();
    }
}
