using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Media;
using TaskLocker.App.Infrastructure;
using TaskLocker.Core.Filtering;
using TaskLocker.Core.Services;

namespace TaskLocker.App.ViewModels;

/// <summary>Một nhóm tiến trình nền (cùng file exe) trong tab "Chạy nền".</summary>
public sealed class BackgroundItemViewModel : ObservableObject
{
    private readonly WidgetViewModel _owner;
    private string _displayName = string.Empty;
    private string _subtitle = string.Empty;
    private ImageSource? _icon;
    private bool _isLocked;

    public BackgroundItemViewModel(WidgetViewModel owner, BackgroundGroup group)
    {
        _owner = owner;
        AppId = group.AppId;
        Model = group;

        KillCommand = new RelayCommand(() => _owner.ConfirmKillBackground(this));
        ToggleLockCommand = new RelayCommand(() => IsLocked = !IsLocked);
        OpenLocationCommand = new RelayCommand(OpenLocation, () => Model.ExecutablePath is not null);
    }

    public string AppId { get; }

    public BackgroundGroup Model { get; private set; }

    public string DisplayName { get => _displayName; private set => SetProperty(ref _displayName, value); }

    public string Subtitle { get => _subtitle; private set => SetProperty(ref _subtitle, value); }

    public string? ToolTip => Model.ExecutablePath;

    public ImageSource? Icon { get => _icon; private set => SetProperty(ref _icon, value); }

    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            if (SetProperty(ref _isLocked, value))
            {
                OnPropertyChanged(nameof(LockMenuText));
                _owner.SetLocked(AppId, value);
            }
        }
    }

    public string LockMenuText => IsLocked ? "Mở khóa" : "Khóa (không bao giờ dọn)";

    public ICommand KillCommand { get; }
    public ICommand ToggleLockCommand { get; }
    public ICommand OpenLocationCommand { get; }

    public void Update(BackgroundGroup group, ImageSource? icon)
    {
        Model = group;
        DisplayName = group.DisplayName;
        Icon = icon ?? Icon;
        var count = group.Processes.Count == 1 ? "1 tiến trình" : Formatting.Count(group.Processes.Count, "tiến trình");
        Subtitle = $"{group.ExecutableName} · {count} · {Formatting.Bytes(group.WorkingSetBytes)}";
        OnPropertyChanged(nameof(ToolTip));

        var locked = group.Protection == BackgroundProtection.Locked;
        if (_isLocked != locked)
        {
            _isLocked = locked;
            OnPropertyChanged(nameof(IsLocked));
            OnPropertyChanged(nameof(LockMenuText));
        }
    }

    private void OpenLocation()
    {
        if (Model.ExecutablePath is { } path)
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true })?.Dispose();
        }
    }
}

/// <summary>Một nhóm tiến trình được bảo vệ (chỉ để người dùng biết vì sao nó không bị dọn).</summary>
public sealed class ProtectedItemViewModel(BackgroundGroup group) : ObservableObject
{
    private BackgroundGroup _model = group;

    public string AppId { get; } = group.AppId;

    public string DisplayName => _model.ExecutableName;

    public string Reason => _model.Protection switch
    {
        BackgroundProtection.Self => "TaskLocker",
        BackgroundProtection.AncestorOfSelf => "Đã khởi chạy TaskLocker",
        BackgroundProtection.SystemProcess => "Hệ thống / driver / bảo mật",
        BackgroundProtection.ChildOfSystem => "Thuộc thành phần Windows",
        BackgroundProtection.ConsoleProgram => "Chương trình dòng lệnh",
        BackgroundProtection.NoAccess => "Chạy quyền Admin",
        BackgroundProtection.ChildOfLockedApp => "Thuộc app đang khóa",
        BackgroundProtection.ChildOfOpenApp => "Thuộc app đang mở",
        BackgroundProtection.Locked => "Đang khóa",
        BackgroundProtection.WindowsComponent => "Thành phần Windows",
        BackgroundProtection.OtherSession => "Dịch vụ hệ thống",
        _ => string.Empty,
    };

    public string Memory => Formatting.Bytes(_model.WorkingSetBytes);

    public void Update(BackgroundGroup group)
    {
        _model = group;
        OnPropertyChanged(nameof(Reason));
        OnPropertyChanged(nameof(Memory));
    }
}
