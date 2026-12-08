using System.Globalization;
using System.IO;
using TaskLocker.Persistence;

namespace TaskLocker.App.Infrastructure;

/// <summary>Ghi lỗi ra %AppData%\TaskLocker\logs\taskLocker.log (tự cắt khi quá 1MB).</summary>
public static class Log
{
    private const long MaxSize = 1024 * 1024;
    private static readonly Lock Gate = new();

    public static string FilePath { get; } = Path.Combine(JsonSettingsStore.DefaultDirectory, "logs", "taskLocker.log");

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message) => Write("WARN", message, null);

    public static void Error(string message, Exception? exception) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxSize)
                {
                    File.Move(FilePath, FilePath + ".old", overwrite: true);
                }

                var line = string.Create(CultureInfo.InvariantCulture,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{(exception is null ? "" : Environment.NewLine + exception)}{Environment.NewLine}");
                File.AppendAllText(FilePath, line);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Không ghi được log thì bỏ qua — không bao giờ để việc ghi log làm hỏng app.
        }
    }
}
