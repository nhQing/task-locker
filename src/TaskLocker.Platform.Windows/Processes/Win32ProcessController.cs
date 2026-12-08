using System.Runtime.InteropServices;
using TaskLocker.Core.Abstractions;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Processes;

/// <summary>Đóng cửa sổ (WM_CLOSE) và kết thúc tiến trình (TerminateProcess).</summary>
public sealed class Win32ProcessController : IProcessController
{
    /// <summary>Thời gian chờ tiến trình thực sự biến mất sau TerminateProcess.</summary>
    private const uint TerminateWaitMs = 3000;

    public CloseRequestResult RequestClose(nint windowHandle)
    {
        if (!User32.IsWindow(windowHandle))
        {
            return CloseRequestResult.AlreadyClosed;
        }

        // PostMessage chứ không SendMessage: app có thể đang hiện hộp thoại "Lưu?" và không trả lời,
        // SendMessage sẽ khiến TaskLocker treo theo.
        if (User32.PostMessage(windowHandle, User32.WM_CLOSE, 0, 0))
        {
            return CloseRequestResult.Sent;
        }

        return Marshal.GetLastPInvokeError() == Kernel32.ERROR_ACCESS_DENIED
            ? CloseRequestResult.AccessDenied
            : CloseRequestResult.AlreadyClosed;
    }

    public bool IsWindowOpen(nint windowHandle)
    {
        if (!User32.IsWindow(windowHandle) || !User32.IsWindowVisible(windowHandle))
        {
            // App "thu xuống khay khi đóng" (Discord, Teams...) chỉ ẩn cửa sổ — coi như đã đóng khỏi màn hình;
            // tiến trình còn lại sẽ xuất hiện ở tab "Chạy nền".
            return false;
        }

        var hr = Dwmapi.DwmGetWindowAttribute(windowHandle, Dwmapi.DWMWA_CLOAKED, out var cloaked, sizeof(int));
        return !(hr == 0 && cloaked != 0);
    }

    public KillResult Kill(int processId, string expectedExecutableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedExecutableName);

        var hProcess = Kernel32.OpenProcess(
            Kernel32.PROCESS_TERMINATE | Kernel32.PROCESS_QUERY_LIMITED_INFORMATION | Kernel32.SYNCHRONIZE,
            false,
            (uint)processId);

        if (hProcess == 0)
        {
            return Marshal.GetLastPInvokeError() switch
            {
                Kernel32.ERROR_ACCESS_DENIED => KillResult.AccessDenied,
                Kernel32.ERROR_INVALID_PARAMETER => KillResult.NotFound, // PID không tồn tại
                _ => KillResult.Failed,
            };
        }

        try
        {
            // Chống TOCTOU: giữa lúc quét và lúc kill, tiến trình cũ có thể đã thoát và PID được cấp
            // cho tiến trình khác. Đã giữ handle rồi nên kiểm tra tên ở đây là chắc chắn.
            var path = ProcessInfoReader.QueryImagePath(hProcess);
            if (path is null || !string.Equals(Path.GetFileName(path), expectedExecutableName, StringComparison.OrdinalIgnoreCase))
            {
                return KillResult.NotFound;
            }

            if (!Kernel32.TerminateProcess(hProcess, 1))
            {
                return Marshal.GetLastPInvokeError() == Kernel32.ERROR_ACCESS_DENIED
                    ? KillResult.AccessDenied
                    : KillResult.Failed;
            }

            Kernel32.WaitForSingleObject(hProcess, TerminateWaitMs);
            return KillResult.Killed;
        }
        finally
        {
            Kernel32.CloseHandle(hProcess);
        }
    }
}
