using TaskLocker.Core.Filtering;
using TaskLocker.Core.Models;
using TaskLocker.Core.Services;
using static TaskLocker.Core.Tests.TestWindows;

namespace TaskLocker.Core.Tests;

public class RunningAppsServiceTests
{
    private static RunningAppsService CreateService(params WindowSnapshot[] windows) =>
        new(new FakeWindowSource(windows), new WindowFilter(new WindowFilterOptions { OwnProcessId = OwnPid }));

    [Fact]
    public void MultipleWindowsOfSameExe_AreGroupedIntoOneApp()
    {
        var service = CreateService(
            Window("chrome.exe", "GitHub - Google Chrome", pid: 10, description: "Google Chrome"),
            Window("Code.exe", "TaskLocker - Visual Studio Code", pid: 20),
            Window("chrome.exe", "YouTube - Google Chrome", pid: 10, description: "Google Chrome"));

        var apps = service.GetRunningApps();

        Assert.Equal(2, apps.Count);
        var chrome = apps[0];
        Assert.Equal("chrome.exe", chrome.AppId);
        Assert.Equal("Google Chrome", chrome.DisplayName);
        Assert.Equal(2, chrome.Windows.Count);
        Assert.Equal([10], chrome.ProcessIds);
    }

    [Fact]
    public void Apps_AreOrderedByTopmostWindow()
    {
        var service = CreateService(
            Window("Code.exe", "Editor"),
            Window("chrome.exe", "Browser"),
            Window("Code.exe", "Editor 2"));

        var apps = service.GetRunningApps();

        Assert.Equal(["code.exe", "chrome.exe"], apps.Select(a => a.AppId));
    }

    [Fact]
    public void AppId_IsCaseInsensitive()
    {
        var service = CreateService(
            Window("Code.exe", "A"),
            Window("code.EXE", "B"));

        Assert.Single(service.GetRunningApps());
    }

    [Fact]
    public void DisplayName_FallsBackToExeNameWithoutExtension()
    {
        var apps = CreateService(Window("Notepad.exe", "Untitled", description: null)).GetRunningApps();

        Assert.Equal("Notepad", apps[0].DisplayName);
    }

    [Fact]
    public void RejectedWindows_AreExcluded()
    {
        var service = CreateService(
            Window("explorer.exe", "File Explorer"),
            Window("notepad.exe", "Hidden") with { IsVisible = false },
            Window("notepad.exe", "Save As") with { HasOwner = true });

        Assert.Empty(service.GetRunningApps());
    }

    [Fact]
    public void Access_IsWorstAcrossProcesses()
    {
        var service = CreateService(
            Window("cmd.exe", "Normal console", pid: 1, access: ProcessAccess.Accessible),
            Window("cmd.exe", "Administrator: Command Prompt", pid: 2, access: ProcessAccess.RequiresElevation));

        var app = Assert.Single(service.GetRunningApps());

        Assert.True(app.RequiresElevation);
        Assert.Equal([1, 2], app.ProcessIds);
    }

    [Fact]
    public void Diagnose_ReportsReasonForEveryWindow()
    {
        var service = CreateService(
            Window("notepad.exe", "Ok"),
            Window("explorer.exe", "Desktop"));

        var diagnosis = service.Diagnose();

        Assert.Equal([WindowRejectReason.None, WindowRejectReason.SystemProcess], diagnosis.Select(d => d.Reason));
    }
}
