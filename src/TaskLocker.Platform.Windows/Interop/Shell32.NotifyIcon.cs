using System.Runtime.InteropServices;

namespace TaskLocker.Platform.Windows.Interop;

internal static unsafe partial class Shell32
{
    internal const uint NIM_ADD = 0;
    internal const uint NIM_MODIFY = 1;
    internal const uint NIM_DELETE = 2;
    internal const uint NIM_SETVERSION = 4;

    internal const uint NIF_MESSAGE = 0x01;
    internal const uint NIF_ICON = 0x02;
    internal const uint NIF_TIP = 0x04;
    internal const uint NIF_INFO = 0x10;
    internal const uint NIF_SHOWTIP = 0x80;

    internal const uint NIIF_INFO = 0x01;
    internal const uint NIIF_WARNING = 0x02;

    /// <summary>
    /// Phiên bản hành vi Vista+: lParam của callback = (LOWORD sự kiện, HIWORD id icon);
    /// click trái phát NIN_SELECT, click phải phát WM_CONTEXTMENU.
    /// </summary>
    internal const uint NOTIFYICON_VERSION_4 = 4;

    internal const uint NIN_SELECT = User32.WM_USER + 0;
    internal const uint NIN_KEYSELECT = User32.WM_USER + 1;
    internal const uint NIN_BALLOONUSERCLICK = User32.WM_USER + 5;

    /// <summary>Struct NOTIFYICONDATAW đầy đủ (Vista+). Chuỗi là mảng ký tự cố định, không phải con trỏ.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        public fixed char szTip[128];
        public uint dwState;
        public uint dwStateMask;
        public fixed char szInfo[256];
        public uint uVersion; // union với uTimeout
        public fixed char szInfoTitle[64];
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Shell_NotifyIcon(uint dwMessage, NOTIFYICONDATAW* lpData);
}
