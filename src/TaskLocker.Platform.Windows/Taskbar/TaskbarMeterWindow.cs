using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using TaskLocker.Core.Monitoring;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Taskbar;

/// <summary>
/// Ô chỉ số gắn vào taskbar: một cửa sổ con layered của <c>Shell_TrayWnd</c>, chạy trên LUỒNG RIÊNG có vòng
/// message riêng.
/// </summary>
/// <remarks>
/// Vì sao luồng riêng: cửa sổ con thuộc tiến trình khác bị Windows gắn chung hàng đợi input với Explorer — nếu
/// luồng UI chính của TaskLocker bận (menu, hộp thoại, quét nặng), cả taskbar sẽ đơ theo. Luồng này chỉ làm
/// việc nhẹ: nhận nội dung/bố cục, vẽ, xử lý chuột. Mọi phương thức public an toàn khi gọi từ luồng khác;
/// các sự kiện phát trên luồng của ô — người nghe tự chuyển về luồng của mình.
/// </remarks>
public sealed unsafe class TaskbarMeterWindow : IDisposable
{
    private const string ClassName = "TaskLocker.TaskbarMeter";
    private const uint MsgApply = User32.WM_APP + 1;
    private const uint MsgClose = User32.WM_APP + 2;
    private const nint HSHELL_WINDOWCREATED = 1;
    private const nint HSHELL_WINDOWDESTROYED = 2;
    private const uint HoverMilliseconds = 400;

    private static readonly ConcurrentDictionary<nint, TaskbarMeterWindow> Instances = new();
    private static readonly object ClassGate = new();
    private static bool s_classRegistered;

    [ThreadStatic]
    private static TaskbarMeterWindow? t_creating;

    private readonly MeterIconSet _icons;
    private readonly object _gate = new();
    private MeterContent? _pendingContent;
    private TaskbarSnapshot? _pendingSnapshot;
    private MeterTheme _pendingTheme;

    // Chỉ truy cập trên luồng của ô.
    private MeterContent? _content;
    private TaskbarSnapshot? _snapshot;
    private MeterTheme _theme;
    private MeterRenderer? _renderer;
    private nint _taskbar;
    private nint _tooltip;
    private uint _shellHookMessage;
    private bool _trackingMouse;
    private bool _hovered;
    private string _lastFrameKey = string.Empty;
    private (int X, int Y, int Width, int Height) _lastBounds;
    private int _stickyDpi;
    private int _stickyFull;
    private int _stickyCompact;
    private int _stickyLine2Segments;

    private volatile nint _hwnd;
    private volatile bool _attached;
    private volatile bool _disposing;
    private volatile int _mode = (int)MeterMode.Hidden;
    private Thread? _thread;

    public TaskbarMeterWindow(MeterTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        _pendingTheme = theme;
        _theme = theme;

        // Giải mã icon ngay trên luồng gọi (có WPF/WIC), để luồng của ô không phải dựng WPF Dispatcher.
        _icons = MeterIconSet.LoadEmbedded();
    }

    public event EventHandler? LeftClick;
    public event EventHandler? RightClick;

    /// <summary>Có cửa sổ có nút taskbar được tạo/huỷ → nên định vị lại.</summary>
    public event EventHandler? TaskbarChanged;

    /// <summary>Ô mất chỗ dựa (taskbar bị huỷ/khởi động lại) — cần tạo ô mới.</summary>
    public event EventHandler? Detached;

    public bool IsAttached => _attached;

    public MeterMode CurrentMode => (MeterMode)_mode;

    /// <summary>Lỗi Win32 gần nhất khi vẽ (để chẩn đoán), null nếu ổn.</summary>
    public string? LastError { get; private set; }

    /// <summary>Tạo luồng + cửa sổ con của taskbar. Chờ tối đa 2 giây.</summary>
    public bool Attach(out string? error)
    {
        if (_thread is not null)
        {
            error = _attached ? null : "Ô đã được tạo trước đó.";
            return _attached;
        }

        var ready = new ManualResetEventSlim();
        string? failure = null;
        _thread = new Thread(() => Run(ready, e => failure = e))
        {
            IsBackground = true,
            Name = "TaskbarMeter",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();

        if (!ready.Wait(2000))
        {
            error = "Hết thời gian chờ tạo cửa sổ trên taskbar.";
            return false;
        }

        error = failure;
        return failure is null;
    }

    public void Update(MeterContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        lock (_gate)
        {
            _pendingContent = content;
        }

        Post(MsgApply);
    }

    public void UpdateLayout(TaskbarSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_gate)
        {
            _pendingSnapshot = snapshot;
        }

        Post(MsgApply);
    }

    public void SetTheme(MeterTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        lock (_gate)
        {
            _pendingTheme = theme;
        }

        Post(MsgApply);
    }

