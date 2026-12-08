using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Shell;

/// <summary>Một mục trong menu chuột phải của icon khay.</summary>
public sealed record TrayMenuItem(int Id, string Text, bool IsChecked = false, bool IsDefault = false, bool IsEnabled = true)
{
    public static TrayMenuItem Separator { get; } = new(0, string.Empty);
    public bool IsSeparator => Id == 0;
}

/// <summary>
/// Icon khay hệ thống (Shell_NotifyIcon) viết tay — không kéo theo WinForms (~+8MB RAM).
/// Chủ sở hữu cung cấp một HWND và chuyển mọi message của HWND đó vào <see cref="HandleMessage"/>.
/// </summary>
public sealed unsafe class TrayIcon : IDisposable
{
    private const uint IconId = 1;

    private readonly nint _hwnd;
    private readonly uint _callbackMessage;
    private readonly uint _taskbarCreatedMessage;
    private nint _hIcon;
    private string _tooltip;
    private bool _added;

    /// <param name="hwnd">Cửa sổ nhận sự kiện (nên là cửa sổ thường, ẩn — không phải message-only,
    /// vì menu popup cần SetForegroundWindow lên nó).</param>
    /// <param name="callbackMessage">Message riêng để shell báo sự kiện chuột (ví dụ WM_APP + 1).</param>
    /// <param name="hIcon">HICON — người gọi giữ quyền sở hữu.</param>
    /// <param name="tooltip">Chữ hiện khi rê chuột (tối đa 127 ký tự).</param>
    public TrayIcon(nint hwnd, uint callbackMessage, nint hIcon, string tooltip)
    {
        _hwnd = hwnd;
        _callbackMessage = callbackMessage;
        _hIcon = hIcon;
        _tooltip = tooltip;
        _taskbarCreatedMessage = User32.RegisterWindowMessage("TaskbarCreated");
    }

    /// <summary>Icon đã được thêm vào khay thành công.</summary>
    public bool IsShown => _added;

    public event EventHandler? LeftClick;
    public event EventHandler? RightClick;
    public event EventHandler? BalloonClick;

    /// <summary>Explorer vừa khởi động lại (icon khay đã được thêm lại) — taskbar là cửa sổ mới.</summary>
    public event EventHandler? TaskbarRecreated;

    public void Show()
    {
        var data = CreateData(Shell32.NIF_MESSAGE | Shell32.NIF_ICON | Shell32.NIF_TIP | Shell32.NIF_SHOWTIP);
        _added = Shell32.Shell_NotifyIcon(Shell32.NIM_ADD, &data);
        if (_added)
        {
            data.uVersion = Shell32.NOTIFYICON_VERSION_4;
            Shell32.Shell_NotifyIcon(Shell32.NIM_SETVERSION, &data);
        }
    }

    public void Update(nint hIcon, string tooltip)
    {
        _hIcon = hIcon;
        _tooltip = tooltip;
        if (!_added)
        {
            return;
        }

        var data = CreateData(Shell32.NIF_ICON | Shell32.NIF_TIP | Shell32.NIF_SHOWTIP);
        Shell32.Shell_NotifyIcon(Shell32.NIM_MODIFY, &data);
    }

    /// <summary>Hiện thông báo (Windows hiển thị dưới dạng toast).</summary>
    public void ShowBalloon(string title, string text, bool warning = false)
    {
        if (!_added)
        {
            return;
        }

        var data = CreateData(Shell32.NIF_INFO);
        Copy(title, data.szInfoTitle, 64);
        Copy(text, data.szInfo, 256);
        data.dwInfoFlags = warning ? Shell32.NIIF_WARNING : Shell32.NIIF_INFO;
        Shell32.Shell_NotifyIcon(Shell32.NIM_MODIFY, &data);
    }

