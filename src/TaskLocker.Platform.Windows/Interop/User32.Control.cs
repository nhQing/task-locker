using System.Runtime.InteropServices;

namespace TaskLocker.Platform.Windows.Interop;

/// <summary>P/Invoke user32: điều khiển cửa sổ, phím tắt, hook, menu, khay hệ thống.</summary>
internal static unsafe partial class User32
{
    internal const uint WM_NULL = 0x0000;
    internal const uint WM_CLOSE = 0x0010;
    internal const uint WM_CONTEXTMENU = 0x007B;
    internal const uint WM_KEYDOWN = 0x0100;
    internal const uint WM_SYSKEYDOWN = 0x0104;
    internal const uint WM_HOTKEY = 0x0312;
    internal const uint WM_USER = 0x0400;

    internal const uint SC_CLOSE = 0xF060;
    internal const uint MF_BYCOMMAND = 0x0000;
    internal const uint MF_ENABLED = 0x0000;
    internal const uint MF_GRAYED = 0x0001;
    internal const uint MF_STRING = 0x0000;
    internal const uint MF_CHECKED = 0x0008;
    internal const uint MF_SEPARATOR = 0x0800;
    internal const uint MF_DISABLED = 0x0002;

    internal const uint TPM_RIGHTBUTTON = 0x0002;
    internal const uint TPM_NONOTIFY = 0x0080;
    internal const uint TPM_RETURNCMD = 0x0100;
    internal const uint TPM_BOTTOMALIGN = 0x0020;

    internal const int WH_KEYBOARD_LL = 13;
    internal const uint LLKHF_ALTDOWN = 0x20;
    internal const int VK_F4 = 0x73;

    /// <summary>Không lặp WM_HOTKEY khi giữ phím.</summary>
    internal const uint MOD_NOREPEAT = 0x4000;

    internal const uint GA_ROOT = 2;

    internal const uint SWP_NOSIZE = 0x0001;
    internal const uint SWP_NOMOVE = 0x0002;
    internal const uint SWP_NOZORDER = 0x0004;
    internal const uint SWP_NOACTIVATE = 0x0010;
    internal const uint SWP_FRAMECHANGED = 0x0020;

    internal const int SW_RESTORE = 9;
    internal const int SM_CXSMICON = 49;

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    /// <summary>Dữ liệu phím mà WH_KEYBOARD_LL nhận được (lParam trỏ tới struct này).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public nint dwExtraInfo;
    }

    /// <summary>
    /// Đặt message vào hàng đợi của cửa sổ rồi trả về ngay (không chờ xử lý).
    /// Dùng cho WM_CLOSE tới app khác: SendMessage sẽ treo TaskLocker nếu app kia đang hiện hộp thoại modal.
    /// Thất bại với ERROR_ACCESS_DENIED khi UIPI chặn (cửa sổ đích có integrity level cao hơn).
    /// </summary>
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    internal static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    internal static partial nint GetAncestor(nint hwnd, uint gaFlags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetrics(int nIndex);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out POINT lpPoint);

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetMonitorInfo(nint hMonitor, ref MONITORINFO lpmi);

    /// <summary>
    /// Đăng ký message toàn hệ thống theo tên. Dùng để nhận "TaskbarCreated" — Explorer phát message này
    /// sau khi khởi động lại; lúc đó mọi icon khay hệ thống phải được thêm lại.
    /// </summary>
    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterWindowMessage(string lpString);

    // ---- Phím tắt toàn cục --------------------------------------------------------

    /// <summary>
    /// Đăng ký phím tắt toàn hệ thống; WM_HOTKEY được gửi tới <paramref name="hWnd"/>.
    /// Thất bại với ERROR_HOTKEY_ALREADY_REGISTERED (1409) nếu app khác đã giữ tổ hợp này.
    /// </summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterHotKey(nint hWnd, int id);

    // ---- Low-level keyboard hook -------------------------------------------------

    /// <summary>
    /// Cài hook bàn phím mức thấp (toàn hệ thống). Hook LL không cần inject DLL: Windows gọi callback
    /// ngay trên thread đã cài hook, nên thread đó BẮT BUỘC có vòng lặp message (UI thread WPF).
    /// Callback phải trả về nhanh (&lt; LowLevelHooksTimeout ~300ms) nếu không Windows sẽ gỡ hook.
    /// </summary>
    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    internal static partial nint SetWindowsHookEx(int idHook, delegate* unmanaged<int, nint, nint, nint> lpfn, nint hmod, uint dwThreadId);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnhookWindowsHookEx(nint hhk);

    [LibraryImport("user32.dll")]
    internal static partial nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    // ---- Menu ----------------------------------------------------------------------

    /// <summary>
    /// Lấy system menu (menu khi bấm chuột phải thanh tiêu đề) của cửa sổ — kể cả cửa sổ của tiến trình khác.
    /// bRevert = true: khôi phục menu gốc.
    /// </summary>
    [LibraryImport("user32.dll")]
    internal static partial nint GetSystemMenu(nint hWnd, [MarshalAs(UnmanagedType.Bool)] bool bRevert);

    /// <summary>
    /// Bật/tắt một mục menu. Làm mờ SC_CLOSE trong system menu sẽ vô hiệu nút X và Alt+F4
    /// của cửa sổ dùng khung chuẩn (DefWindowProc kiểm tra trạng thái này trước khi đóng).
    /// </summary>
    [LibraryImport("user32.dll")]
    internal static partial int EnableMenuItem(nint hMenu, uint uIDEnableItem, uint uEnable);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AppendMenu(nint hMenu, uint uFlags, nuint uIDNewItem, string? lpNewItem);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetMenuDefaultItem(nint hMenu, uint uItem, uint fByPos);

    /// <summary>Hiện menu popup. Với TPM_RETURNCMD trả về ID mục được chọn (0 = huỷ).</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int TrackPopupMenuEx(nint hMenu, uint uFlags, int x, int y, nint hwnd, nint lptpm);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyMenu(nint hMenu);
}
