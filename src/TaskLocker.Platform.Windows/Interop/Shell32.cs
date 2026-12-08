using System.Runtime.InteropServices;

namespace TaskLocker.Platform.Windows.Interop;

internal static partial class Shell32
{
    /// <summary>
    /// Trích icon từ file (exe/dll/ico) với kích thước CHÍNH XÁC yêu cầu — Windows tự chọn
    /// ảnh gần nhất trong file .ico nhúng và scale đẹp, tốt hơn ExtractIconEx (chỉ 16/32px).
    /// </summary>
    /// <param name="pszIconFile">Đường dẫn file.</param>
    /// <param name="iIndex">Chỉ số icon trong file (0 = icon chính của exe).</param>
    /// <param name="uFlags">0.</param>
    /// <param name="phiconLarge">Icon lớn trả về — người gọi PHẢI DestroyIcon.</param>
    /// <param name="phiconSmall">Truyền 0 (NULL) nếu không cần icon nhỏ.</param>
    /// <param name="nIconSize">LOWORD = kích thước icon lớn, HIWORD = kích thước icon nhỏ.</param>
    /// <returns>S_OK (0) nếu thành công, S_FALSE (1) nếu file không có icon.</returns>
    [LibraryImport("shell32.dll", EntryPoint = "SHDefExtractIconW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHDefExtractIcon(
        string pszIconFile, int iIndex, uint uFlags, out nint phiconLarge, nint phiconSmall, uint nIconSize);
}
