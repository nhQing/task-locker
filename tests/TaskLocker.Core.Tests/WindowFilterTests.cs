using TaskLocker.Core.Filtering;
using static TaskLocker.Core.Tests.TestWindows;

namespace TaskLocker.Core.Tests;

public class WindowFilterTests
{
    private readonly WindowFilter _filter = new(new WindowFilterOptions { OwnProcessId = OwnPid });

    [Fact]
    public void NormalAppWindow_IsAccepted()
    {
        Assert.Equal(WindowRejectReason.None, _filter.Evaluate(Window()));
    }

    [Fact]
    public void InvisibleWindow_IsRejected()
    {
        Assert.Equal(WindowRejectReason.NotVisible, _filter.Evaluate(Window() with { IsVisible = false }));
    }

    [Fact]
    public void CloakedWindow_IsRejected()
    {
        // Ví dụ: app UWP đã suspend nhưng vẫn còn cửa sổ WS_VISIBLE.
        Assert.Equal(WindowRejectReason.Cloaked, _filter.Evaluate(Window() with { IsCloaked = true }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyTitle_IsRejected(string title)
    {
        Assert.Equal(WindowRejectReason.EmptyTitle, _filter.Evaluate(Window(title: title)));
    }

    [Fact]
    public void OwnProcess_IsRejected()
    {
        Assert.Equal(WindowRejectReason.OwnProcess, _filter.Evaluate(Window(exe: "TaskLocker.exe", pid: OwnPid)));
    }

    [Theory]
    [InlineData("explorer.exe")]
    [InlineData("EXPLORER.EXE")]          // không phân biệt hoa thường
    [InlineData("TextInputHost.exe")]
    [InlineData("ApplicationFrameHost.exe")] // UWP chưa phân giải được → bỏ qua cho an toàn
    [InlineData("SearchHost.exe")]
    public void SystemProcess_IsRejected(string exe)
    {
        Assert.Equal(WindowRejectReason.SystemProcess, _filter.Evaluate(Window(exe: exe)));
    }

    [Theory]
    [InlineData("Shell_TrayWnd")]
    [InlineData("Progman")]
    [InlineData("XamlExplorerHostIslandWindow")]
    public void ShellWindowClass_IsRejected(string className)
    {
        Assert.Equal(WindowRejectReason.ShellWindowClass, _filter.Evaluate(Window(className: className)));
    }

    [Fact]
    public void ToolWindow_IsRejected()
    {
        Assert.Equal(WindowRejectReason.ToolWindow, _filter.Evaluate(Window() with { IsToolWindow = true }));
    }

    [Fact]
    public void OwnedWindow_IsRejected()
    {
        // Ví dụ: hộp thoại "Save As" thuộc cửa sổ chính.
        Assert.Equal(WindowRejectReason.OwnedWindow, _filter.Evaluate(Window() with { HasOwner = true }));
    }

    [Fact]
    public void NoActivateWindow_IsRejected()
    {
        Assert.Equal(WindowRejectReason.NoActivate, _filter.Evaluate(Window() with { IsNoActivate = true }));
    }

    [Fact]
    public void AppWindowFlag_OverridesToolAndOwnerHeuristics()
    {
        var window = Window() with { IsAppWindow = true, IsToolWindow = true, HasOwner = true, IsNoActivate = true };
        Assert.Equal(WindowRejectReason.None, _filter.Evaluate(window));
    }

    [Fact]
    public void AppWindowFlag_DoesNotOverrideSystemProcess()
    {
        var window = Window(exe: "explorer.exe") with { IsAppWindow = true };
        Assert.Equal(WindowRejectReason.SystemProcess, _filter.Evaluate(window));
    }

    [Fact]
    public void CustomExclusionList_IsRespected()
    {
        var filter = new WindowFilter(new WindowFilterOptions
        {
            OwnProcessId = OwnPid,
            ExcludedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "notepad.exe" },
        });

        Assert.Equal(WindowRejectReason.SystemProcess, filter.Evaluate(Window(exe: "notepad.exe")));
        Assert.Equal(WindowRejectReason.None, filter.Evaluate(Window(exe: "explorer.exe")));
    }
}
