using TaskLocker.Core.Filtering;
using TaskLocker.Core.Models;
using TaskLocker.Core.Services;
using static TaskLocker.Core.Tests.TestWindows;

namespace TaskLocker.Core.Tests;

public class BackgroundTaskClassifierTests
{
    private const int Explorer = 10;

    /// <summary>Cây cơ sở: explorer (pid 10) trong session 1; TaskLocker (OwnPid) do explorer mở.</summary>
    private static List<ProcessSnapshot> Base() =>
    [
        Process(Explorer, "explorer.exe", parent: 4, path: @"C:\Windows\explorer.exe"),
        Process(OwnPid, "TaskLocker.exe", parent: Explorer),
    ];

    private static BackgroundProtection Classify(
        List<ProcessSnapshot> processes,
        int pid,
        IEnumerable<string>? locked = null,
        IEnumerable<int>? openApps = null,
        bool includeConsole = false)
    {
        var verdicts = BackgroundTaskClassifier.Classify(new ProcessTree(processes), new BackgroundScanContext
        {
            OwnProcessId = OwnPid,
            OwnSessionId = 1,
            WindowsDirectory = @"C:\Windows",
            LockedAppIds = new HashSet<string>(locked ?? []),
            OpenAppProcessIds = new HashSet<int>(openApps ?? []),
            IncludeConsolePrograms = includeConsole,
        });
        return verdicts.Single(v => v.Process.ProcessId == pid).Protection;
    }

    [Fact]
    public void TrayApp_StartedByExplorer_IsCandidate()
    {
        var p = Base();
        p.Add(Process(50, "Zalo.exe", parent: Explorer));

        Assert.Equal(BackgroundProtection.None, Classify(p, 50));
    }

    [Fact]
    public void Self_IsProtected()
    {
        Assert.Equal(BackgroundProtection.Self, Classify(Base(), OwnPid));
    }

    [Fact]
    public void AncestorOfSelf_IsProtected()
    {
        // Terminal → TaskLocker: đóng terminal sẽ kéo theo TaskLocker.
        var p = Base();
        p.Add(Process(60, "WindowsTerminal.exe", parent: Explorer));
        p[1] = p[1] with { ParentProcessId = 60 };

        Assert.Equal(BackgroundProtection.AncestorOfSelf, Classify(p, 60));
    }

    [Fact]
    public void ServiceInSessionZero_IsProtected()
    {
        var p = Base();
        p.Add(Process(70, "SomeService.exe", session: 0));

        Assert.Equal(BackgroundProtection.OtherSession, Classify(p, 70));
    }

    [Theory]
    [InlineData("svchost.exe")]
    [InlineData("UniKeyNT.exe")]
    [InlineData("EVKey64.exe")]
    [InlineData("RtkAudUService64.exe")]
    [InlineData("wslhost.exe")]
    public void CatalogedProcess_IsProtected(string exe)
    {
        var p = Base();
        p.Add(Process(80, exe, parent: Explorer, path: $@"C:\Tools\{exe}"));

        Assert.Equal(BackgroundProtection.SystemProcess, Classify(p, 80));
    }

    [Theory]
    [InlineData(@"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\DefenderSessionHelper.exe")]
    [InlineData(@"C:\Program Files (x86)\ASUS\ArmouryDevice\asus_framework.exe")]
    [InlineData(@"C:\Program Files\NVIDIA Corporation\NvContainer\helper.exe")]
    public void ProcessInProtectedDirectory_IsProtected(string path)
    {
        var p = Base();
        p.Add(Process(81, Path.GetFileName(path), parent: Explorer, path: path));

        Assert.Equal(BackgroundProtection.SystemProcess, Classify(p, 81));
    }

    [Fact]
    public void ProcessInWindowsDirectory_IsProtected()
    {
        var p = Base();
        p.Add(Process(90, "backgroundthing.exe", parent: Explorer, path: @"C:\WINDOWS\System32\backgroundthing.exe"));

        Assert.Equal(BackgroundProtection.WindowsComponent, Classify(p, 90));
    }

    [Theory]
    [InlineData(ProcessAccess.RequiresElevation)]
    [InlineData(ProcessAccess.Unknown)]
    public void InaccessibleProcess_IsProtected(ProcessAccess access)
    {
        var p = Base();
        p.Add(Process(91, "admin-tool.exe", parent: Explorer, access: access));

        Assert.Equal(BackgroundProtection.NoAccess, Classify(p, 91));
    }

    [Fact]
    public void LockedApp_AndItsChildren_AreProtected()
    {
        var p = Base();
        p.Add(Process(100, "Discord.exe", parent: Explorer));
        p.Add(Process(101, "Discord.exe", parent: 100));
        p.Add(Process(102, "helper.exe", parent: 101));

        Assert.Equal(BackgroundProtection.Locked, Classify(p, 100, locked: ["discord.exe"]));
        Assert.Equal(BackgroundProtection.ChildOfLockedApp, Classify(p, 102, locked: ["discord.exe"]));
    }

    [Fact]
    public void OpenApp_AndItsHelpers_AreProtected()
    {
        // VS Code đang mở: helper và terminal bên trong không phải "nền".
        var p = Base();
        p.Add(Process(200, "Code.exe", parent: Explorer));
        p.Add(Process(201, "Code.exe", parent: 200));
        p.Add(Process(202, "node.exe", parent: 201, console: true));

        Assert.Equal(BackgroundProtection.OpenApp, Classify(p, 200, openApps: [200]));
        Assert.Equal(BackgroundProtection.ChildOfOpenApp, Classify(p, 201, openApps: [200]));
        Assert.Equal(BackgroundProtection.ChildOfOpenApp, Classify(p, 202, openApps: [200]));
    }

    [Fact]
    public void ChildOfSystemComponent_IsProtected()
    {
        // WebView2 của Widgets/Search: kill sẽ làm hỏng thành phần Windows.
        var p = Base();
        p.Add(Process(300, "SearchHost.exe", parent: 4, path: @"C:\Windows\SystemApps\SearchHost.exe"));
        p.Add(Process(301, "msedgewebview2.exe", parent: 300));

        Assert.Equal(BackgroundProtection.ChildOfSystem, Classify(p, 301));
    }

    [Fact]
    public void ChildOfLauncher_IsNotTreatedAsSystem()
    {
        // explorer.exe là hệ thống nhưng là "trình khởi chạy" → app do người dùng mở vẫn dọn được.
        var p = Base();
        p.Add(Process(400, "OneDrive.exe", parent: Explorer));

        Assert.Equal(BackgroundProtection.None, Classify(p, 400));
    }

    [Fact]
    public void ConsoleProgram_IsProtectedByDefault_ButCanBeIncluded()
    {
        var p = Base();
        p.Add(Process(500, "node.exe", parent: Explorer, console: true));

        Assert.Equal(BackgroundProtection.ConsoleProgram, Classify(p, 500));
        Assert.Equal(BackgroundProtection.None, Classify(p, 500, includeConsole: true));
    }

    [Fact]
    public void ParentCycle_FromPidReuse_DoesNotHang()
    {
        var p = Base();
        p.Add(Process(600, "a.exe", parent: 601));
        p.Add(Process(601, "b.exe", parent: 600));

        Assert.Equal(BackgroundProtection.None, Classify(p, 600));
    }
}
