using TaskLocker.Core.Models;
using TaskLocker.Persistence;

namespace TaskLocker.Core.Tests;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "TaskLockerTests", Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void MissingFile_ReturnsDefaults()
    {
        var settings = new JsonSettingsStore(FilePath).Load();

        Assert.Equal(AppSettings.DefaultProfileName, settings.ActiveProfile);
        Assert.Equal("Ctrl+Alt+X", settings.Hotkeys.CleanApps);
    }

    [Fact]
    public void Load_OldFileWithoutShowTaskbarMeter_DefaultsTrue()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "version": 1, "activeProfile": "Mặc định", "guardAltF4": false }""");

        var loaded = new JsonSettingsStore(FilePath).Load();

        Assert.True(loaded.ShowTaskbarMeter);
        Assert.False(loaded.GuardAltF4); // chứng tỏ file thật sự được đọc
    }

    [Fact]
    public void SaveLoad_ShowTaskbarMeterFalse_RoundTrips()
    {
        var store = new JsonSettingsStore(FilePath);
        store.Save(new AppSettings { ShowTaskbarMeter = false });

        Assert.False(store.Load().ShowTaskbarMeter);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsEverything()
    {
        var store = new JsonSettingsStore(FilePath);
        var settings = new AppSettings { GuardCloseButton = true, CloseTimeoutSeconds = 15, WidgetLeft = 120.5 };
        settings.Profiles["Làm việc"] = ["code.exe", "chrome.exe"];
        settings.ActiveProfile = "Làm việc";

        store.Save(settings);
        var loaded = store.Load();

        Assert.True(loaded.GuardCloseButton);
        Assert.Equal(15, loaded.CloseTimeoutSeconds);
        Assert.Equal(120.5, loaded.WidgetLeft);
        Assert.Equal("Làm việc", loaded.ActiveProfile);
        Assert.Equal(["code.exe", "chrome.exe"], loaded.Profiles["làm việc"]); // tra cứu không phân biệt hoa thường
    }

    [Fact]
    public void Save_KeepsVietnameseReadable_AndLeavesNoTempFile()
    {
        var store = new JsonSettingsStore(FilePath);
        var settings = new AppSettings();
        settings.Profiles["Giải trí"] = [];

        store.Save(settings);

        Assert.Contains("Giải trí", File.ReadAllText(FilePath));
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void CorruptFile_IsBackedUp_AndDefaultsReturned()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ this is not json");

        var settings = new JsonSettingsStore(FilePath).Load();

        Assert.Equal(AppSettings.DefaultProfileName, settings.ActiveProfile);
        Assert.Single(Directory.GetFiles(_dir, "settings.corrupt-*.json"));
    }

    [Fact]
    public void HandEditedFile_IsNormalized()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """
            {
              // người dùng sửa tay, có comment và dấu phẩy thừa
              "activeProfile": "không tồn tại",
              "profiles": { "Chính": ["Chrome.exe", "chrome.exe", ""], },
              "closeTimeoutSeconds": 999,
            }
            """);

        var settings = new JsonSettingsStore(FilePath).Load();

        Assert.Equal("Chính", settings.ActiveProfile);
        Assert.Equal(["chrome.exe"], settings.Profiles["Chính"]);
        Assert.Equal(60, settings.CloseTimeoutSeconds);
    }
}
