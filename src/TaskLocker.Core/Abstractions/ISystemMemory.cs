namespace TaskLocker.Core.Abstractions;

/// <summary>Thông tin RAM vật lý của hệ thống.</summary>
public interface ISystemMemory
{
    long AvailablePhysicalBytes { get; }
    long TotalPhysicalBytes { get; }
}
