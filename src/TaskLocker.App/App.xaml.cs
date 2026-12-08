using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using TaskLocker.App.Infrastructure;

namespace TaskLocker.App;

/// <summary>
/// Điểm vào: bảo đảm chỉ một instance, bắt mọi lỗi chưa xử lý, rồi giao cho <see cref="AppController"/>.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Giải phóng trong OnExit — vòng đời Application.")]
public partial class App : Application
{
    private const string InstanceName = @"Local\TaskLocker.Instance.7F3C2A9E";
    private const string ShowEventName = @"Local\TaskLocker.Show.7F3C2A9E";

    private Mutex? _instanceMutex;
    private bool _ownsMutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showWait;
    private AppController? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        RegisterExceptionHandlers();

        var args = StartupArgs.Parse(e.Args);
        if (!AcquireSingleInstance(args.WaitForProcessId))
        {
            SignalExistingInstance();
            Shutdown();
            return;
        }

        // Instance thứ hai được mở (ví dụ bấm lại shortcut) → báo instance này hiện widget.
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(
            _showEvent,
            (_, _) => Dispatcher.BeginInvoke(() => _controller?.ShowWidget()),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        _controller = new AppController(this, args);
        _controller.Start();
        Log.Info($"Started (elevated={_controller.IsElevated}, pid={Environment.ProcessId})");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();
        _showWait?.Unregister(null);
        _showEvent?.Dispose();
        if (_ownsMutex)
        {
            _instanceMutex?.ReleaseMutex();
        }

        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    private bool AcquireSingleInstance(int? waitForProcessId)
    {
        if (waitForProcessId is { } pid)
        {
            // Khởi động lại (ví dụ lên quyền Admin): chờ instance cũ thoát hẳn.
            try
            {
                using var previous = Process.GetProcessById(pid);
                previous.WaitForExit(10_000);
            }
            catch (ArgumentException)
            {
                // Đã thoát.
            }
        }

        try
        {
            _instanceMutex = new Mutex(false, InstanceName);
            try
            {
                _ownsMutex = _instanceMutex.WaitOne(waitForProcessId is null ? 0 : 5_000);
            }
            catch (AbandonedMutexException)
            {
                _ownsMutex = true; // Instance trước bị sập — giờ mutex thuộc về ta.
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Mutex do một instance chạy quyền Admin tạo → không mở được từ quyền thường.
            _ownsMutex = false;
        }

        return _ownsMutex;
    }

    private static void SignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out var handle))
            {
                using (handle)
                {
                    handle.Set();
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Instance kia chạy Admin — không gửi tín hiệu được, bỏ qua.
        }
    }

    private void RegisterExceptionHandlers()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            Log.Error("Unhandled UI exception", e.Exception);
            _controller?.Notify("TaskLocker gặp lỗi", "Lỗi đã được ghi vào log. Ứng dụng vẫn tiếp tục chạy.", warning: true);
            e.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error("Fatal exception", e.ExceptionObject as Exception);
            _controller?.EmergencyCleanup();
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
    }
}
