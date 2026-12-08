using System.Windows.Input;
using System.Windows.Media;
using TaskLocker.App.Infrastructure;
using TaskLocker.Core.Models;

namespace TaskLocker.App.ViewModels;

/// <summary>Một dòng trong tab "Ứng dụng".</summary>
public sealed class AppItemViewModel : ObservableObject
{
    private readonly WidgetViewModel _owner;
    private string _displayName = string.Empty;
    private string _subtitle = string.Empty;
    private string _windowTitles = string.Empty;
    private ImageSource? _icon;
    private bool _isLocked;
    private bool _requiresElevation;

    public AppItemViewModel(WidgetViewModel owner, RunningApp app)
    {
        _owner = owner;
        AppId = app.AppId;
        Model = app;

        ActivateCommand = new RelayCommand(() => _owner.Activate(this));
        CloseCommand = new AsyncRelayCommand(() => _owner.CloseSingleAsync(this, force: false));
        ForceCloseCommand = new RelayCommand(() => _owner.ConfirmForceClose(this));
        ToggleLockCommand = new RelayCommand(() => IsLocked = !IsLocked);
    }

    public string AppId { get; }

    public RunningApp Model { get; private set; }

    public string DisplayName { get => _displayName; private set => SetProperty(ref _displayName, value); }

    public string Subtitle { get => _subtitle; private set => SetProperty(ref _subtitle, value); }

    public string WindowTitles { get => _windowTitles; private set => SetProperty(ref _windowTitles, value); }

    public ImageSource? Icon { get => _icon; private set => SetProperty(ref _icon, value); }

    public bool RequiresElevation { get => _requiresElevation; private set => SetProperty(ref _requiresElevation, value); }

    /// <summary>Two-way với nút ổ khóa: người dùng bấm → lưu vào LockService.</summary>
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

    public string LockMenuText => IsLocked ? "Mở khóa" : "Khóa";

    public ICommand ActivateCommand { get; }
    public ICommand CloseCommand { get; }
    public ICommand ForceCloseCommand { get; }
    public ICommand ToggleLockCommand { get; }

    public void Update(RunningApp app, long memoryBytes, bool isLocked, ImageSource? icon)
    {
        Model = app;
        DisplayName = app.DisplayName;
        RequiresElevation = app.RequiresElevation;
        Icon = icon ?? Icon;

        var windows = app.Windows.Count == 1 ? "1 cửa sổ" : Formatting.Count(app.Windows.Count, "cửa sổ");
        Subtitle = memoryBytes > 0 ? $"{windows} · {Formatting.Bytes(memoryBytes)}" : windows;
        WindowTitles = string.Join(Environment.NewLine, app.Windows.Select(w => "• " + w.Title + (w.IsMinimized ? " (thu nhỏ)" : "")));

        // Cập nhật từ nguồn sự thật — không gọi ngược lại LockService.
        if (_isLocked != isLocked)
        {
            _isLocked = isLocked;
            OnPropertyChanged(nameof(IsLocked));
            OnPropertyChanged(nameof(LockMenuText));
        }
    }
}
