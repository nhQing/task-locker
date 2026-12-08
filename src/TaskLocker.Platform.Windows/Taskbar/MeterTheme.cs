using Microsoft.Win32;
using TaskLocker.Core.Monitoring;

namespace TaskLocker.Platform.Windows.Taskbar;

/// <summary>Theme của ô chỉ số: theo theme sáng/tối của taskbar (theme hệ thống, không phải theme app).</summary>
/// <param name="OpaqueBackground">Phương án dự phòng: vẽ nền đặc thay vì trong suốt.</param>
public sealed record MeterTheme(bool IsLight, bool OpaqueBackground)
{
    /// <summary>Đọc HKCU\…\Themes\Personalize\SystemUsesLightTheme (taskbar theo theme hệ thống).</summary>
    public static MeterTheme FromSystem(bool opaqueBackground)
    {
        var light = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            light = key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Không đọc được → mặc định theme tối (mặc định của Windows 11).
        }

        return new MeterTheme(light, opaqueBackground);
    }

    /// <summary>Màu chữ theo vai trò, dạng 0xRRGGBB.</summary>
    internal uint ColorFor(MeterTone tone) => (tone, IsLight) switch
    {
        (MeterTone.Label, false) => 0xB8B8B8,
        (MeterTone.Label, true) => 0x5C5C5C,
        (MeterTone.Locked, false) => 0xFFD43B,
        (MeterTone.Locked, true) => 0x9A6700,
        (MeterTone.Warning, false) => 0xFF9F43,
        (MeterTone.Warning, true) => 0xC25E00,
        (MeterTone.Critical, false) => 0xFF6B6B,
        (MeterTone.Critical, true) => 0xC42B1C,
        (_, false) => 0xFFFFFF,
        (_, true) => 0x1A1A1A,
    };

    /// <summary>Nền đặc của ô (chỉ dùng khi <see cref="OpaqueBackground"/>).</summary>
    internal uint Background => IsLight ? 0xF3F3F3u : 0x202020u;

    internal uint TooltipBackground => IsLight ? 0xF9F9F9u : 0x2B2B2Bu;
}
