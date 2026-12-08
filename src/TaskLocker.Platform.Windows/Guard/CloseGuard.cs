using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Guard;

/// <summary>
/// "Anti-Close Guard": bảo vệ cửa sổ của app đã khóa khỏi bị đóng nhầm.
/// <list type="bullet">
///   <item><b>Chặn Alt+F4</b> bằng low-level keyboard hook: khi Alt+F4 được nhấn mà cửa sổ foreground
///   thuộc app đã khóa, phím bị nuốt trước khi tới app. Hoạt động với MỌI app (kể cả Chrome, VS Code),
///   không cần inject DLL.</item>
///   <item><b>Làm mờ nút X</b> bằng cách vô hiệu SC_CLOSE trong system menu. Chỉ hiệu quả với cửa sổ
///   dùng khung chuẩn Windows (Notepad, Office, Explorer...). App tự vẽ thanh tiêu đề (Chrome, VS Code,
///   Electron) bỏ qua trạng thái này.</item>
/// </list>
/// Phải tạo và dùng trên UI thread (thread có vòng lặp message).
/// </summary>
public sealed unsafe class CloseGuard : IDisposable
{
    // Hook LL chỉ nhận con trỏ hàm tĩnh → cần một tham chiếu tĩnh tới instance đang hoạt động.
    private static CloseGuard? s_active;

    private readonly Func<nint, bool> _isLockedWindow;
    private readonly HashSet<nint> _disabledCloseButtons = [];
    private readonly string? _stateFile;
    private nint _hook;

    /// <param name="isLockedWindow">Trả về true nếu cửa sổ top-level thuộc app đang khóa. Phải chạy nhanh (&lt;50ms).</param>
    /// <param name="stateFile">
    /// File ghi lại các cửa sổ đang bị làm mờ nút X. Nếu TaskLocker bị kill đột ngột (End task), lần khởi động
    /// sau sẽ đọc file này để trả lại nút X cho các cửa sổ đó.
    /// </param>
    public CloseGuard(Func<nint, bool> isLockedWindow, string? stateFile = null)
    {
        ArgumentNullException.ThrowIfNull(isLockedWindow);
        _isLockedWindow = isLockedWindow;
        _stateFile = stateFile;
        RecoverFromPreviousSession();
    }

    /// <summary>Phát ra (trên UI thread, bên trong hook) khi một lần Alt+F4 bị chặn. Handler phải trả về ngay.</summary>
    public event EventHandler<nint>? AltF4Blocked;

    public bool IsAltF4GuardActive => _hook != 0;

    /// <summary>Bật/tắt chặn Alt+F4. Trả về false nếu không cài được hook.</summary>
    public bool SetAltF4Guard(bool enabled)
    {
        if (!enabled)
        {
            RemoveHook();
            return true;
        }

        if (_hook != 0)
        {
            return true;
        }

        s_active = this;
        _hook = User32.SetWindowsHookEx(User32.WH_KEYBOARD_LL, &KeyboardHookProc, Kernel32.GetModuleHandle(null), 0);
        return _hook != 0;
    }

    /// <summary>
    /// Đồng bộ trạng thái nút X: làm mờ trên <paramref name="lockedWindows"/>, khôi phục các cửa sổ khác
    /// đã bị làm mờ trước đó. Gọi lại mỗi lần làm mới danh sách (cửa sổ mới mở cần được áp dụng).
    /// </summary>
    public void SyncCloseButtons(IEnumerable<nint> lockedWindows)
    {
        ArgumentNullException.ThrowIfNull(lockedWindows);
        var target = lockedWindows.ToHashSet();
        var before = _disabledCloseButtons.Count;
        var changed = false;

        foreach (var hwnd in _disabledCloseButtons.Where(h => !target.Contains(h)).ToList())
        {
            SetCloseEnabled(hwnd, enabled: true);
            _disabledCloseButtons.Remove(hwnd);
            changed = true;
        }

        foreach (var hwnd in target)
        {
            if (SetCloseEnabled(hwnd, enabled: false))
            {
                changed |= _disabledCloseButtons.Add(hwnd);
            }
        }

        if (changed || before != _disabledCloseButtons.Count)
        {
            PersistState();
        }
    }

