using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Models;

namespace TaskLocker.Core.Services;

/// <summary>
/// Nguồn sự thật duy nhất cho trạng thái khóa và cấu hình. Mỗi hồ sơ (Workspace Profile)
/// có danh sách khóa riêng. Mọi thay đổi được lưu xuống đĩa ngay lập tức.
/// Thread-safe: có thể đọc trạng thái khóa từ thread nền (khi đang dọn dẹp).
/// </summary>
public sealed class LockService
{
    private readonly ISettingsStore _store;
    private readonly Lock _gate = new();

    public LockService(ISettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        Settings = store.Load();
        Settings.Normalize();
    }

    /// <summary>Phát ra khi danh sách khóa hoặc hồ sơ thay đổi.</summary>
    public event EventHandler? Changed;

    /// <summary>Phát ra khi không ghi được cấu hình (ổ đầy, bị chặn quyền...).</summary>
    public event EventHandler<Exception>? SaveFailed;

    /// <summary>
    /// Cấu hình hiện tại. UI được phép sửa các cờ đơn giản rồi gọi <see cref="SaveSettings"/>;
    /// KHÔNG sửa trực tiếp <see cref="AppSettings.Profiles"/> — dùng các method của service.
    /// </summary>
    public AppSettings Settings { get; }

    public string ActiveProfile
    {
        get { lock (_gate) return Settings.ActiveProfile; }
    }

    public IReadOnlyList<string> ProfileNames
    {
        get { lock (_gate) return Settings.Profiles.Keys.ToList(); }
    }

    public IReadOnlySet<string> GetLockedAppIds()
    {
        lock (_gate)
        {
            return new HashSet<string>(ActiveLocks(), StringComparer.Ordinal);
        }
    }

    public bool IsLocked(string appId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        lock (_gate)
        {
            return ActiveLocks().Contains(AppIdentity.FromExecutableName(appId));
        }
    }

    public void SetLocked(string appId, bool locked)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        var id = AppIdentity.FromExecutableName(appId);
        lock (_gate)
        {
            var list = ActiveLocks();
            var changed = locked ? AddUnique(list, id) : list.Remove(id);
            if (!changed)
            {
                return;
            }
        }

        PersistAndNotify();
    }

    /// <returns>Trạng thái khóa MỚI.</returns>
    public bool ToggleLocked(string appId)
    {
        var newState = !IsLocked(appId);
        SetLocked(appId, newState);
        return newState;
    }

    public void SwitchProfile(string name)
    {
        lock (_gate)
        {
            var key = FindProfile(name) ?? throw new ArgumentException($"Không có hồ sơ '{name}'.", nameof(name));
            if (key == Settings.ActiveProfile)
            {
                return;
            }

            Settings.ActiveProfile = key;
        }

        PersistAndNotify();
    }

    /// <summary>Tạo hồ sơ mới và chuyển sang nó.</summary>
    public void AddProfile(string name, bool copyCurrentLocks)
    {
        var trimmed = ValidateName(name);
        lock (_gate)
        {
            if (FindProfile(trimmed) is not null)
            {
                throw new ArgumentException($"Hồ sơ '{trimmed}' đã tồn tại.", nameof(name));
            }

            Settings.Profiles[trimmed] = copyCurrentLocks ? [.. ActiveLocks()] : [];
            Settings.ActiveProfile = trimmed;
        }

        PersistAndNotify();
    }

    public void RenameActiveProfile(string newName)
    {
        var trimmed = ValidateName(newName);
        lock (_gate)
        {
            var existing = FindProfile(trimmed);
            if (existing is not null && existing != Settings.ActiveProfile)
            {
                throw new ArgumentException($"Hồ sơ '{trimmed}' đã tồn tại.", nameof(newName));
            }

            var locks = ActiveLocks();
            Settings.Profiles.Remove(Settings.ActiveProfile);
            Settings.Profiles[trimmed] = locks;
            Settings.ActiveProfile = trimmed;
        }

        PersistAndNotify();
    }

    public void DeleteActiveProfile()
    {
        lock (_gate)
        {
            if (Settings.Profiles.Count <= 1)
            {
                throw new InvalidOperationException("Phải còn ít nhất một hồ sơ.");
            }

            Settings.Profiles.Remove(Settings.ActiveProfile);
            Settings.ActiveProfile = Settings.Profiles.Keys.First();
        }

        PersistAndNotify();
    }

    /// <summary>Lưu sau khi UI sửa các cờ trong <see cref="Settings"/>.</summary>
    public void SaveSettings()
    {
        try
        {
            lock (_gate)
            {
                _store.Save(Settings);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveFailed?.Invoke(this, ex);
        }
    }

    private void PersistAndNotify()
    {
        SaveSettings();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private List<string> ActiveLocks() => Settings.Profiles[Settings.ActiveProfile];

    private string? FindProfile(string name) =>
        Settings.Profiles.Keys.FirstOrDefault(k => string.Equals(k, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static bool AddUnique(List<string> list, string id)
    {
        if (list.Contains(id))
        {
            return false;
        }

        list.Add(id);
        return true;
    }

    private static string ValidateName(string name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new ArgumentException("Tên hồ sơ không được để trống.", nameof(name));
        }

        if (trimmed.Length > 40)
        {
            throw new ArgumentException("Tên hồ sơ tối đa 40 ký tự.", nameof(name));
        }

        return trimmed;
    }
}