    public void Dispose()
    {
        _disposing = true;

        // Cửa sổ chưa kịp tạo (Attach hết giờ chờ) → không chờ luồng: nó tự thấy _disposing ngay khi CreateWindowEx xong
        // và tự dọn. Chờ ở đây chỉ chặn luồng UI thêm 2 giây vô ích.
        if (Post(MsgClose) && _thread is { IsAlive: true } thread && thread != Thread.CurrentThread)
        {
            thread.Join(2000);
        }
    }

    private bool Post(uint message)
    {
        var hwnd = _hwnd;
        return hwnd != 0 && User32.PostMessage(hwnd, message, 0, 0);
    }

    // ---- Luồng của ô --------------------------------------------------------------------

    private void Run(ManualResetEventSlim ready, Action<string> fail)
    {
        try
        {
            _taskbar = User32.FindWindow(TaskbarLocator.TaskbarClassName, null);
            if (_taskbar == 0)
            {
                fail("Không tìm thấy taskbar (Shell_TrayWnd).");
                return;
            }

            EnsureClassRegistered();
            _renderer = new MeterRenderer(_icons);
            var instance = Kernel32.GetModuleHandle(null);

            t_creating = this;
            _hwnd = User32.CreateWindowEx(
                (uint)(User32.WS_EX_LAYERED | User32.WS_EX_TOOLWINDOW | User32.WS_EX_NOACTIVATE | User32.WS_EX_NOPARENTNOTIFY),
                ClassName, "TaskLocker meter", User32.WS_CHILD | User32.WS_CLIPSIBLINGS,
                0, 0, 1, 1, _taskbar, 0, instance, 0);
            var createError = Marshal.GetLastPInvokeError();
            _tooltip = User32.CreateWindowEx(
                (uint)(User32.WS_EX_LAYERED | User32.WS_EX_TOOLWINDOW | User32.WS_EX_NOACTIVATE) | User32.WS_EX_TOPMOST | User32.WS_EX_TRANSPARENT,
                ClassName, "TaskLocker meter tooltip", User32.WS_POPUP,
                0, 0, 1, 1, 0, 0, instance, 0);
            t_creating = null;

            if (_hwnd == 0)
            {
                fail($"Không gắn được cửa sổ vào taskbar (Win32 lỗi {createError}).");
                return;
            }

            // Attach đã hết giờ chờ và bị Dispose trong lúc CreateWindowEx còn chạy (Explorer bận) → không ở lại làm
            // cửa sổ ma: finally bên dưới phá cả hai cửa sổ.
            if (_disposing)
            {
                return;
            }

            if (_tooltip != 0)
            {
                // Shell hook chỉ gửi tới cửa sổ top-level → đăng ký trên cửa sổ tooltip.
                _shellHookMessage = User32.RegisterWindowMessage("SHELLHOOK");
                User32.RegisterShellHookWindow(_tooltip);
            }

            _attached = true;
            ready.Set();
            ApplyPending();

            while (User32.GetMessage(out var msg, 0, 0, 0) > 0)
            {
                User32.TranslateMessage(msg);
                User32.DispatchMessage(msg);
            }
        }
#pragma warning disable CA1031 // Lỗi bất ngờ trên luồng của ô không được làm sập app.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            fail(ex.Message);
        }
        finally
        {
            t_creating = null;
            _attached = false;
            _mode = (int)MeterMode.Hidden;
            if (_tooltip != 0)
            {
                User32.DeregisterShellHookWindow(_tooltip);
                if (User32.IsWindow(_tooltip))
                {
                    User32.DestroyWindow(_tooltip);
                }

                Instances.TryRemove(_tooltip, out _);
                _tooltip = 0;
            }

            var hwnd = _hwnd;
            if (hwnd != 0 && User32.IsWindow(hwnd))
            {
                User32.DestroyWindow(hwnd);
            }

            Instances.TryRemove(hwnd, out _);
            _hwnd = 0;
            _renderer?.Dispose();
            _renderer = null;

            // Bộ vẽ WPF đã tạo Dispatcher cho luồng này — dọn nó trước khi luồng kết thúc.
            System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
            ready.Set();
        }
    }

    private static void EnsureClassRegistered()
    {
        lock (ClassGate)
        {
            if (s_classRegistered)
            {
                return;
            }

            fixed (char* name = ClassName)
            {
                var wc = new User32.WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(User32.WNDCLASSEXW),
                    lpfnWndProc = &WndProc,
                    hInstance = Kernel32.GetModuleHandle(null),
                    hCursor = User32.LoadCursorW(0, 32512), // IDC_ARROW
                    lpszClassName = name,
                };
                if (User32.RegisterClassEx(wc) == 0)
                {
                    throw new InvalidOperationException($"RegisterClassEx lỗi {Marshal.GetLastPInvokeError()}.");
                }
            }

            s_classRegistered = true;
        }
    }

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (!Instances.TryGetValue(hwnd, out var self))
        {
            if (t_creating is not { } creating)
            {
                return User32.DefWindowProc(hwnd, msg, wParam, lParam);
            }

            Instances[hwnd] = creating;
            self = creating;
        }

        try
        {
            return self.HandleMessage(hwnd, msg, wParam, lParam);
        }