    private void PersistState()
    {
        if (_stateFile is null)
        {
            return;
        }

        try
        {
            if (_disabledCloseButtons.Count == 0)
            {
                File.Delete(_stateFile);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_stateFile)!);
            File.WriteAllLines(_stateFile, _disabledCloseButtons.Select(h => ((long)h).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Không ghi được trạng thái → chỉ mất khả năng tự phục hồi sau khi bị kill; không ảnh hưởng chức năng.
        }
    }

    /// <summary>
    /// Trả lại nút X cho các cửa sổ mà phiên trước làm mờ nhưng chưa kịp khôi phục.
    /// Bỏ qua nếu file có từ trước lần khởi động máy gần nhất (HWND khi đó đã vô nghĩa).
    /// </summary>
    private void RecoverFromPreviousSession()
    {
        if (_stateFile is null || !File.Exists(_stateFile))
        {
            return;
        }

        try
        {
            var bootTime = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
            if (File.GetLastWriteTimeUtc(_stateFile) > bootTime)
            {
                foreach (var line in File.ReadAllLines(_stateFile))
                {
                    if (long.TryParse(line, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value))
                    {
                        SetCloseEnabled((nint)value, enabled: true);
                    }
                }
            }

            File.Delete(_stateFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Bỏ qua.
        }
    }

    public void RestoreAllCloseButtons() => SyncCloseButtons([]);

    public void Dispose()
    {
        RemoveHook();
        RestoreAllCloseButtons();
    }

    private void RemoveHook()
    {
        if (_hook != 0)
        {
            User32.UnhookWindowsHookEx(_hook);
            _hook = 0;
        }

        if (s_active == this)
        {
            s_active = null;
        }
    }

    /// <returns>true nếu thao tác thực hiện được trên cửa sổ.</returns>
    private static bool SetCloseEnabled(nint hwnd, bool enabled)
    {
        if (!User32.IsWindow(hwnd))
        {
            return false;
        }

        var menu = User32.GetSystemMenu(hwnd, false);

        // EnableMenuItem trả về trạng thái CŨ (-1 nếu không có mục SC_CLOSE).
        var previous = menu == 0
            ? -1
            : User32.EnableMenuItem(menu, User32.SC_CLOSE, User32.MF_BYCOMMAND | (enabled ? User32.MF_ENABLED : User32.MF_GRAYED));

        if (previous == -1)
        {
            if (!enabled)
            {
                return false;
            }

            // Bản sao system menu do GetSystemMenu(FALSE) tạo ra thuộc về TIẾN TRÌNH đã gọi nó. Nếu phiên
            // TaskLocker trước bị kill, handle đó không còn sửa được → yêu cầu Windows khôi phục menu gốc
            // (bRevert = TRUE), nút X trở lại bình thường.
            User32.GetSystemMenu(hwnd, true);
            Redraw(hwnd);
            return true;
        }

        var wasGrayed = (previous & (int)User32.MF_GRAYED) != 0;
        if (wasGrayed != !enabled)
        {
            Redraw(hwnd);
        }

        return true;

        // Buộc vẽ lại khung để nút X cập nhật trạng thái ngay.
        static void Redraw(nint h) => User32.SetWindowPos(h, 0, 0, 0, 0, 0,
            User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE | User32.SWP_FRAMECHANGED);
    }

    [UnmanagedCallersOnly]
    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "Exception thoát khỏi callback unmanaged sẽ làm sập tiến trình.")]
    private static nint KeyboardHookProc(int nCode, nint wParam, nint lParam)
    {
        var self = s_active;
        try
        {
            if (nCode >= 0 && self is not null
                && (wParam == (nint)User32.WM_SYSKEYDOWN || wParam == (nint)User32.WM_KEYDOWN))
            {
                var data = (User32.KBDLLHOOKSTRUCT*)lParam;
                if (data->vkCode == User32.VK_F4 && (data->flags & User32.LLKHF_ALTDOWN) != 0)
                {
                    var foreground = User32.GetForegroundWindow();
                    if (foreground != 0 && self._isLockedWindow(foreground))
                    {
                        self.AltF4Blocked?.Invoke(self, foreground);
                        return 1; // Nuốt phím: app không bao giờ nhận được Alt+F4.
                    }
                }
            }
        }
        catch (Exception)
        {
            // Bỏ qua: thà để Alt+F4 đi qua còn hơn làm sập TaskLocker.
        }

        return User32.CallNextHookEx(self?._hook ?? 0, nCode, wParam, lParam);
    }
}
