using System.Runtime.InteropServices;

namespace TaskLocker.Platform.Windows.Interop;

internal static unsafe partial class Kernel32
{
    /// <summary>
    /// Quyền truy cập tối thiểu để đọc đường dẫn exe và token. Khác với PROCESS_QUERY_INFORMATION,
    /// quyền "LIMITED" vẫn được cấp cho phần lớn tiến trình chạy Admin khi ta chạy quyền thường.
    /// </summary>
    internal const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint hObject);

    /// <summary>
    /// Thời gian CPU tích lũy (đơn vị 100 ns, cộng mọi nhân). FILETIME 8 byte đọc thẳng thành ulong.
    /// Lưu ý: <paramref name="lpKernelTime"/> ĐÃ gồm thời gian idle.
    /// </summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetSystemTimes(out ulong lpIdleTime, out ulong lpKernelTime, out ulong lpUserTime);

    /// <summary>Pseudo-handle của tiến trình hiện tại (không cần CloseHandle).</summary>
    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentProcess();

    /// <summary>
    /// Đọc đường dẫn Win32 đầy đủ của file exe ("C:\...\chrome.exe").
    /// <paramref name="lpdwSize"/>: vào = kích thước buffer (ký tự), ra = số ký tự đã ghi.
    /// </summary>
    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryFullProcessImageName(nint hProcess, uint dwFlags, char* lpExeName, ref uint lpdwSize);
}
