namespace TaskLocker.Core.Filtering;

/// <summary>
/// Danh mục tiến trình/window class của hệ thống mà TaskLocker không bao giờ hiển thị hay đụng vào.
/// So sánh tên tiến trình không phân biệt hoa thường.
/// </summary>
public static class SystemCatalog
{
    /// <summary>
    /// Tiến trình TỐI QUAN TRỌNG: kill sẽ làm treo/crash/đăng xuất Windows.
    /// Danh sách cứng — mọi đường kill (Force Kill app, dọn nền) đều kiểm tra lại danh sách này.
    /// </summary>
    public static readonly IReadOnlySet<string> CriticalProcesses = Set(
        "System", "Idle", "Registry", "Memory Compression", "Secure System",
        "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe",
        "lsass.exe", "LsaIso.exe", "svchost.exe", "dwm.exe", "fontdrvhost.exe",
        "explorer.exe", "sihost.exe", "ctfmon.exe", "taskhostw.exe", "userinit.exe",
        "RuntimeBroker.exe", "dllhost.exe", "conhost.exe", "audiodg.exe", "spoolsv.exe",
        "WUDFHost.exe", "SgrmBroker.exe", "smartscreen.exe",
        "MsMpEng.exe", "NisSrv.exe", "SecurityHealthService.exe", "SecurityHealthSystray.exe",
        "LogonUI.exe", "LockApp.exe", "consent.exe");

    /// <summary>Tiến trình shell có cửa sổ nhưng không phải "ứng dụng" của người dùng.</summary>
    public static readonly IReadOnlySet<string> ShellProcesses = Set(
        // Khung app UWP. Nếu đã phân giải được app thật bên trong thì snapshot mang PID của app thật;
        // còn lại ApplicationFrameHost nghĩa là KHÔNG xác định được → an toàn nhất là bỏ qua.
        "ApplicationFrameHost.exe",
        "TextInputHost.exe",            // Bàn phím ảo / emoji panel
        "ShellExperienceHost.exe",      // Action center, lịch trên taskbar
        "StartMenuExperienceHost.exe",
        "ShellHost.exe",                // Quick Settings (Win11)
        "SearchHost.exe", "SearchApp.exe", "SearchUI.exe",
        "Widgets.exe", "WidgetBoard.exe", "WidgetService.exe",
        "SystemSettingsAdminFlows.exe", "SystemSettingsBroker.exe",
        "UserOOBEBroker.exe", "backgroundTaskHost.exe", "CrossDeviceResume.exe");

    /// <summary>Tiến trình bị loại khỏi danh sách ứng dụng (có cửa sổ). Lưu ý: gồm cả explorer.exe → File Explorer bị ẩn.</summary>
    public static readonly IReadOnlySet<string> ExcludedProcesses = Union(CriticalProcesses, ShellProcesses);

    /// <summary>
    /// Tiến trình chạy nền của driver/phần cứng/bộ gõ: nằm ngoài C:\Windows nhưng kill sẽ làm hỏng
    /// touchpad, âm thanh, phím chức năng, hoặc gõ tiếng Việt.
    /// </summary>
    public static readonly IReadOnlySet<string> DriverAndInputProcesses = Set(
        // Bộ gõ tiếng Việt — kill là mất gõ dấu ngay lập tức.
        "UniKeyNT.exe", "UniKey.exe", "EVKey64.exe", "EVKey32.exe", "EVKey.exe", "OpenKey64.exe", "OpenKey.exe",
        // Console host của Windows Terminal.
        "OpenConsole.exe",
        // Âm thanh
        "RtkAudUService64.exe", "RAVBg64.exe", "RAVCpl64.exe", "RtkNGUI64.exe", "Dax3API.exe", "WavesSvc64.exe",
        "MaxxAudioPro.exe", "NahimicSvc64.exe", "NahimicSvc32.exe",
        // Đồ hoạ
        "igfxEM.exe", "igfxHK.exe", "igfxTray.exe", "igfxCUIService.exe", "IntelGraphicsSoftware.exe",
        "NVDisplay.Container.exe", "nvcontainer.exe", "NVIDIA Web Helper.exe", "nvsphelper64.exe",
        "AMDRSServ.exe", "atieclxx.exe", "atiesrxx.exe", "amdow.exe", "AMDRSSrcExt.exe",
        // Touchpad / bàn phím / nguồn
        "SynTPEnh.exe", "SynTPHelper.exe", "ETDCtrl.exe", "ETDCtrlHelper.exe", "ETDTouch.exe",
        "dptf_helper.exe", "esif_assist_64.exe", "ibtsiva.exe", "HControl.exe", "HControlUser.exe",
        "AsusOSD.exe", "LenovoVantageService.exe", "Lenovo.Modern.ImController.exe",
        // Bluetooth / Wi-Fi
        "BTDevManager.exe", "WirelessKB850NotificationService.exe");

