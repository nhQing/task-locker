using TaskLocker.Core.Abstractions;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.SystemInfo;

public sealed unsafe class Win32SystemMemory : ISystemMemory
{
    public long AvailablePhysicalBytes => (long)Read().ullAvailPhys;

    public long TotalPhysicalBytes => (long)Read().ullTotalPhys;

    private static Kernel32.MEMORYSTATUSEX Read()
    {
        var status = new Kernel32.MEMORYSTATUSEX { dwLength = (uint)sizeof(Kernel32.MEMORYSTATUSEX) };
        Kernel32.GlobalMemoryStatusEx(ref status);
        return status;
    }

    /// <summary>
    /// Thu gọn RAM của chính TaskLocker (khi ẩn xuống khay): GC rồi trả các trang nhớ về cho hệ thống.
    /// Các trang sẽ được nạp lại khi cần, nên lần mở widget kế tiếp có thể chậm hơn vài chục ms.
    /// </summary>
    public static void TrimOwnWorkingSet()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        Kernel32.EmptyWorkingSet(Kernel32.GetCurrentProcess());
    }
}
