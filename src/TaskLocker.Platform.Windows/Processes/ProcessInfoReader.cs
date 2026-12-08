using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using TaskLocker.Core.Models;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Processes;

/// <summary>
/// Đọc thông tin tiến trình (đường dẫn exe, mô tả, mức quyền) với quyền tối thiểu.
/// Thread-safe.
/// </summary>
internal static unsafe class ProcessInfoReader
{
    /// <summary>
    /// FileDescription cache theo đường dẫn — đọc version resource khá tốn (~0.5ms/file).
    /// Static để mọi thành phần (quét cửa sổ, quét tiến trình) dùng chung.
    /// </summary>
    private static readonly ConcurrentDictionary<string, string?> DescriptionCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Bản thân TaskLocker có đang chạy quyền Admin không (tính một lần).</summary>
    public static bool IsSelfElevated { get; } = IsElevated(Kernel32.GetCurrentProcess()) == true;

    public static ProcessDetails Read(int processId)
    {
        var (path, access) = ReadPathAndAccess(processId);
        var executableName = path is not null ? Path.GetFileName(path) : GetNameFromSystem(processId);
        var description = path is not null ? GetDescription(path) : null;
        return new ProcessDetails(processId, executableName, path, description, access);
    }

    /// <summary>Đường dẫn exe + mức quyền, không đọc version resource (nhanh).</summary>
    public static (string? Path, ProcessAccess Access) ReadPathAndAccess(int processId)
    {
        var hProcess = Kernel32.OpenProcess(Kernel32.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
        if (hProcess == 0)
        {
            // Bị từ chối ngay cả quyền "LIMITED" → protected process hoặc tiến trình quyền cao hơn.
            return (null, IsSelfElevated ? ProcessAccess.Unknown : ProcessAccess.RequiresElevation);
        }

        try
        {
            return (QueryImagePath(hProcess), ResolveAccess(IsElevated(hProcess)));
        }
        finally
        {
            Kernel32.CloseHandle(hProcess);
        }
    }

    public static string? GetDescription(string path) =>
        DescriptionCache.GetOrAdd(path, static p =>
        {
            try
            {
                var description = FileVersionInfo.GetVersionInfo(p).FileDescription?.Trim();
                return string.IsNullOrEmpty(description) ? null : description;
            }
            catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException or IOException)
            {
                return null;
            }
        });

    internal static string? QueryImagePath(nint hProcess)
    {
        // Đường dẫn có thể dài hơn MAX_PATH (260) khi bật long paths → dùng buffer 1024 ký tự.
        const int capacity = 1024;
        char* buffer = stackalloc char[capacity];
        uint size = capacity;
        return Kernel32.QueryFullProcessImageName(hProcess, 0, buffer, ref size)
            ? new string(buffer, 0, (int)size)
            : null;
    }

    private static ProcessAccess ResolveAccess(bool? targetElevated) => targetElevated switch
    {
        true => IsSelfElevated ? ProcessAccess.Accessible : ProcessAccess.RequiresElevation,
        false => ProcessAccess.Accessible,
        // Mở được tiến trình nhưng không đọc được token: gần như luôn là tiến trình chạy Admin
        // (token của nó có DACL không cho Medium IL đọc).
        null => IsSelfElevated ? ProcessAccess.Unknown : ProcessAccess.RequiresElevation,
    };

    /// <summary>
    /// Kiểm tra token của tiến trình có "elevated" (chạy Run as administrator) không.
    /// Trả về null nếu không đọc được token.
    /// </summary>
    private static bool? IsElevated(nint hProcess)
    {
        if (!Advapi32.OpenProcessToken(hProcess, Advapi32.TOKEN_QUERY, out var hToken))
        {
            return null;
        }

        try
        {
            uint isElevated = 0; // struct TOKEN_ELEVATION chỉ có 1 field DWORD
            return Advapi32.GetTokenInformation(hToken, Advapi32.TokenElevation, &isElevated, sizeof(uint), out _)
                ? isElevated != 0
                : null;
        }
        finally
        {
            Kernel32.CloseHandle(hToken);
        }
    }

    /// <summary>
    /// Fallback khi không mở được tiến trình: Process.ProcessName lấy dữ liệu qua
    /// NtQuerySystemInformation (snapshot toàn hệ thống), không cần handle tới tiến trình.
    /// </summary>
    private static string GetNameFromSystem(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName + ".exe";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // Tiến trình đã thoát giữa chừng.
            return $"pid-{processId}";
        }
    }
}