    /// <summary>
    /// Hạ tầng chạy ngầm mà kill sẽ làm hỏng phiên làm việc khác: máy ảo WSL (mất dữ liệu trong Linux),
    /// Docker engine, bàn phím cảm ứng.
    /// </summary>
    public static readonly IReadOnlySet<string> InfrastructureProcesses = Set(
        "wsl.exe", "wslhost.exe", "wslrelay.exe", "wslservice.exe", "wslg.exe", "vmmem", "vmmemWSL", "vmcompute.exe",
        "com.docker.backend.exe", "com.docker.build.exe", "com.docker.service", "com.docker.dev-envs.exe",
        "TabTip.exe", "TabTip32.exe");

    /// <summary>Tiến trình nền được bảo vệ mặc định khi dọn nền.</summary>
    public static readonly IReadOnlySet<string> BackgroundProtectedProcesses =
        Union(Union(ExcludedProcesses, DriverAndInputProcesses), InfrastructureProcesses);

    /// <summary>
    /// Thư mục (một phần đường dẫn) của phần mềm bảo mật, driver phần cứng và hạ tầng.
    /// Tiến trình có exe nằm dưới các thư mục này luôn được bảo vệ khi dọn nền.
    /// </summary>
    public static readonly IReadOnlyList<string> ProtectedDirectoryFragments =
    [
        @"\Windows Defender\", @"\Windows Defender Advanced Threat Protection\", @"\Windows Security\",
        @"\Microsoft Security Client\", @"\microsoft shared\ink\",
        @"\Program Files\WSL\", @"\Docker\Docker\resources\",
        @"\NVIDIA Corporation\", @"\Realtek\", @"\Intel\", @"\AMD\", @"\ATI Technologies\",
        @"\ASUS\", @"\Synaptics\", @"\Elantech\", @"\Dolby\", @"\Waves\", @"\Lenovo\", @"\Dell\",
        @"\HP\", @"\Logitech\", @"\LGHUB\", @"\Razer\", @"\MSI\", @"\Acer\",
    ];

    /// <summary>
    /// "Trình khởi chạy": tiến trình hệ thống là cha của app do NGƯỜI DÙNG mở (Start menu, Run key,
    /// terminal...). Con của chúng KHÔNG được coi là "con của hệ thống".
    /// </summary>
    public static readonly IReadOnlySet<string> LauncherProcesses = Set(
        "explorer.exe", "svchost.exe", "sihost.exe", "taskhostw.exe", "userinit.exe", "winlogon.exe",
        "services.exe", "wininit.exe", "RuntimeBroker.exe", "dllhost.exe", "rundll32.exe",
        "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe", "OpenConsole.exe", "wscript.exe", "cscript.exe");

    public static bool IsInProtectedDirectory(string? path) =>
        path is not null && ProtectedDirectoryFragments.Any(f => path.Contains(f, StringComparison.OrdinalIgnoreCase));

    /// <summary>Window class của shell (desktop, taskbar, Alt+Tab, Task View...).</summary>
    public static readonly IReadOnlySet<string> ExcludedWindowClasses = new HashSet<string>(StringComparer.Ordinal)
    {
        "Progman",                              // Desktop
        "WorkerW",                              // Desktop wallpaper worker
        "Shell_TrayWnd",                        // Taskbar chính
        "Shell_SecondaryTrayWnd",               // Taskbar màn hình phụ
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",  // Khay ẩn icon (Win11)
        "XamlExplorerHostIslandWindow",         // Alt+Tab / Task View (Win11)
        "MultitaskingViewFrame",                // Alt+Tab (Win10)
        "ForegroundStaging",
        "Windows.UI.Core.CoreWindow",           // CoreWindow UWP đứng lẻ (không có khung)
        "Xaml_WindowedPopupClass",
    };

    private static HashSet<string> Set(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> Union(IReadOnlySet<string> a, IReadOnlySet<string> b)
    {
        var result = new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
        result.UnionWith(b);
        return result;
    }
}
