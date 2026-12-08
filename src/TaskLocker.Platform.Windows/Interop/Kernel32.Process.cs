using System.Runtime.InteropServices;

namespace TaskLocker.Platform.Windows.Interop;

internal static unsafe partial class Kernel32
{
    internal const uint PROCESS_TERMINATE = 0x0001;
    internal const uint SYNCHRONIZE = 0x00100000;
    internal const uint TH32CS_SNAPPROCESS = 0x00000002;
    internal const uint WAIT_OBJECT_0 = 0;

    internal const int ERROR_ACCESS_DENIED = 5;
    internal const int ERROR_INVALID_PARAMETER = 87;
    internal const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;

    internal static readonly nint INVALID_HANDLE_VALUE = -1;

    /// <summary>Một dòng của snapshot Toolhelp: PID, PID cha, tên exe.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        public fixed char szExeFile[260];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    /// <summary>
    /// Kết thúc tiến trình ngay lập tức — không chạy code dọn dẹp của app, dữ liệu chưa lưu sẽ mất.
    /// Handle phải có quyền PROCESS_TERMINATE.
    /// </summary>
    /// <summary>Handle module của file exe hiện tại khi truyền null.</summary>
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint GetModuleHandle(string? lpModuleName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TerminateProcess(nint hProcess, uint uExitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    /// <summary>
    /// Chụp danh sách tiến trình toàn hệ thống. Không cần quyền gì với từng tiến trình —
    /// đây là cách duy nhất có sẵn để lấy PID tiến trình cha mà không cần NtQueryInformationProcess.
    /// </summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32FirstW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Process32First(nint hSnapshot, PROCESSENTRY32W* lppe);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32NextW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Process32Next(nint hSnapshot, PROCESSENTRY32W* lppe);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ProcessIdToSessionId(uint dwProcessId, out uint pSessionId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    /// <summary>
    /// Đẩy toàn bộ trang nhớ của tiến trình ra khỏi RAM vật lý (vẫn còn trong pagefile/standby list).
    /// Dùng cho chính TaskLocker khi ẩn xuống khay để giữ RAM ở mức tối thiểu.
    /// </summary>
    [LibraryImport("kernel32.dll", EntryPoint = "K32EmptyWorkingSet", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EmptyWorkingSet(nint hProcess);
}
