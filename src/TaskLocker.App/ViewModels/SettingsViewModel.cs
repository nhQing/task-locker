using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Reflection;
using System.Windows.Input;
using TaskLocker.App.Infrastructure;
using TaskLocker.Core.Models;
using TaskLocker.Core.Services;
using TaskLocker.Platform.Windows.SystemInfo;

namespace TaskLocker.App.ViewModels;

/// <summary>Tab "Cài đặt". Mỗi thay đổi được lưu ngay.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly LockService _locks;
    private readonly IAppShell _shell;
    private string _hotkeyClean;
    private string _hotkeyLock;
    private string _hotkeyToggle;
    private string _hotkeyStatus = string.Empty;
    private string _newProfileName = string.Empty;
    private string _profileMessage = string.Empty;
    private string _autoStartError = string.Empty;

    public SettingsViewModel(LockService locks, IAppShell shell)
    {
        _locks = locks;
        _shell = shell;
        _hotkeyClean = S.Hotkeys.CleanApps;
        _hotkeyLock = S.Hotkeys.LockActiveWindow;
        _hotkeyToggle = S.Hotkeys.ToggleWidget;

        ApplyHotkeysCommand = new RelayCommand(ApplyHotkeys);
        AddProfileCommand = new RelayCommand(() => RunProfileAction(() => _locks.AddProfile(NewProfileName, copyCurrentLocks: true), "Đã tạo hồ sơ mới (sao chép danh sách khóa hiện tại)."));
        RenameProfileCommand = new RelayCommand(() => RunProfileAction(() => _locks.RenameActiveProfile(NewProfileName), "Đã đổi tên hồ sơ."));
        DeleteProfileCommand = new RelayCommand(() => RunProfileAction(_locks.DeleteActiveProfile, "Đã xóa hồ sơ."), () => _locks.ProfileNames.Count > 1);
        RestartElevatedCommand = new RelayCommand(_shell.RestartElevated, () => !_shell.IsElevated);
        OpenSettingsFolderCommand = new RelayCommand(() =>
            Process.Start(new ProcessStartInfo(_shell.SettingsFolder) { UseShellExecute = true })?.Dispose());
        ExitCommand = new RelayCommand(_shell.ExitApplication);
    }

    private AppSettings S => _locks.Settings;

    public bool AlwaysOnTop
    {
        get => S.AlwaysOnTop;
        set { S.AlwaysOnTop = value; Save(); }
    }

    public bool ShowTaskbarMeter
    {
        get => S.ShowTaskbarMeter;
        set { S.ShowTaskbarMeter = value; Save(); _shell.ApplyTaskbarMeter(); }
    }

    public string TaskbarMeterStatus => _shell.TaskbarMeterStatus;

    public bool TaskbarMeterSupported => _shell.TaskbarMeterSupported;

    public void RefreshTaskbarMeterStatus() => OnPropertyChanged(nameof(TaskbarMeterStatus));

    public bool ConfirmBeforeCleanup
    {
        get => S.ConfirmBeforeCleanup;
        set { S.ConfirmBeforeCleanup = value; Save(); }
    }

    public bool GuardAltF4
    {
        get => S.GuardAltF4;
        set { S.GuardAltF4 = value; Save(); _shell.ApplyGuard(); }
    }

    public bool GuardCloseButton
    {
        get => S.GuardCloseButton;
        set { S.GuardCloseButton = value; Save(); _shell.ApplyGuard(); }
    }

    public bool HotkeyCleansBackground
    {
        get => S.HotkeyCleansBackground;
        set { S.HotkeyCleansBackground = value; Save(); }
    }

    public bool BackgroundIncludeConsolePrograms
    {
        get => S.BackgroundIncludeConsolePrograms;
        set { S.BackgroundIncludeConsolePrograms = value; Save(); }
    }

    public int CloseTimeoutSeconds
    {
        get => S.CloseTimeoutSeconds;
        set { S.CloseTimeoutSeconds = Math.Clamp(value, 2, 60); Save(); }
    }

    public bool AutoStart
    {
        get => AutoStartManager.IsEnabled();
        set
        {
            try
            {
                if (value)
                {
                    AutoStartManager.Enable(Environment.ProcessPath!);
                }
                else
                {
                    AutoStartManager.Disable();
                }

                AutoStartError = string.Empty;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                AutoStartError = "Không ghi được registry: " + ex.Message;
            }

            OnPropertyChanged();
        }
    }

    public string AutoStartError { get => _autoStartError; private set => SetProperty(ref _autoStartError, value); }

    public string HotkeyClean { get => _hotkeyClean; set => SetProperty(ref _hotkeyClean, value); }
    public string HotkeyLock { get => _hotkeyLock; set => SetProperty(ref _hotkeyLock, value); }
    public string HotkeyToggle { get => _hotkeyToggle; set => SetProperty(ref _hotkeyToggle, value); }
    public string HotkeyStatus { get => _hotkeyStatus; private set => SetProperty(ref _hotkeyStatus, value); }

    public string NewProfileName { get => _newProfileName; set => SetProperty(ref _newProfileName, value); }
    public string ProfileMessage { get => _profileMessage; private set => SetProperty(ref _profileMessage, value); }

    public bool IsElevated => _shell.IsElevated;

    public string ElevationText => _shell.IsElevated
        ? "Đang chạy với quyền Admin — điều khiển được cả app chạy Admin."
        : "Đang chạy quyền thường — app chạy Admin sẽ không đóng được.";

    public string VersionText =>
        "TaskLocker " + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");

    public ICommand ApplyHotkeysCommand { get; }
    public ICommand AddProfileCommand { get; }
    public ICommand RenameProfileCommand { get; }
    public ICommand DeleteProfileCommand { get; }
    public ICommand RestartElevatedCommand { get; }
    public ICommand OpenSettingsFolderCommand { get; }
    public ICommand ExitCommand { get; }

    /// <summary>Hiển thị trạng thái phím tắt sau khi app đăng ký lúc khởi động.</summary>
    public void ShowHotkeyStatus(IReadOnlyDictionary<string, string> statuses) =>
        HotkeyStatus = string.Join("  ·  ", statuses.Select(kv => $"{kv.Key}: {kv.Value}"));

    private void ApplyHotkeys()
    {
        var invalid = new List<string>();
        foreach (var (name, text) in new[] { ("Dọn dẹp", HotkeyClean), ("Khóa nhanh", HotkeyLock), ("Hiện/ẩn", HotkeyToggle) })
        {
            if (!string.IsNullOrWhiteSpace(text) && !HotkeyGesture.TryParse(text, out _))
            {
                invalid.Add(name);
            }
        }

        if (invalid.Count > 0)
        {
            HotkeyStatus = "Sai cú pháp: " + string.Join(", ", invalid) + ". Ví dụ đúng: Ctrl+Alt+X, Ctrl+Shift+F9.";
            return;
        }

        S.Hotkeys.CleanApps = Normalize(HotkeyClean);
        S.Hotkeys.LockActiveWindow = Normalize(HotkeyLock);
        S.Hotkeys.ToggleWidget = Normalize(HotkeyToggle);
        HotkeyClean = S.Hotkeys.CleanApps;
        HotkeyLock = S.Hotkeys.LockActiveWindow;
        HotkeyToggle = S.Hotkeys.ToggleWidget;
        Save();
        ShowHotkeyStatus(_shell.ApplyHotkeys());

        static string Normalize(string text) =>
            HotkeyGesture.TryParse(text, out var g) ? g.ToString() : string.Empty;
    }

    private void RunProfileAction(Action action, string success)
    {
        try
        {
            action();
            ProfileMessage = success;
            NewProfileName = string.Empty;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ProfileMessage = ex.Message.Split(" (Parameter")[0];
        }
    }

    private void Save([CallerMemberName] string? propertyName = null)
    {
        _locks.SaveSettings();
        OnPropertyChanged(propertyName);
    }
}
