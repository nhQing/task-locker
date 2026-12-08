using System.IO;
using System.Windows.Threading;
using TaskLocker.App.Infrastructure;
using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Monitoring;
using TaskLocker.Core.Services;
using TaskLocker.Platform.Windows.SystemInfo;
using TaskLocker.Platform.Windows.Taskbar;

namespace TaskLocker.App.Taskbar;

/// <summary>
/// Điều phối ô chỉ số trên taskbar: thu thập số liệu (luồng UI chính, mỗi 2 giây), đọc ổ cứng (luồng nền, mỗi
/// 30 giây), định vị qua UI Automation (thread pool: quét cả taskbar chỉ khi có sự kiện, khi phần tử neo/taskbar đổi — kiểm tra rẻ mỗi 2 giây — hoặc mỗi 30 giây), và tự gắn lại khi Explorer
/// khởi động lại.
/// </summary>
internal sealed class TaskbarMeterController : IDisposable
{
    private static readonly TimeSpan MetricsInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DiskInterval = TimeSpan.FromSeconds(30);
    /// <summary>Chu kỳ kiểm tra rẻ (vài phần tử neo + cửa sổ taskbar).</summary>
    private const int WatchIntervalMs = 2000;

    private readonly RunningAppsService _apps;
    private readonly LockService _locks;
    private readonly ISystemMemory _memory;
    private readonly Dispatcher _ui;
    private readonly Action _openWidget;
    private readonly Action _showMenu;
    private readonly DispatcherTimer _metricsTimer;
    private readonly DispatcherTimer _retryTimer;
    private readonly Timer _layoutTimer;

    private volatile TaskbarMeterWindow? _window;
    private CpuTimes? _lastCpuSample;
    private double? _cpuPercent;
    private IReadOnlyList<DiskSpace> _disks = [];
    private DateTime _lastDiskRead = DateTime.MinValue;
    private int _layoutBusy;
    private int _forceScan = 1;
    private volatile TaskbarSnapshot? _snapshot;
    private long _lastFullScanTick;
    private long _attachedTick;
    private TaskbarMeterWindow? _laidOut; // ô đã nhận bố cục gần nhất — ô mới (gắn lại) luôn được quét ngay
    private bool _wanted;
    private int _retriesLeft;
    private string _status = string.Empty;

    public TaskbarMeterController(
        RunningAppsService apps, LockService locks, ISystemMemory memory, Dispatcher ui, Action openWidget, Action showMenu)
    {
        _apps = apps;
        _locks = locks;
        _memory = memory;
        _ui = ui;
        _openWidget = openWidget;
        _showMenu = showMenu;

        _metricsTimer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = MetricsInterval };
        _metricsTimer.Tick += (_, _) => SampleAndPush();

        _retryTimer = new DispatcherTimer(DispatcherPriority.Background, ui);
        _retryTimer.Tick += (_, _) => RetryTick();

