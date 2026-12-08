using System.Runtime.InteropServices;
using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Models;
using TaskLocker.Platform.Windows.Interop;
using TaskLocker.Platform.Windows.Processes;

namespace TaskLocker.Platform.Windows.Windowing;

/// <summary>
/// Implement <see cref="IWindowSource"/> bằng EnumWindows.
/// Chỉ thu thập dữ liệu thô; KHÔNG quyết định lọc (việc đó của Core.WindowFilter).
/// </summary>
public sealed unsafe class Win32WindowSource : IWindowSource
{
    /// <summary>Window class khung của mọi app UWP / WinUI chạy qua ApplicationFrameHost.exe.</summary>
    private const string UwpFrameClass = "ApplicationFrameWindow";

    /// <summary>TaskLocker có đang chạy quyền Admin không (ảnh hưởng tới khả năng đóng app Admin).</summary>
    public static bool IsSelfElevated => ProcessInfoReader.IsSelfElevated;

    /// <summary>
    /// Xác định tiến trình thật sở hữu một cửa sổ top-level (đã phân giải khung UWP).
    /// Dùng cho phím tắt "khóa cửa sổ đang active" và chặn Alt+F4. Trả về null nếu cửa sổ không còn.
    /// </summary>
    public ProcessDetails? GetProcessForWindow(nint hwnd)
    {
        var root = User32.GetAncestor(hwnd, User32.GA_ROOT);
        if (root != 0)
        {
            hwnd = root;
        }

        User32.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
        {
            return null;
        }

        if (GetClassName(hwnd) == UwpFrameClass && FindHostedUwpProcessId(hwnd, pid) is var hosted and not 0)
        {
            pid = hosted;
        }

        return ProcessInfoReader.Read((int)pid);
    }

    public IReadOnlyList<WindowSnapshot> CaptureTopLevelWindows()
    {
        var handles = EnumerateTopLevelHandles();

        // Cache theo PID chỉ trong MỘT lần quét: PID có thể bị tái sử dụng sau khi tiến trình thoát,
        // nên không giữ cache giữa các lần gọi.
        var processCache = new Dictionary<int, ProcessDetails>();
        var result = new List<WindowSnapshot>(handles.Count);

        foreach (var hwnd in handles)
        {
            // Tối ưu: một phiên Windows thường có 300–600 cửa sổ top-level nhưng chỉ vài chục cái WS_VISIBLE.
            // Cửa sổ ẩn không bao giờ là app người dùng → bỏ ngay, khỏi tốn OpenProcess + đọc version resource.
            if (!User32.IsWindowVisible(hwnd))
            {
                continue;
            }

            if (TryCapture(hwnd, processCache) is { } snapshot)
            {
                result.Add(snapshot);
            }
        }

        return result;
    }

    private WindowSnapshot? TryCapture(nint hwnd, Dictionary<int, ProcessDetails> processCache)
    {
        User32.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
        {
            return null; // Cửa sổ đã bị huỷ giữa lúc duyệt.
        }

        var className = GetClassName(hwnd);

        // App UWP: cửa sổ top-level thuộc ApplicationFrameHost.exe; tiến trình thật (CalculatorApp.exe...)
        // sở hữu một CoreWindow CON bên trong khung. Đi tìm nó để lấy đúng PID/tên/icon.
        var hostedByFrame = false;
        if (className == UwpFrameClass)
        {
            var hostedPid = FindHostedUwpProcessId(hwnd, pid);
            if (hostedPid != 0)
            {
                pid = hostedPid;
                hostedByFrame = true;
            }
        }

        if (!processCache.TryGetValue((int)pid, out var process))
        {
            process = ProcessInfoReader.Read((int)pid);
            processCache[(int)pid] = process;
        }

        var exStyle = (long)User32.GetWindowLongPtr(hwnd, User32.GWL_EXSTYLE);

        return new WindowSnapshot
        {
            Handle = hwnd,
            Title = GetTitle(hwnd),
            ClassName = className,
            Process = process,
            IsVisible = true,
            IsCloaked = IsCloaked(hwnd),
            IsMinimized = User32.IsIconic(hwnd),
            HasOwner = User32.GetWindow(hwnd, User32.GW_OWNER) != 0,
            IsToolWindow = (exStyle & User32.WS_EX_TOOLWINDOW) != 0,
            IsAppWindow = (exStyle & User32.WS_EX_APPWINDOW) != 0,
            IsNoActivate = (exStyle & User32.WS_EX_NOACTIVATE) != 0,
            IsHostedByFrame = hostedByFrame,
        };
    }

