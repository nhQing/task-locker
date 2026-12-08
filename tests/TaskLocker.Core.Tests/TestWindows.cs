using TaskLocker.Core.Abstractions;
using TaskLocker.Core.Models;

namespace TaskLocker.Core.Tests;

/// <summary>Builder dữ liệu giả cho test: mặc định là một cửa sổ app người dùng hợp lệ.</summary>
internal static class TestWindows
{
    public const int OwnPid = 9999;

    private static long _nextHandle = 0x1000;

    public static WindowSnapshot Window(
        string exe = "notepad.exe",
        string title = "Untitled - Notepad",
        int pid = 100,
        string className = "Notepad",
        string? description = null,
        ProcessAccess access = ProcessAccess.Accessible) => new()
        {
            Handle = (nint)Interlocked.Increment(ref _nextHandle),
            Title = title,
            ClassName = className,
            Process = new ProcessDetails(pid, exe, $@"C:\Apps\{exe}", description, access),
            IsVisible = true,
        };

    public static RunningApp App(string exe, params int[] pids) => new(
        AppIdentity.FromExecutableName(exe),
        Path.GetFileNameWithoutExtension(exe),
        exe,
        $@"C:\Apps\{exe}",
        pids.Select(pid => new AppWindow((nint)(pid * 10), exe, pid, false)).ToList(),
        pids,
        ProcessAccess.Accessible);

    public static ProcessSnapshot Process(
        int pid,
        string exe,
        int parent = 1,
        int session = 1,
        string? path = null,
        long memory = 10 * 1024 * 1024,
        ProcessAccess access = ProcessAccess.Accessible,
        bool console = false) =>
        new(pid, parent, exe, path ?? $@"C:\Apps\{exe}", session, memory, access, console);

    public sealed class FakeWindowSource(params WindowSnapshot[] windows) : IWindowSource
    {
        public IReadOnlyList<WindowSnapshot> CaptureTopLevelWindows() => windows;
    }

    public sealed class MemorySettingsStore : ISettingsStore
    {
        public AppSettings? Saved { get; private set; }
        public int SaveCount { get; private set; }

        public AppSettings Load() => Saved ?? new AppSettings();

        public void Save(AppSettings settings)
        {
            Saved = settings;
            SaveCount++;
        }
    }
}
