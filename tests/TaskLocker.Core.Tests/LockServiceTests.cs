using TaskLocker.Core.Models;
using TaskLocker.Core.Services;
using static TaskLocker.Core.Tests.TestWindows;

namespace TaskLocker.Core.Tests;

public class LockServiceTests
{
    [Fact]
    public void SetLocked_NormalizesAppId_AndPersists()
    {
        var store = new MemorySettingsStore();
        var locks = new LockService(store);

        locks.SetLocked("Chrome.EXE", true);

        Assert.True(locks.IsLocked("chrome.exe"));
        Assert.Contains("chrome.exe", store.Saved!.Profiles[AppSettings.DefaultProfileName]);
    }

    [Fact]
    public void Toggle_RaisesChanged_AndFlipsState()
    {
        var locks = new LockService(new MemorySettingsStore());
        var changes = 0;
        locks.Changed += (_, _) => changes++;

        Assert.True(locks.ToggleLocked("code.exe"));
        Assert.False(locks.ToggleLocked("code.exe"));
        Assert.Equal(2, changes);
    }

    [Fact]
    public void SettingSameState_DoesNotSaveOrNotify()
    {
        var store = new MemorySettingsStore();
        var locks = new LockService(store);
        locks.SetLocked("a.exe", true);
        var saves = store.SaveCount;
        var changes = 0;
        locks.Changed += (_, _) => changes++;

        locks.SetLocked("a.exe", true);

        Assert.Equal(saves, store.SaveCount);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Profiles_HaveIndependentLockLists()
    {
        var locks = new LockService(new MemorySettingsStore());
        locks.SetLocked("code.exe", true);

        locks.AddProfile("Giải trí", copyCurrentLocks: false);
        locks.SetLocked("discord.exe", true);

        Assert.Equal("Giải trí", locks.ActiveProfile);
        Assert.True(locks.IsLocked("discord.exe"));
        Assert.False(locks.IsLocked("code.exe"));

        locks.SwitchProfile(AppSettings.DefaultProfileName);
        Assert.True(locks.IsLocked("code.exe"));
        Assert.False(locks.IsLocked("discord.exe"));
    }

    [Fact]
    public void AddProfile_CanCopyCurrentLocks()
    {
        var locks = new LockService(new MemorySettingsStore());
        locks.SetLocked("code.exe", true);

        locks.AddProfile("Làm việc", copyCurrentLocks: true);

        Assert.True(locks.IsLocked("code.exe"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("MẶC ĐỊNH")] // trùng tên (không phân biệt hoa thường)
    public void AddProfile_RejectsInvalidNames(string name)
    {
        var locks = new LockService(new MemorySettingsStore());

        Assert.Throws<ArgumentException>(() => locks.AddProfile(name, false));
    }

    [Fact]
    public void RenameActiveProfile_KeepsLocks()
    {
        var locks = new LockService(new MemorySettingsStore());
        locks.SetLocked("code.exe", true);

        locks.RenameActiveProfile("Công việc");

        Assert.Equal("Công việc", locks.ActiveProfile);
        Assert.True(locks.IsLocked("code.exe"));
        Assert.Single(locks.ProfileNames);
    }

    [Fact]
    public void DeleteLastProfile_IsNotAllowed()
    {
        var locks = new LockService(new MemorySettingsStore());

        Assert.Throws<InvalidOperationException>(locks.DeleteActiveProfile);
    }

    [Fact]
    public void DeleteActiveProfile_SwitchesToRemaining()
    {
        var locks = new LockService(new MemorySettingsStore());
        locks.AddProfile("Tạm", false);

        locks.DeleteActiveProfile();

        Assert.Equal(AppSettings.DefaultProfileName, locks.ActiveProfile);
    }

    [Fact]
    public void SaveFailure_IsReported_NotThrown()
    {
        var locks = new LockService(new ThrowingStore());
        Exception? reported = null;
        locks.SaveFailed += (_, ex) => reported = ex;

        locks.SetLocked("a.exe", true);

        Assert.IsType<IOException>(reported);
        Assert.True(locks.IsLocked("a.exe")); // Trạng thái trong bộ nhớ vẫn đúng.
    }

    private sealed class ThrowingStore : Abstractions.ISettingsStore
    {
        public AppSettings Load() => new();
        public void Save(AppSettings settings) => throw new IOException("disk full");
    }
}