    // ---- EnumWindows ---------------------------------------------------------------

    private static List<nint> EnumerateTopLevelHandles()
    {
        var handles = new List<nint>(capacity: 512);

        // Truyền List managed qua lParam bằng GCHandle: callback unmanaged không thể capture biến.
        var gcHandle = GCHandle.Alloc(handles);
        try
        {
            User32.EnumWindows(&CollectHandle, GCHandle.ToIntPtr(gcHandle));
        }
        finally
        {
            gcHandle.Free();
        }

        return handles;
    }

    /// <summary>
    /// Callback cho EnumWindows. [UnmanagedCallersOnly] cho phép Windows gọi thẳng vào method này
    /// không qua delegate marshalling. Giữ thật đơn giản: exception ném ra ở đây sẽ làm crash tiến trình.
    /// </summary>
    [UnmanagedCallersOnly]
    private static int CollectHandle(nint hwnd, nint lParam)
    {
        var handles = (List<nint>)GCHandle.FromIntPtr(lParam).Target!;
        handles.Add(hwnd);
        return 1; // TRUE = tiếp tục duyệt
    }

    // ---- UWP -----------------------------------------------------------------------

    private sealed class UwpSearchState
    {
        public uint FramePid;
        public uint FoundPid;
    }

    /// <summary>
    /// Tìm PID của app UWP thật bên trong khung ApplicationFrameWindow.
    /// Trả về 0 nếu không tìm thấy — thường xảy ra khi app UWP đang minimize: Windows tách
    /// CoreWindow ra khỏi khung. Khi đó cửa sổ vẫn mang tên ApplicationFrameHost.exe và bị
    /// bộ lọc bỏ qua (nguyên tắc: không xác định chắc chắn được → không đụng vào).
    /// </summary>
    private static uint FindHostedUwpProcessId(nint frameHwnd, uint framePid)
    {
        var state = new UwpSearchState { FramePid = framePid };
        var gcHandle = GCHandle.Alloc(state);
        try
        {
            User32.EnumChildWindows(frameHwnd, &FindForeignChild, GCHandle.ToIntPtr(gcHandle));
        }
        finally
        {
            gcHandle.Free();
        }

        return state.FoundPid;
    }

    [UnmanagedCallersOnly]
    private static int FindForeignChild(nint childHwnd, nint lParam)
    {
        var state = (UwpSearchState)GCHandle.FromIntPtr(lParam).Target!;
        User32.GetWindowThreadProcessId(childHwnd, out var childPid);
        if (childPid != 0 && childPid != state.FramePid)
        {
            state.FoundPid = childPid;
            return 0; // FALSE = dừng duyệt
        }

        return 1;
    }

    // ---- Helpers -------------------------------------------------------------------

    private static string GetTitle(nint hwnd)
    {
        var length = User32.GetWindowTextLength(hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        // Tiêu đề rất dài (hiếm) → cấp phát heap thay vì stack để tránh stack overflow.
        Span<char> buffer = length < 512 ? stackalloc char[length + 1] : new char[length + 1];
        fixed (char* p = buffer)
        {
            var copied = User32.GetWindowText(hwnd, p, buffer.Length);
            return copied > 0 ? new string(p, 0, copied) : string.Empty;
        }
    }

    private static string GetClassName(nint hwnd)
    {
        // Tên window class tối đa 256 ký tự theo tài liệu WNDCLASS.
        char* buffer = stackalloc char[257];
        var length = User32.GetClassName(hwnd, buffer, 257);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    private static bool IsCloaked(nint hwnd)
    {
        var hr = Dwmapi.DwmGetWindowAttribute(hwnd, Dwmapi.DWMWA_CLOAKED, out var cloaked, sizeof(int));
        return hr == 0 && cloaked != 0;
    }
}
