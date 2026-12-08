using System.Diagnostics.CodeAnalysis;

namespace TaskLocker.Core.Models;

/// <summary>
/// Toàn bộ cấu hình người dùng, được lưu ra JSON. Các property có setter để serializer dùng;
/// luôn gọi <see cref="Normalize"/> sau khi đọc từ đĩa.
/// </summary>
[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "DTO cho JSON")]
[SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "DTO cho JSON")]
public sealed class AppSettings
{
    public const string DefaultProfileName = "Mặc định";
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>Hồ sơ đang dùng (Workspace Profile).</summary>
    public string ActiveProfile { get; set; } = DefaultProfileName;

    /// <summary>Tên hồ sơ → danh sách AppId bị khóa trong hồ sơ đó.</summary>
    public Dictionary<string, List<string>> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        [DefaultProfileName] = [],
    };

    public HotkeySettings Hotkeys { get; set; } = new();

    public bool AlwaysOnTop { get; set; } = true;

    /// <summary>Hiện ô chỉ số (RAM, CPU, app, ổ cứng) trên taskbar Windows 11, cạnh ô thời tiết.</summary>
    public bool ShowTaskbarMeter { get; set; } = true;

    public bool ConfirmBeforeCleanup { get; set; } = true;

    /// <summary>Chặn Alt+F4 khi cửa sổ đang active thuộc app đã khóa.</summary>
    public bool GuardAltF4 { get; set; } = true;

    /// <summary>Làm mờ nút X (SC_CLOSE) trên cửa sổ app đã khóa. Chỉ hiệu quả với app dùng khung chuẩn Windows.</summary>
    public bool GuardCloseButton { get; set; }

    /// <summary>Phím tắt "Dọn dẹp" dọn luôn cả tiến trình nền.</summary>
    public bool HotkeyCleansBackground { get; set; }

    /// <summary>
    /// Dọn cả chương trình dòng lệnh chạy nền (node, python, dotnet...). Mặc định tắt: đó thường là
    /// dev server / tác vụ người dùng chủ động chạy.
    /// </summary>
    public bool BackgroundIncludeConsolePrograms { get; set; }

    /// <summary>Thời gian chờ app tự đóng sau WM_CLOSE (giây).</summary>
    public int CloseTimeoutSeconds { get; set; } = 8;

    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }
    public double? WidgetHeight { get; set; }

    /// <summary>Sửa dữ liệu thiếu/sai sau khi đọc file (người dùng có thể đã sửa tay).</summary>
    public void Normalize()
    {
        var profiles = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, apps) in Profiles ?? [])
        {
            if (string.IsNullOrWhiteSpace(name) || profiles.ContainsKey(name.Trim()))
            {
                continue;
            }

            profiles[name.Trim()] = (apps ?? [])
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(AppIdentity.FromExecutableName)
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        if (profiles.Count == 0)
        {
            profiles[DefaultProfileName] = [];
        }

        Profiles = profiles;
        if (string.IsNullOrWhiteSpace(ActiveProfile) || !Profiles.ContainsKey(ActiveProfile))
        {
            ActiveProfile = Profiles.Keys.First();
        }
        else
        {
            // Lấy đúng cách viết hoa của key đang lưu.
            ActiveProfile = Profiles.Keys.First(k => string.Equals(k, ActiveProfile, StringComparison.OrdinalIgnoreCase));
        }

        Hotkeys ??= new HotkeySettings();
        CloseTimeoutSeconds = Math.Clamp(CloseTimeoutSeconds, 2, 60);
        Version = CurrentVersion;
    }
}

/// <summary>Phím tắt dạng chuỗi ("Ctrl+Alt+X"); chuỗi rỗng = tắt phím tắt đó.</summary>
public sealed class HotkeySettings
{
    public string CleanApps { get; set; } = "Ctrl+Alt+X";
    public string LockActiveWindow { get; set; } = "Ctrl+Alt+L";
    public string ToggleWidget { get; set; } = "Ctrl+Alt+T";
}
