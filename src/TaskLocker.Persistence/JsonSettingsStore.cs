using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Models;

namespace TaskLocker.Persistence;

/// <summary>
/// Lưu cấu hình ra file JSON (mặc định %AppData%\TaskLocker\settings.json).
/// <list type="bullet">
///   <item><b>Ghi nguyên tử:</b> ghi ra file tạm, flush xuống đĩa, rồi đổi tên đè file thật.
///   Mất điện giữa chừng chỉ làm mất file tạm, file cấu hình cũ vẫn nguyên vẹn.</item>
///   <item><b>Chịu lỗi:</b> file hỏng (sửa tay sai cú pháp) được đổi tên thành settings.corrupt-*.json
///   để người dùng cứu lại, và app chạy tiếp với cấu hình mặc định.</item>
/// </list>
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly string _filePath;

    public JsonSettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public static string DefaultDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaskLocker");

    public static string DefaultFilePath { get; } = Path.Combine(DefaultDirectory, "settings.json");

    public string FilePath => _filePath;

    public AppSettings Load()
    {
        if (!File.Exists(_filePath))
        {
            return new AppSettings();
        }

        try
        {
            using var stream = File.OpenRead(_filePath);
            var settings = JsonSerializer.Deserialize(stream, SettingsJsonContext.Shared.AppSettings) ?? new AppSettings();
            settings.Normalize();
            return settings;
        }
        catch (JsonException)
        {
            BackupCorruptFile();
            return new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Không đọc được (bị khoá bởi antivirus...) → dùng mặc định cho phiên này, không đụng tới file.
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var directory = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(directory);

        var tempPath = _filePath + ".tmp";
        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(stream, settings, SettingsJsonContext.Shared.AppSettings);
            stream.Flush(flushToDisk: true);
        }

        // File.Move(overwrite) → MoveFileEx(MOVEFILE_REPLACE_EXISTING): đổi tên nguyên tử trên cùng ổ NTFS.
        File.Move(tempPath, _filePath, overwrite: true);
    }

    private void BackupCorruptFile()
    {
        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var backup = Path.Combine(Path.GetDirectoryName(_filePath)!, $"settings.corrupt-{stamp}.json");
            File.Move(_filePath, backup, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Không sao lưu được thì thôi; lần Save kế tiếp sẽ ghi đè file hỏng.
        }
    }
}

/// <summary>
/// System.Text.Json source generator: serializer sinh lúc compile → không dùng reflection,
/// khởi động nhanh hơn và an toàn khi trim.
/// </summary>
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext
{
    /// <summary>
    /// Instance dùng chung. Giữ nguyên tiếng Việt trong file (không escape thành \u1EA1...)
    /// để người dùng sửa tay được.
    /// </summary>
    public static SettingsJsonContext Shared { get; } = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}