    /// <summary>Gọi từ window procedure của <c>hwnd</c>. Trả về true nếu message đã được xử lý.</summary>
    public bool HandleMessage(uint msg, nint wParam, nint lParam)
    {
        // Explorer khởi động lại (crash / restart) → mọi icon khay biến mất, phải thêm lại.
        if (msg == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
        {
            _added = false;
            Show();
            TaskbarRecreated?.Invoke(this, EventArgs.Empty);
            return true;
        }

        if (msg != _callbackMessage)
        {
            return false;
        }

        // NOTIFYICON_VERSION_4: LOWORD(lParam) = sự kiện.
        var evt = (uint)(lParam & 0xFFFF);
        switch (evt)
        {
            case Shell32.NIN_SELECT or Shell32.NIN_KEYSELECT:
                LeftClick?.Invoke(this, EventArgs.Empty);
                break;
            case User32.WM_CONTEXTMENU:
                RightClick?.Invoke(this, EventArgs.Empty);
                break;
            case Shell32.NIN_BALLOONUSERCLICK:
                BalloonClick?.Invoke(this, EventArgs.Empty);
                break;
        }

        return true;
    }

    /// <summary>
    /// Hiện menu native tại vị trí con trỏ và trả về Id mục được chọn (null nếu huỷ).
    /// Win11 tự vẽ menu này bo góc, theo theme sáng/tối của hệ thống.
    /// </summary>
    public int? ShowMenu(IReadOnlyList<TrayMenuItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var hMenu = User32.CreatePopupMenu();
        if (hMenu == 0)
        {
            return null;
        }

        try
        {
            foreach (var item in items)
            {
                if (item.IsSeparator)
                {
                    User32.AppendMenu(hMenu, User32.MF_SEPARATOR, 0, null);
                    continue;
                }

                var flags = User32.MF_STRING
                    | (item.IsChecked ? User32.MF_CHECKED : 0)
                    | (item.IsEnabled ? 0 : User32.MF_GRAYED);
                User32.AppendMenu(hMenu, flags, (nuint)item.Id, item.Text);
                if (item.IsDefault)
                {
                    User32.SetMenuDefaultItem(hMenu, (uint)item.Id, 0);
                }
            }

            User32.GetCursorPos(out var point);

            // Bắt buộc theo tài liệu Shell_NotifyIcon: đưa cửa sổ chủ lên foreground trước khi TrackPopupMenu,
            // nếu không menu sẽ không tự đóng khi click ra ngoài. PostMessage(WM_NULL) sau đó để
            // menu đóng đúng ở lần click kế tiếp.
            User32.SetForegroundWindow(_hwnd);
            var command = User32.TrackPopupMenuEx(
                hMenu,
                User32.TPM_RETURNCMD | User32.TPM_NONOTIFY | User32.TPM_RIGHTBUTTON | User32.TPM_BOTTOMALIGN,
                point.X,
                point.Y,
                _hwnd,
                0);
            User32.PostMessage(_hwnd, User32.WM_NULL, 0, 0);

            return command > 0 ? command : null;
        }
        finally
        {
            User32.DestroyMenu(hMenu);
        }
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = CreateData(0);
            Shell32.Shell_NotifyIcon(Shell32.NIM_DELETE, &data);
            _added = false;
        }
    }

    private Shell32.NOTIFYICONDATAW CreateData(uint flags)
    {
        var data = new Shell32.NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(Shell32.NOTIFYICONDATAW),
            hWnd = _hwnd,
            uID = IconId,
            uFlags = flags,
            uCallbackMessage = _callbackMessage,
            hIcon = _hIcon,
        };
        Copy(_tooltip, data.szTip, 128);
        return data;
    }

    /// <summary>Chép chuỗi vào mảng ký tự cố định, cắt bớt và luôn kết thúc bằng '\0'.</summary>
    private static void Copy(string value, char* destination, int capacity)
    {
        var length = Math.Min(value.Length, capacity - 1);
        value.AsSpan(0, length).CopyTo(new Span<char>(destination, capacity));
        destination[length] = '\0';
    }
}
