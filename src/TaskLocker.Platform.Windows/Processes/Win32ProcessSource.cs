using System.Runtime.InteropServices;
using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Models;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Processes;

/// <summary>
/// Liệt kê tiến trình bằng một lời gọi NtQuerySystemInformation(SystemProcessInformation).
/// Thông tin cần mở handle (đường dẫn exe, quyền, subsystem) được cache theo (PID, thời điểm tạo):
/// cặp khóa này là duy nhất kể cả khi Windows tái sử dụng PID, nên cache không bao giờ trả nhầm.
/// Thread-safe (các lần quét được tuần tự hoá).
/// </summary>
public sealed unsafe class Win32ProcessSource : IProcessSource, IDisposable
{
    private readonly Dictionary<(int Pid, long CreateTime), CachedInfo> _cache = [];
    private readonly int _ownSessionId;
    private readonly Lock _gate = new();
    private void* _buffer;
    private uint _bufferSize = 512 * 1024;

    public Win32ProcessSource()
    {
        Kernel32.ProcessIdToSessionId((uint)Environment.ProcessId, out var session);
        _ownSessionId = (int)session;
    }

    private sealed record CachedInfo(string? Path, ProcessAccess Access, bool IsConsole);

    public IReadOnlyList<ProcessSnapshot> CaptureProcesses()
    {
        lock (_gate)
        {
            return CaptureCore();
        }
    }

    private List<ProcessSnapshot> CaptureCore()
    {
        if (nint.Size != 8)
        {
            throw new PlatformNotSupportedException("TaskLocker chỉ hỗ trợ Windows 64-bit.");
        }

        var buffer = QuerySystemProcesses();
        var result = new List<ProcessSnapshot>(512);
        var seen = new HashSet<(int, long)>();

        var offset = 0L;
        while (true)
        {
            var info = (Ntdll.SYSTEM_PROCESS_INFORMATION*)((byte*)buffer + offset);
            var pid = (int)info->UniqueProcessId;
            var imageName = info->ImageNameLength > 0 && info->ImageNameBuffer is not null
                ? new string(info->ImageNameBuffer, 0, info->ImageNameLength / 2)
                : pid == 0 ? "Idle" : "System";
            var session = (int)info->SessionId;

            CachedInfo details;
            if (pid > 4 && session == _ownSessionId)
            {
                var key = (pid, info->CreateTime);
                seen.Add(key);
                if (!_cache.TryGetValue(key, out details!))
                {
                    var (path, access) = ProcessInfoReader.ReadPathAndAccess(pid);
                    details = new CachedInfo(path, access, path is not null && ExecutableImage.IsConsoleSubsystem(path));
                    _cache[key] = details;
                }
            }
            else
            {
                // Tiến trình của session khác (dịch vụ) không bao giờ được dọn → không tốn công mở handle.
                details = new CachedInfo(null, ProcessAccess.Unknown, false);
            }

            result.Add(new ProcessSnapshot(
                pid,
                (int)info->InheritedFromUniqueProcessId,
                details.Path is not null ? Path.GetFileName(details.Path) : imageName,
                details.Path,
                session,
                info->WorkingSetPrivateSize,
                details.Access,
                details.IsConsole));

            if (info->NextEntryOffset == 0)
            {
                break;
            }

            offset += info->NextEntryOffset;
        }

        // Bỏ cache của tiến trình đã thoát.
        if (_cache.Count > seen.Count)
        {
            foreach (var key in _cache.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                _cache.Remove(key);
            }
        }

        return result;
    }

    public string? GetDescription(string executablePath) => ProcessInfoReader.GetDescription(executablePath);

    /// <summary>Gọi NtQuerySystemInformation, tự nới buffer nếu không đủ. Buffer được tái sử dụng giữa các lần quét.</summary>
    private void* QuerySystemProcesses()
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            if (_buffer is null)
            {
                _buffer = NativeMemory.Alloc(_bufferSize);
            }

            var status = Ntdll.NtQuerySystemInformation(Ntdll.SystemProcessInformation, _buffer, _bufferSize, out var needed);
            if (status == 0)
            {
                return _buffer;
            }

            if (status != Ntdll.STATUS_INFO_LENGTH_MISMATCH)
            {
                throw new InvalidOperationException($"NtQuerySystemInformation thất bại: 0x{status:X8}");
            }

            // Danh sách tiến trình có thể tăng giữa hai lần gọi → cấp dư thêm.
            NativeMemory.Free(_buffer);
            _buffer = null;
            _bufferSize = Math.Max(needed, _bufferSize) + 64 * 1024;
        }

        throw new InvalidOperationException("Không đọc được danh sách tiến trình.");
    }

    public void Dispose()
    {
        lock (_gate)
        {
            FreeBuffer();
        }
    }

    private void FreeBuffer()
    {
        if (_buffer is not null)
        {
            NativeMemory.Free(_buffer);
            _buffer = null;
        }
    }
}
