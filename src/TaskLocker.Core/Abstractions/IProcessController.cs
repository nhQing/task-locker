namespace TaskLocker.Core.Abstractions;

public enum CloseRequestResult
{
    /// <summary>Đã gửi yêu cầu đóng; app có thể hỏi lưu dữ liệu trước khi đóng.</summary>
    Sent,

    /// <summary>Cửa sổ không còn tồn tại.</summary>
    AlreadyClosed,

    /// <summary>Bị UIPI chặn (cửa sổ thuộc app chạy quyền Admin).</summary>
    AccessDenied,
}

public enum KillResult
{
    Killed,

    /// <summary>Tiến trình đã thoát, hoặc PID đã bị tái sử dụng bởi tiến trình khác tên (không kill).</summary>
    NotFound,

    AccessDenied,
    Failed,
}

/// <summary>Điều khiển vòng đời cửa sổ/tiến trình.</summary>
public interface IProcessController
{
    /// <summary>Yêu cầu đóng lịch sự (WM_CLOSE) — tương đương bấm nút X.</summary>
    CloseRequestResult RequestClose(nint windowHandle);

    /// <summary>Cửa sổ còn tồn tại và còn hiển thị với người dùng.</summary>
    bool IsWindowOpen(nint windowHandle);

    /// <summary>
    /// Kết thúc cưỡng bức tiến trình (TerminateProcess). Chỉ kill nếu tên exe hiện tại của PID
    /// vẫn khớp <paramref name="expectedExecutableName"/> — chống kill nhầm khi PID bị tái sử dụng.
    /// </summary>
    KillResult Kill(int processId, string expectedExecutableName);
}
