using TaskLocker.Core.Models;

namespace TaskLocker.Core.Abstractions;

/// <summary>Lưu/đọc cấu hình người dùng.</summary>
public interface ISettingsStore
{
    /// <summary>Đọc cấu hình. Không bao giờ ném lỗi vì file hỏng — trả về cấu hình mặc định.</summary>
    AppSettings Load();

    /// <summary>Ghi cấu hình một cách nguyên tử (không bao giờ để lại file ghi dở).</summary>
    void Save(AppSettings settings);
}
