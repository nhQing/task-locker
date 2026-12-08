using System.Runtime.InteropServices;

namespace TaskLocker.Platform.Windows.Interop;

internal static unsafe partial class Ntdll
{
    internal const int SystemProcessInformation = 5;
    internal const uint STATUS_INFO_LENGTH_MISMATCH = 0xC0000004;

    /// <summary>
    /// Một bản ghi SYSTEM_PROCESS_INFORMATION (layout 64-bit). Các bản ghi nối tiếp nhau trong buffer,
    /// cách nhau <see cref="NextEntryOffset"/> byte (0 = bản ghi cuối). Sau mỗi bản ghi là mảng
    /// SYSTEM_THREAD_INFORMATION mà ta không dùng.
    /// Đây chính là nguồn dữ liệu của Task Manager: một syscall trả về PID, PID cha, session,
    /// thời điểm tạo và RAM của MỌI tiến trình mà không cần mở handle tới từng cái.
    /// </summary>
    [StructLayout(LayoutKind.Explicit)]
    internal struct SYSTEM_PROCESS_INFORMATION
    {
        [FieldOffset(0x00)] public uint NextEntryOffset;
        [FieldOffset(0x04)] public uint NumberOfThreads;
        /// <summary>RAM riêng đang nằm trong RAM vật lý — cột "Memory" của Task Manager.</summary>
        [FieldOffset(0x08)] public long WorkingSetPrivateSize;
        [FieldOffset(0x20)] public long CreateTime;
        [FieldOffset(0x38)] public ushort ImageNameLength;      // UNICODE_STRING.Length (byte)
        [FieldOffset(0x40)] public char* ImageNameBuffer;       // UNICODE_STRING.Buffer
        [FieldOffset(0x50)] public nint UniqueProcessId;
        [FieldOffset(0x58)] public nint InheritedFromUniqueProcessId;
        [FieldOffset(0x64)] public uint SessionId;
        [FieldOffset(0x90)] public nint WorkingSetSize;
    }

    [LibraryImport("ntdll.dll")]
    internal static partial uint NtQuerySystemInformation(int systemInformationClass, void* systemInformation, uint systemInformationLength, out uint returnLength);
}