        _layoutTimer = new Timer(_ => LayoutTick(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Ô chỉ dành cho Windows 11 (taskbar mới, có nút Widgets).</summary>
    public static bool IsSupported => Environment.OSVersion.Version.Build >= 22000;

    /// <summary>Rỗng khi ô đang chạy tốt (hoặc đang tắt); ngược lại là lý do không hiện được.</summary>
    public string Status => _status;

    public event EventHandler? StatusChanged;

    public void Start()
    {
        _wanted = true;
        if (!IsSupported)
        {
            SetStatus("Chỉ hỗ trợ Windows 11.");
            return;
        }

        if (_window is null)
        {
            TryAttach(retryCount: 6, retryInterval: TimeSpan.FromSeconds(10));
        }
    }

    public void Stop()
    {
        _wanted = false;
        _retryTimer.Stop();
        DestroyWindow();
        SetStatus(string.Empty);
    }

    /// <summary>Khóa/mở khóa hoặc đổi hồ sơ → cập nhật số app ngay, không chờ chu kỳ 2 giây.</summary>
    public void RefreshNow() => Push();

    /// <summary>Explorer vừa khởi động lại (TaskbarCreated) → taskbar mới, gắn lại ô.</summary>
    public void OnTaskbarRecreated()
    {
        if (!_wanted || !IsSupported)
        {
            return;
        }

        DestroyWindow();
        TryAttach(retryCount: 10, retryInterval: TimeSpan.FromSeconds(1));
    }

    public void OnThemeChanged() => _window?.SetTheme(MeterTheme.FromSystem(opaqueBackground: false));

    public void Dispose()
    {
        Stop();
        _layoutTimer.Dispose();
    }

    // ---- Gắn / gỡ ô -----------------------------------------------------------------------

    private void TryAttach(int retryCount, TimeSpan retryInterval)
    {
        var window = new TaskbarMeterWindow(MeterTheme.FromSystem(opaqueBackground: false));
        window.LeftClick += (_, _) => _ui.BeginInvoke(_openWidget);
        window.RightClick += (_, _) => _ui.BeginInvoke(_showMenu);
        window.TaskbarChanged += (_, _) => ScheduleLayoutBurst();
        window.Detached += (_, _) => _ui.BeginInvoke(() => OnDetached(window));

        if (!window.Attach(out var error))
        {
            window.Dispose();
            var reason = "Không gắn được vào taskbar: " + error;
            if (Platform.Windows.Windowing.Win32WindowSource.IsSelfElevated)
            {
                reason += " (đang chạy quyền Admin)";
            }

            Log.Warn(reason);
            SetStatus(reason);
            ScheduleRetry(retryCount, retryInterval);
            return;
        }

        _window = window;
        Volatile.Write(ref _attachedTick, Environment.TickCount64);
        _retryTimer.Stop();
        SetStatus(string.Empty);
        _ = RefreshDisksAsync();
        SampleAndPush();
        _metricsTimer.Start();
        _layoutTimer.Change(0, WatchIntervalMs);
    }

    private void OnDetached(TaskbarMeterWindow window)
    {
        if (!ReferenceEquals(window, _window))
        {
            return;
        }

        Log.Info("Ô chỉ số mất taskbar (Explorer khởi động lại?) — sẽ gắn lại.");
        DestroyWindow();
        if (_wanted)
        {
            ScheduleRetry(10, TimeSpan.FromSeconds(1));
        }
    }

    private void DestroyWindow()
    {
        _metricsTimer.Stop();
        _layoutTimer.Change(Timeout.Infinite, Timeout.Infinite);
        _snapshot = null;
        Volatile.Write(ref _forceScan, 1);
        var window = _window;
        _window = null;
        window?.Dispose();
    }

    private void ScheduleRetry(int count, TimeSpan interval)
    {
        _retriesLeft = count;
        _retryTimer.Interval = interval;
        _retryTimer.Start();
    }

    private void RetryTick()
    {
        if (!_wanted || _window is not null || _retriesLeft-- <= 0)
        {
            _retryTimer.Stop();
            return;
        }

        var left = _retriesLeft;
        var interval = _retryTimer.Interval;
        TryAttach(left, interval);
    }

    // ---- Số liệu ----------------------------------------------------------------------------

    private void SampleAndPush()
    {
        var sample = Win32CpuTimes.Read();
        _cpuPercent = CpuUsage.Compute(_lastCpuSample, sample) ?? _cpuPercent;
        _lastCpuSample = sample;
        Push();
    }

    private void Push()
    {
        var window = _window;
        if (window is null)
        {
            return;
        }

        if (DateTime.UtcNow - _lastDiskRead > DiskInterval)
        {
            _ = RefreshDisksAsync();
        }

        var total = _memory.TotalPhysicalBytes;
        var used = Math.Max(0, total - _memory.AvailablePhysicalBytes);
        var apps = _apps.GetRunningApps();
        var locked = _locks.GetLockedAppIds();

        window.Update(MeterText.Build(new SystemMetrics(
            used,
            total,
            _cpuPercent,
            _disks,
            apps.Count,
            apps.Count(a => locked.Contains(a.AppId)),
            _locks.ActiveProfile)));
    }

    private async Task RefreshDisksAsync()
    {
        _lastDiskRead = DateTime.UtcNow;
        _disks = await Task.Run(ReadDisks).ConfigureAwait(true);
        Push();
    }

    private static List<DiskSpace> ReadDisks()
    {
        var disks = new List<DiskSpace>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType == DriveType.Fixed && drive.IsReady)
                {
                    disks.Add(new DiskSpace(drive.Name.TrimEnd('\\'), drive.AvailableFreeSpace, drive.TotalSize));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ổ bị khóa (BitLocker) / vừa rút → bỏ qua ổ đó.
            }
        }

        return disks;
    }

    // ---- Định vị (thread pool) ---------------------------------------------------------------

    private void ScheduleLayoutBurst()
    {
        // Taskbar chạy animation khi thêm/bớt nút → quét lại sau 250 ms và lần nữa sau 800 ms.
        Volatile.Write(ref _forceScan, 1);
        _layoutTimer.Change(250, WatchIntervalMs);
        _ = Task.Delay(800).ContinueWith(_ =>
        {
            Volatile.Write(ref _forceScan, 1);
            LayoutTick();
        }, TaskScheduler.Default);
    }

    private void LayoutTick()
    {
        if (Interlocked.Exchange(ref _layoutBusy, 1) == 1)
        {
            return;
        }

        try
        {
            if (_window is not { } window)
            {
                return;
            }

            var now = Environment.TickCount64;
            var force = (Interlocked.Exchange(ref _forceScan, 0) == 1) | !ReferenceEquals(_laidOut, window);
            var current = _snapshot;
            if (!TaskbarScanPolicy.NeedsFullScan(
                    force,
                    current is not null,
                    current?.AnchorCount ?? 0,
                    now - Volatile.Read(ref _attachedTick),
                    now - _lastFullScanTick,
                    () => TaskbarLocator.HasChanged(current!)))
            {
                return;
            }

            _lastFullScanTick = now;
            _snapshot = TaskbarLocator.Locate();
            if (_snapshot is { } snapshot)
            {
                window.UpdateLayout(snapshot);
                _laidOut = window;
            }
        }
#pragma warning disable CA1031 // Callback của Timer: lỗi lạ từ UI Automation không được làm sập cả app (khóa, phím tắt, khay).
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.Warn("Định vị ô chỉ số trên taskbar lỗi: " + ex.Message);
            Volatile.Write(ref _forceScan, 1);
        }
        finally
        {
            Volatile.Write(ref _layoutBusy, 0);
        }
    }

    private void SetStatus(string status)
    {
        if (_status == status)
        {
            return;
        }

        _status = status;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
