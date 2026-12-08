using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace TaskLocker.Platform.Windows.Processes;

/// <summary>Đọc thông tin từ PE header của file exe.</summary>
internal static class ExecutableImage
{
    private const ushort ImageSubsystemWindowsCui = 3;

    private static readonly ConcurrentDictionary<string, bool> ConsoleCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// true nếu exe được build cho subsystem console (node, python, dotnet, bash...).
    /// Đọc trường Subsystem trong Optional Header: DOS header → e_lfanew (0x3C) → "PE\0\0"
    /// → COFF header (20 byte) → Optional Header, Subsystem ở offset 68 (giống nhau cho PE32 và PE32+).
    /// </summary>
    public static bool IsConsoleSubsystem(string path) => ConsoleCache.GetOrAdd(path, static p =>
    {
        try
        {
            using var stream = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
            Span<byte> header = stackalloc byte[64];
            if (stream.ReadAtLeast(header, 64, throwOnEndOfStream: false) < 64 || header[0] != 'M' || header[1] != 'Z')
            {
                return false;
            }

            var peOffset = BinaryPrimitives.ReadInt32LittleEndian(header[0x3C..]);
            if (peOffset <= 0 || peOffset > 64 * 1024)
            {
                return false;
            }

            Span<byte> pe = stackalloc byte[96];
            stream.Seek(peOffset, SeekOrigin.Begin);
            if (stream.ReadAtLeast(pe, 96, throwOnEndOfStream: false) < 96 || pe[0] != 'P' || pe[1] != 'E' || pe[2] != 0 || pe[3] != 0)
            {
                return false;
            }

            const int subsystemOffset = 4 + 20 + 68;
            return BinaryPrimitives.ReadUInt16LittleEndian(pe[subsystemOffset..]) == ImageSubsystemWindowsCui;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    });
}
