using System.Collections.ObjectModel;
using System.Text;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TaskLocker.App.Infrastructure;
using TaskLocker.Core.Filtering;
using TaskLocker.Core.Services;
using TaskLocker.Platform.Windows.Windowing;

namespace TaskLocker.App.ViewModels;

public enum WidgetTab
{
    Apps,
    Background,
    Settings,
}

/// <summary>ViewModel chính của widget nổi.</summary>
public sealed class WidgetViewModel : ObservableObject
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2.5);

    private readonly AppServices _services;
    private readonly IAppShell _shell;
    private readonly IconImageCache _icons;
    private readonly DispatcherTimer _timer;

    private SystemScan? _lastScan;
    private bool _refreshing;
    private bool _refreshQueued;
    private bool _firstRefreshLogged;
    private WidgetTab _tab = WidgetTab.Apps;
    private int _iconPixelSize = 28;
    private string _status = "Bấm ổ khóa để giữ lại app quan trọng, rồi bấm Dọn dẹp.";
    private bool _isBusy;
    private string _memorySummary = string.Empty;
    private string _primaryActionText = string.Empty;
    private int _primaryCount;
    private bool _isProfileMenuOpen;
    private bool _isConfirmVisible;
    private string _confirmTitle = string.Empty;
    private string _confirmMessage = string.Empty;
    private string _confirmButtonText = string.Empty;
    private bool _confirmIsDanger;
    private Func<Task>? _pendingConfirm;

    public WidgetViewModel(AppServices services, IAppShell shell)
    {
        _services = services;
        _shell = shell;
        _icons = new IconImageCache(services.Icons);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = RefreshInterval };
        _timer.Tick += async (_, _) => await RefreshAsync().ConfigureAwait(true);

        Settings = new SettingsViewModel(services.Locks, shell);
        services.Locks.Changed += (_, _) => OnLocksChanged();

        PrimaryActionCommand = new AsyncRelayCommand(RunPrimaryActionAsync, () => !IsBusy && PrimaryCount > 0);
        ConfirmCommand = new AsyncRelayCommand(ConfirmAsync);
        CancelConfirmCommand = new RelayCommand(CancelConfirm);
        SwitchProfileCommand = new RelayCommand(p =>
        {
            IsProfileMenuOpen = false;
            if (p is string name)
            {
                _services.Locks.SwitchProfile(name);
                Status = $"Đã chuyển sang hồ sơ \"{name}\".";
            }
        });
        HideCommand = new RelayCommand(_shell.HideWidget);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);

        UpdateProfiles();
    }

    public ObservableCollection<AppItemViewModel> Apps { get; } = [];
    public ObservableCollection<BackgroundItemViewModel> BackgroundItems { get; } = [];
    public ObservableCollection<ProtectedItemViewModel> ProtectedItems { get; } = [];
    public ObservableCollection<string> ProfileNames { get; } = [];

    public SettingsViewModel Settings { get; }

    public string ActiveProfile => _services.Locks.ActiveProfile;

    // ---- Tabs ------------------------------------------------------------------------

    public bool IsAppsTab { get => _tab == WidgetTab.Apps; set { if (value) SelectTab(WidgetTab.Apps); } }
    public bool IsBackgroundTab { get => _tab == WidgetTab.Background; set { if (value) SelectTab(WidgetTab.Background); } }
    public bool IsSettingsTab { get => _tab == WidgetTab.Settings; set { if (value) SelectTab(WidgetTab.Settings); } }

    public string AppsTabHeader => $"Ứng dụng ({Apps.Count})";
    public string BackgroundTabHeader => $"Chạy nền ({BackgroundItems.Count(i => !i.IsLocked)})";

    // ---- Trạng thái ----------------------------------------------------------------------

    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public string MemorySummary { get => _memorySummary; private set => SetProperty(ref _memorySummary, value); }

    public string PrimaryActionText { get => _primaryActionText; private set => SetProperty(ref _primaryActionText, value); }

    public int PrimaryCount
    {
        get => _primaryCount;
        private set
        {
            if (SetProperty(ref _primaryCount, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool IsPrimaryActionVisible => _tab != WidgetTab.Settings;

    public bool IsProfileMenuOpen { get => _isProfileMenuOpen; set => SetProperty(ref _isProfileMenuOpen, value); }

    /// <summary>Kích thước icon theo pixel vật lý (28 DIP × hệ số DPI).</summary>
    public int IconPixelSize { get => _iconPixelSize; set => _iconPixelSize = Math.Clamp(value, 16, 128); }

    // ---- Hộp xác nhận -------------------------------------------------------------------

    public bool IsConfirmVisible { get => _isConfirmVisible; private set => SetProperty(ref _isConfirmVisible, value); }
    public string ConfirmTitle { get => _confirmTitle; private set => SetProperty(ref _confirmTitle, value); }
    public string ConfirmMessage { get => _confirmMessage; private set => SetProperty(ref _confirmMessage, value); }
    public string ConfirmButtonText { get => _confirmButtonText; private set => SetProperty(ref _confirmButtonText, value); }
    public bool ConfirmIsDanger { get => _confirmIsDanger; private set => SetProperty(ref _confirmIsDanger, value); }

    // ---- Commands ----------------------------------------------------------------------

    public ICommand PrimaryActionCommand { get; }
    public ICommand ConfirmCommand { get; }
    public ICommand CancelConfirmCommand { get; }
    public ICommand SwitchProfileCommand { get; }
    public ICommand HideCommand { get; }
    public ICommand RefreshCommand { get; }

    // ---- Vòng đời ----------------------------------------------------------------------

    public void OnWidgetVisibilityChanged(bool visible)
    {
        if (visible)
        {
            _timer.Start();
            _ = RefreshAsync();
        }
        else
        {
            _timer.Stop();
            IsProfileMenuOpen = false;
        }
    }

    public void SelectTab(WidgetTab tab)
    {
        _tab = tab;
        OnPropertyChanged(nameof(IsAppsTab));
        OnPropertyChanged(nameof(IsBackgroundTab));
        OnPropertyChanged(nameof(IsSettingsTab));
        OnPropertyChanged(nameof(IsPrimaryActionVisible));
        UpdatePrimaryAction();
    }

    /// <summary>Esc: đóng hộp xác nhận nếu đang mở, không thì ẩn widget.</summary>
    public void HandleEscape()
    {
        if (IsConfirmVisible)
        {
            CancelConfirm();
        }
        else
        {
            _shell.HideWidget();
        }
    }

    // ---- Quét ------------------------------------------------------------------------

    public async Task RefreshAsync()
    {
        if (_refreshing)
        {
            _refreshQueued = true;
            return;
        }

        _refreshing = true;
        try
        {
            do
            {
                _refreshQueued = false;
                var size = _iconPixelSize;
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                var result = await Task.Run(() => ScanWithIcons(size)).ConfigureAwait(true);
                var scanMs = stopwatch.Elapsed.TotalMilliseconds;
                Apply(result);
                if (_firstRefreshLogged is false)
                {
                    _firstRefreshLogged = true;
                    Log.Info($"First refresh: scan {scanMs:F0} ms, apply {stopwatch.Elapsed.TotalMilliseconds - scanMs:F0} ms, {result.Scan.Apps.Count} apps");
                }
            }
            while (_refreshQueued);
        }
#pragma warning disable CA1031 // Lỗi quét (hiếm) không được làm hỏng widget; lần quét sau sẽ thử lại.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.Error("Refresh failed", ex);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private sealed record ScanResult(
        SystemScan Scan,
        Dictionary<string, ImageSource?> Icons,
        List<BackgroundGroup> BackgroundList);

    private ScanResult ScanWithIcons(int size)
    {
        var scan = _services.Scanner.Scan();
        var icons = new Dictionary<string, ImageSource?>(StringComparer.Ordinal);

        foreach (var app in scan.Apps)
        {
            icons.TryAdd(app.AppId, _icons.Get(app.AppId, app.ExecutablePath, app.Windows.Select(w => w.Handle).ToList(), size));
        }

        // Tab "Chạy nền": ứng viên + những nhóm đang khóa (để người dùng thấy và mở khóa được).
        var background = scan.BackgroundCandidates
            .Concat(scan.ProtectedBackground.Where(g => g.Protection == BackgroundProtection.Locked))
            .OrderBy(g => g.Protection == BackgroundProtection.Locked)
            .ThenByDescending(g => g.WorkingSetBytes)
            .ToList();

        foreach (var group in background)
        {
            icons.TryAdd(group.AppId, _icons.Get(group.AppId, group.ExecutablePath, [], size));
        }

        return new ScanResult(scan, icons, background);
    }

    private void Apply(ScanResult result)
    {
        var scan = result.Scan;
        _lastScan = scan;

        CollectionSync.Sync(
            Apps,
            scan.Apps,
            a => a.AppId,
            i => i.AppId,
            a =>
            {
                var item = new AppItemViewModel(this, a);
                item.Update(a, scan.AppMemoryBytes.GetValueOrDefault(a.AppId), scan.LockedAppIds.Contains(a.AppId), result.Icons.GetValueOrDefault(a.AppId));
                return item;
            },
            (item, a) => item.Update(a, scan.AppMemoryBytes.GetValueOrDefault(a.AppId), scan.LockedAppIds.Contains(a.AppId), result.Icons.GetValueOrDefault(a.AppId)));

        CollectionSync.Sync(
            BackgroundItems,
            result.BackgroundList,
            g => g.AppId,
            i => i.AppId,
            g =>
            {
                var item = new BackgroundItemViewModel(this, g);
                item.Update(g, result.Icons.GetValueOrDefault(g.AppId));
                return item;
            },
            (item, g) => item.Update(g, result.Icons.GetValueOrDefault(g.AppId)));

        var protectedGroups = scan.ProtectedBackground.Where(g => g.Protection != BackgroundProtection.Locked).ToList();
        CollectionSync.Sync(
            ProtectedItems,
            protectedGroups,
            g => g.AppId,
            i => i.AppId,
            g => new ProtectedItemViewModel(g),
            (item, g) => item.Update(g));

        var available = _services.Memory.AvailablePhysicalBytes;
        var total = _services.Memory.TotalPhysicalBytes;
        MemorySummary = $"RAM trống {Formatting.Bytes(available)} / {Formatting.Bytes(total)}";

        OnPropertyChanged(nameof(AppsTabHeader));
        OnPropertyChanged(nameof(BackgroundTabHeader));
        UpdatePrimaryAction();
        _shell.SyncGuardWindows(scan);
    }

    private void UpdatePrimaryAction()
    {
        if (_lastScan is null)
        {
            PrimaryActionText = "Đang quét…";
            PrimaryCount = 0;
            return;
        }

        switch (_tab)
        {
            case WidgetTab.Apps:
                var appPlan = _services.Cleanup.PlanApps(_lastScan);
                PrimaryCount = appPlan.Targets.Count;
                PrimaryActionText = PrimaryCount == 0
                    ? "Không có app nào cần đóng"
                    : $"Dọn dẹp {PrimaryCount} app  ·  ~{Formatting.Bytes(appPlan.EstimatedBytes)}";
                break;

            case WidgetTab.Background:
                var bgPlan = _services.Cleanup.PlanBackground(_lastScan);
                PrimaryCount = bgPlan.Targets.Count;
                PrimaryActionText = PrimaryCount == 0
                    ? "Không có tiến trình nền nào cần dọn"
                    : $"Dọn {PrimaryCount} tiến trình nền  ·  ~{Formatting.Bytes(bgPlan.EstimatedBytes)}";
                break;

            default:
                PrimaryCount = 0;
                break;
        }
    }

    // ---- Khóa & hồ sơ ------------------------------------------------------------------

    public void SetLocked(string appId, bool locked) => _services.Locks.SetLocked(appId, locked);

    private void OnLocksChanged()
    {
        UpdateProfiles();
        UpdatePrimaryAction();
        _ = RefreshAsync();
    }

    private void UpdateProfiles()
    {
        var names = _services.Locks.ProfileNames;
        CollectionSync.Sync(ProfileNames, names, n => n, n => n, n => n, (_, _) => { });
        OnPropertyChanged(nameof(ActiveProfile));
    }

    // ---- Dọn dẹp ----------------------------------------------------------------------

    private Task RunPrimaryActionAsync() => _tab switch
    {
        WidgetTab.Apps => RequestAppCleanupAsync(includeBackground: false),
        WidgetTab.Background => RequestBackgroundCleanupAsync(),
        _ => Task.CompletedTask,
    };

    /// <summary>Phím tắt "Dọn dẹp" (gọi từ AppController, kể cả khi widget đang ẩn).</summary>
    public async Task CleanFromHotkeyAsync()
    {
        if (IsBusy)
        {
            return;
        }

        await RefreshAsync().ConfigureAwait(true);
        var includeBackground = _services.Locks.Settings.HotkeyCleansBackground;
        var plan = _services.Cleanup.PlanApps(_lastScan!);
        var bgCount = includeBackground ? _services.Cleanup.PlanBackground(_lastScan!).Targets.Count : 0;

        if (plan.Targets.Count == 0 && bgCount == 0)
        {
            _shell.Notify("TaskLocker", "Không có gì cần dọn — mọi app đang mở đều đã khóa.");
            return;
        }

        if (_services.Locks.Settings.ConfirmBeforeCleanup)
        {
            _shell.ShowWidget();
            SelectTab(WidgetTab.Apps);
        }

        var summary = await RequestAppCleanupAsync(includeBackground).ConfigureAwait(true);
        if (!_services.Locks.Settings.ConfirmBeforeCleanup && summary is not null)
        {
            _shell.Notify("Đã dọn dẹp", summary);
        }
    }

    /// <returns>Câu tóm tắt nếu đã chạy ngay (không cần xác nhận), ngược lại null.</returns>
    private async Task<string?> RequestAppCleanupAsync(bool includeBackground)
    {
        if (_lastScan is null)
        {
            return null;
        }

        var plan = _services.Cleanup.PlanApps(_lastScan);
        var bgPlan = includeBackground ? _services.Cleanup.PlanBackground(_lastScan) : null;
        if (plan.Targets.Count == 0 && (bgPlan is null || bgPlan.Targets.Count == 0))
        {
            Status = "Không có ứng dụng nào cần đóng.";
            return null;
        }

        if (!_services.Locks.Settings.ConfirmBeforeCleanup)
        {
            return await RunAppCleanupAsync(plan, includeBackground).ConfigureAwait(true);
        }

        var message = new StringBuilder();
        message.AppendLine(ListNames(plan.Targets.Select(a => a.DisplayName)));
        if (bgPlan is { Targets.Count: > 0 })
        {
            message.AppendLine($"+ {bgPlan.Targets.Count} nhóm tiến trình nền.");
        }

        message.AppendLine();
        message.Append("App có dữ liệu chưa lưu sẽ hỏi bạn trước khi đóng.");
        if (plan.SkippedElevated.Count > 0)
        {
            message.Append($" Bỏ qua {plan.SkippedElevated.Count} app chạy quyền Admin.");
        }

        ShowConfirm(
            $"Đóng {plan.Targets.Count} ứng dụng chưa khóa?",
            message.ToString(),
            "Dọn dẹp",
            danger: false,
            () => RunAppCleanupAsync(plan, includeBackground));
        return null;
    }

    private async Task<string> RunAppCleanupAsync(AppCleanupPlan plan, bool includeBackground)
    {
        IsBusy = true;
        try
        {
            Status = $"Đang đóng {plan.Targets.Count} ứng dụng…";
            var timeout = TimeSpan.FromSeconds(_services.Locks.Settings.CloseTimeoutSeconds);
            var report = await _services.Cleanup.CloseAppsAsync(plan.Targets, CloseMode.Graceful, timeout).ConfigureAwait(true);

            CleanupReport? bgReport = null;
            if (includeBackground)
            {
                // Quét lại: app vừa đóng có thể để lại tiến trình nền (thu xuống khay...).
                var scan = await Task.Run(_services.Scanner.Scan).ConfigureAwait(true);
                var bgPlan = _services.Cleanup.PlanBackground(scan);
                bgReport = await _services.Cleanup.KillBackgroundAsync(bgPlan.Targets).ConfigureAwait(true);
            }

            Status = DescribeAppReport(report, plan.SkippedElevated.Count, bgReport);
            return Status;
        }
        finally
        {
            IsBusy = false;
            await RefreshAsync().ConfigureAwait(true);
        }
    }

    private Task RequestBackgroundCleanupAsync()
    {
        if (_lastScan is null)
        {
            return Task.CompletedTask;
        }

        var plan = _services.Cleanup.PlanBackground(_lastScan);
        if (plan.Targets.Count == 0)
        {
            Status = "Không có tiến trình nền nào cần dọn.";
            return Task.CompletedTask;
        }

        if (!_services.Locks.Settings.ConfirmBeforeCleanup)
        {
            return RunBackgroundCleanupAsync(plan.Targets);
        }

        ShowConfirm(
            $"Kết thúc {plan.Targets.Count} nhóm tiến trình nền?",
            ListNames(plan.Targets.Select(g => g.DisplayName)) + Environment.NewLine + Environment.NewLine +
            "Tiến trình nền bị dừng ngay, không hỏi lưu dữ liệu. Hãy khóa những gì bạn muốn giữ (ví dụ OneDrive đang đồng bộ).",
            "Dọn nền",
            danger: true,
            () => RunBackgroundCleanupAsync(plan.Targets));
        return Task.CompletedTask;
    }

    private async Task RunBackgroundCleanupAsync(IReadOnlyList<BackgroundGroup> groups)
    {
        IsBusy = true;
        try
        {
            Status = $"Đang dừng {groups.Count} nhóm tiến trình nền…";
            var report = await _services.Cleanup.KillBackgroundAsync(groups).ConfigureAwait(true);
            Status = DescribeBackgroundReport(report);
        }
        finally
        {
            IsBusy = false;
            await RefreshAsync().ConfigureAwait(true);
        }
    }

    // ---- Thao tác trên từng dòng ---------------------------------------------------------

    public void Activate(AppItemViewModel item)
    {
        if (item.Model.Windows.Count > 0 && item.Model.Windows[0] is { } window)
        {
            WindowUtilities.BringToFront(window.Handle);
        }
    }

    public async Task CloseSingleAsync(AppItemViewModel item, bool force)
    {
        if (item.IsLocked)
        {
            Status = $"{item.DisplayName} đang khóa — mở khóa trước khi đóng.";
            return;
        }

        IsBusy = true;
        try
        {
            Status = force ? $"Đang buộc đóng {item.DisplayName}…" : $"Đang đóng {item.DisplayName}…";
            var timeout = TimeSpan.FromSeconds(_services.Locks.Settings.CloseTimeoutSeconds);
            var report = await _services.Cleanup
                .CloseAppsAsync([item.Model], force ? CloseMode.Force : CloseMode.Graceful, timeout)
                .ConfigureAwait(true);
            Status = (report.Items.Count > 0 ? report.Items[0].Outcome : (CleanupOutcome?)null) switch
            {
                CleanupOutcome.Closed => $"Đã đóng {item.DisplayName}.",
                CleanupOutcome.WaitingForUser => $"{item.DisplayName} đang chờ bạn trả lời (lưu dữ liệu?). Nếu app bị treo: chuột phải → Buộc đóng.",
                CleanupOutcome.AccessDenied => $"{item.DisplayName} chạy quyền Admin — cần khởi động lại TaskLocker với quyền Admin.",
                CleanupOutcome.Skipped => $"{item.DisplayName} đang khóa hoặc là tiến trình hệ thống.",
                _ => $"Không đóng được {item.DisplayName}.",
            };
        }
        finally
        {
            IsBusy = false;
            await RefreshAsync().ConfigureAwait(true);
        }
    }

    public void ConfirmForceClose(AppItemViewModel item)
    {
        if (item.IsLocked)
        {
            Status = $"{item.DisplayName} đang khóa — mở khóa trước khi đóng.";
            return;
        }

        ShowConfirm(
            $"Buộc đóng {item.DisplayName}?",
            "Tiến trình bị kết thúc ngay lập tức (Force Kill). Mọi dữ liệu chưa lưu sẽ mất. Chỉ dùng khi app bị treo.",
            "Buộc đóng",
            danger: true,
            () => CloseSingleAsync(item, force: true));
    }

    public void ConfirmKillBackground(BackgroundItemViewModel item)
    {
        if (item.IsLocked)
        {
            Status = $"{item.DisplayName} đang khóa — mở khóa trước khi dừng.";
            return;
        }

        ShowConfirm(
            $"Dừng {item.DisplayName}?",
            $"Kết thúc {item.Model.Processes.Count} tiến trình {item.Model.ExecutableName}. Dữ liệu chưa lưu (nếu có) sẽ mất.",
            "Dừng",
            danger: true,
            () => RunBackgroundCleanupAsync([item.Model]));
    }

    // ---- Xác nhận ------------------------------------------------------------------------

    private void ShowConfirm(string title, string message, string button, bool danger, Func<Task> action)
    {
        ConfirmTitle = title;
        ConfirmMessage = message;
        ConfirmButtonText = button;
        ConfirmIsDanger = danger;
        _pendingConfirm = action;
        IsConfirmVisible = true;
    }

    private async Task ConfirmAsync()
    {
        var action = _pendingConfirm;
        _pendingConfirm = null;
        IsConfirmVisible = false;
        if (action is not null)
        {
            await action().ConfigureAwait(true);
        }
    }

    private void CancelConfirm()
    {
        _pendingConfirm = null;
        IsConfirmVisible = false;
    }

    // ---- Diễn đạt kết quả ---------------------------------------------------------------

    private static string ListNames(IEnumerable<string> names)
    {
        var list = names.ToList();
        const int max = 8;
        var shown = string.Join(", ", list.Take(max));
        return list.Count > max ? $"{shown} và {list.Count - max} mục khác." : shown + ".";
    }

    private static string DescribeAppReport(CleanupReport report, int skippedElevated, CleanupReport? background)
    {
        var total = report.Items.Count(i => i.Outcome != CleanupOutcome.Skipped);
        var closed = report.Count(CleanupOutcome.Closed);
        var sb = new StringBuilder($"Đã đóng {closed}/{total} app");

        if (background is not null)
        {
            sb.Append($" và {background.Count(CleanupOutcome.Closed)} nhóm tiến trình nền");
        }

        var freed = report.MemoryFreedBytes + (background?.MemoryFreedBytes ?? 0);
        if (freed > 0)
        {
            sb.Append($" · RAM trống thêm {Formatting.Bytes(freed)}");
        }

        sb.Append('.');

        var waiting = report.Items.Where(i => i.Outcome == CleanupOutcome.WaitingForUser).Select(i => i.DisplayName).ToList();
        if (waiting.Count > 0)
        {
            sb.Append($" {string.Join(", ", waiting)} đang chờ bạn lưu dữ liệu.");
        }

        var denied = report.Count(CleanupOutcome.AccessDenied) + skippedElevated;
        if (denied > 0)
        {
            sb.Append($" {denied} app chạy Admin cần quyền Admin để đóng.");
        }

        return sb.ToString();
    }

    private static string DescribeBackgroundReport(CleanupReport report)
    {
        var sb = new StringBuilder($"Đã dừng {report.Count(CleanupOutcome.Closed)}/{report.Items.Count} nhóm tiến trình nền");
        if (report.MemoryFreedBytes > 0)
        {
            sb.Append($" · RAM trống thêm {Formatting.Bytes(report.MemoryFreedBytes)}");
        }

        sb.Append('.');
        var denied = report.Count(CleanupOutcome.AccessDenied);
        if (denied > 0)
        {
            sb.Append($" {denied} nhóm cần quyền Admin.");
        }

        return sb.ToString();
    }
}