#pragma warning disable CA1031 // Ngoại lệ không được vượt qua biên native → sẽ làm sập tiến trình.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            self.LastError = ex.Message;
            return User32.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    private nint HandleMessage(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (hwnd == _tooltip)
        {
            if (msg == _shellHookMessage && msg != 0 && (wParam == HSHELL_WINDOWCREATED || wParam == HSHELL_WINDOWDESTROYED))
            {
                TaskbarChanged?.Invoke(this, EventArgs.Empty);
                return 0;
            }

            // Đổi cài đặt taskbar (căn trái/giữa, ẩn Widgets…) hoặc màn hình/độ phân giải → bố cục taskbar đổi.
            if (msg is User32.WM_SETTINGCHANGE or User32.WM_DISPLAYCHANGE)
            {
                TaskbarChanged?.Invoke(this, EventArgs.Empty);
            }

            if (msg == User32.WM_DESTROY)
            {
                Instances.TryRemove(hwnd, out _);
            }

            return User32.DefWindowProc(hwnd, msg, wParam, lParam);
        }

        switch (msg)
        {
            case MsgApply:
                ApplyPending();
                return 0;
            case MsgClose:
                if (_tooltip != 0)
                {
                    User32.DestroyWindow(_tooltip);
                }

                User32.DestroyWindow(hwnd);
                return 0;
            case User32.WM_MOUSEACTIVATE:
                return User32.MA_NOACTIVATE;
            case User32.WM_MOUSEMOVE:
                if (!_hovered)
                {
                    _hovered = true;
                    ApplyPending();
                }

                if (!_trackingMouse)
                {
                    var track = new User32.TRACKMOUSEEVENT
                    {
                        cbSize = (uint)sizeof(User32.TRACKMOUSEEVENT),
                        dwFlags = User32.TME_HOVER | User32.TME_LEAVE,
                        hwndTrack = hwnd,
                        dwHoverTime = HoverMilliseconds,
                    };
                    _trackingMouse = User32.TrackMouseEvent(ref track);
                }

                return 0;
            case User32.WM_MOUSEHOVER:
                ShowTooltip();
                return 0;
            case User32.WM_MOUSELEAVE:
                _trackingMouse = false;
                _hovered = false;
                HideTooltip();
                ApplyPending();
                return 0;
            case User32.WM_LBUTTONUP:
                HideTooltip();
                LeftClick?.Invoke(this, EventArgs.Empty);
                return 0;
            case User32.WM_RBUTTONUP:
                HideTooltip();
                RightClick?.Invoke(this, EventArgs.Empty);
                return 0;
            case User32.WM_DESTROY:
                Instances.TryRemove(hwnd, out _);
                _hwnd = 0;
                _attached = false;
                if (!_disposing)
                {
                    Detached?.Invoke(this, EventArgs.Empty);
                }

                User32.PostQuitMessage(0);
                return 0;
            default:
                return User32.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    private void ApplyPending()
    {
        var hwnd = _hwnd;
        if (hwnd == 0 || _renderer is null)
        {
            return;
        }

        lock (_gate)
        {
            _content = _pendingContent ?? _content;
            _snapshot = _pendingSnapshot ?? _snapshot;
            _theme = _pendingTheme;
        }

        if (_snapshot is not { } snapshot)
        {
            return;
        }

        // Explorer khởi động lại → taskbar mới, ô cũ mất chỗ dựa.
        if (snapshot.TaskbarHandle != _taskbar || !User32.IsWindow(_taskbar))
        {
            User32.DestroyWindow(hwnd);
            return;
        }

        if (_content is not { } content)
        {
            return;
        }

        var (full, compact) = MeasureSticky(content, snapshot.Dpi);
        var placement = TaskbarLayout.Place(snapshot.Left, snapshot.Left + snapshot.Width, snapshot.Elements, full, compact);
        _mode = (int)placement.Mode;
        if (placement.Mode == MeterMode.Hidden)
        {
            User32.ShowWindow(hwnd, User32.SW_HIDE);
            HideTooltip();
            _lastFrameKey = string.Empty;
            return;
        }

        var origin = new User32.POINT { X = placement.Left, Y = snapshot.Top };
        User32.ScreenToClient(_taskbar, ref origin);
        var bounds = (origin.X, origin.Y, placement.Width, snapshot.Height);

        // Chỉ đặt lại vị trí khi thật sự đổi (hoặc bị ẩn / bị cửa sổ con khác của Explorer đè lên).
        if (bounds != _lastBounds || !User32.IsWindowVisible(hwnd) || User32.GetWindow(hwnd, User32.GW_HWNDPREV) != 0)
        {
            User32.SetWindowPos(
                hwnd, User32.HWND_TOP, origin.X, origin.Y, placement.Width, snapshot.Height,
                User32.SWP_NOACTIVATE | User32.SWP_SHOWWINDOW);
            _lastBounds = bounds;
        }

        IReadOnlyList<IReadOnlyList<MeterSegment>> lines = placement.Mode == MeterMode.Full
            ? [content.Line1, content.Line2]
            : [content.Line1];
        var frameKey = string.Join('|', placement.Mode, placement.Width, snapshot.Height, snapshot.Dpi, _theme,
            _hovered, Describe(lines));
        if (frameKey == _lastFrameKey)
        {
            return;
        }

        var bitmap = _renderer.RenderMeter(lines, placement.Width, snapshot.Height, snapshot.Dpi, _theme, _hovered);
        if (bitmap is not null && Present(hwnd, bitmap, position: null))
        {
            _lastFrameKey = frameKey;
        }
    }

    /// <summary>
    /// Độ rộng chỉ tăng, không giảm (trừ khi đổi DPI / số ổ) — tránh ô co giãn liên tục khi số liệu đổi số chữ số.
    /// </summary>
    private (int Full, int Compact) MeasureSticky(MeterContent content, int dpi)
    {
        if (dpi != _stickyDpi || content.Line2.Count != _stickyLine2Segments)
        {
            _stickyDpi = dpi;
            _stickyLine2Segments = content.Line2.Count;
            _stickyFull = 0;
            _stickyCompact = 0;
        }

        var compact = _renderer!.MeasureMeter([content.Line1], dpi);
        var full = _renderer.MeasureMeter([content.Line1, content.Line2], dpi);
        _stickyCompact = Math.Max(_stickyCompact, compact);
        _stickyFull = Math.Max(_stickyFull, full);
        return (_stickyFull, _stickyCompact);
    }

    private void ShowTooltip()
    {
        if (_tooltip == 0 || _renderer is null || _content is not { } content || _snapshot is not { } snapshot
            || !User32.GetWindowRect(_hwnd, out var meter))
        {
            return;
        }

        var dpi = snapshot.Dpi;
        using var bitmap = _renderer.RenderTooltip(content.Tooltip, dpi, _theme);
        if (bitmap is null)
        {
            return;
        }

        var (width, height) = (bitmap.Width, bitmap.Height);
        var x = Math.Max(snapshot.Left, ((meter.Left + meter.Right) / 2) - (width / 2));
        var y = snapshot.Top - height - Scale(8, dpi);
        if (y < 0)
        {
            y = snapshot.Top + snapshot.Height + Scale(8, dpi); // taskbar ở trên cùng
        }

        User32.SetWindowPos(_tooltip, User32.HWND_TOPMOST, x, y, width, height, User32.SWP_NOACTIVATE | User32.SWP_SHOWWINDOW);
        Present(_tooltip, bitmap, new User32.POINT { X = x, Y = y });
    }

    private void HideTooltip()
    {
        if (_tooltip != 0)
        {
            User32.ShowWindow(_tooltip, User32.SW_HIDE);
        }
    }

    private bool Present(nint hwnd, MeterBitmap bitmap, User32.POINT? position)
    {
        var size = new User32.SIZE { cx = bitmap.Width, cy = bitmap.Height };
        var source = new User32.POINT();
        var blend = new User32.BLENDFUNCTION
        {
            BlendOp = User32.AC_SRC_OVER,
            SourceConstantAlpha = 255,
            AlphaFormat = User32.AC_SRC_ALPHA,
        };

        bool ok;
        if (position is { } p)
        {
            ok = User32.UpdateLayeredWindow(hwnd, 0, &p, &size, bitmap.Dc, &source, 0, &blend, User32.ULW_ALPHA);
        }
        else
        {
            ok = User32.UpdateLayeredWindow(hwnd, 0, null, &size, bitmap.Dc, &source, 0, &blend, User32.ULW_ALPHA);
        }

        LastError = ok ? null : $"UpdateLayeredWindow lỗi {Marshal.GetLastPInvokeError()}";
        return ok;
    }

    private static int Scale(int value, int dpi) => ((value * dpi) + 48) / 96;

    private static string Describe(IReadOnlyList<IReadOnlyList<MeterSegment>> lines) =>
        string.Join('\n', lines.Select(line => string.Concat(line.Select(s => $"{s.Text}\u0001{(int)s.Tone}\u0002"))));
}
