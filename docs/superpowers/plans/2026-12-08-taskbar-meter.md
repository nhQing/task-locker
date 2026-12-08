# Ô chỉ số trên taskbar — Kế hoạch thực hiện

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Gắn một ô 2 dòng vào taskbar Windows 11, ngay bên phải ô thời tiết, hiện RAM %, CPU %, số app khóa/tổng
(số khóa màu vàng) và dung lượng trống từng ổ cứng; bấm trái mở TaskLocker, bấm phải hiện menu khay.

**Architecture:** Logic thuần (tính CPU %, ngưỡng màu, chuỗi hiển thị, chọn chỗ trống trên taskbar) nằm trong
`TaskLocker.Core/Monitoring` và có unit test. `TaskLocker.Platform.Windows/Taskbar` chứa cửa sổ con Win32 gắn vào
`Shell_TrayWnd`, chạy trên **luồng riêng có vòng message riêng**, vẽ bằng **GDI vào DIB rồi `UpdateLayeredWindow`**
(không dùng WPF cho ô — giữ RAM thấp), cùng bộ định vị qua UI Automation. `TaskLocker.App/Taskbar` có controller
thu thập số liệu trên luồng UI chính và nối ô vào AppController/Cài đặt/menu khay.

**Tech Stack:** C# / .NET 10, WPF (chỉ ở App), Win32 qua `[LibraryImport]`, UI Automation
(`System.Windows.Automation`), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-08-taskbar-meter-design.md`

**Thay đổi so với spec (quyết định khi lập kế hoạch):**
- Vẽ bằng GDI (mặt nạ chữ xám → alpha) thay cho WPF `RenderTargetBitmap` — spec §5.6 cho phép; tránh phải dựng
  WPF Dispatcher thứ hai (vài MB RAM) và cho phép Probe dùng chung bộ vẽ.
- Nghe thay đổi taskbar bằng `RegisterShellHookWindow` (HSHELL_WINDOWCREATED/DESTROYED — đúng những cửa sổ có nút
  trên taskbar) thay cho `SetWinEventHook` toàn hệ thống: ít callback hơn, cùng mục đích.

## Global Constraints

- Chỉ Windows 11: `Environment.OSVersion.Version.Build >= 22000`; dưới mức đó không tạo ô, công tắc ẩn.
- Chỉ màn hình chính (`Shell_TrayWnd`), không đụng `Shell_SecondaryTrayWnd`.
- Ngưỡng RAM/CPU: `> 85%` → cam (Warning), `> 95%` → đỏ (Critical). Ổ cứng: trống `< 10%` → cam, `< 5%` → đỏ.
- Chu kỳ: RAM/CPU/app 2 giây; ổ cứng 30 giây; định vị (UIA) 3 giây + ngay khi có sự kiện shell (gom 250 ms).
- Ổ cứng: chỉ `DriveType.Fixed` và `IsReady`; GB = 1024³, 1 chữ số thập phân, văn hóa `vi-VN` (`28,5 GB`); từ
  1024 GB trở lên hiển thị TB 1 chữ số thập phân.
- Số app = số app trong tab "Ứng dụng" (`RunningAppsService.GetRunningApps()`); số khóa = số app **đang chạy** có
  AppId thuộc `LockService.GetLockedAppIds()`.
- Lề 8 px (vật lý) mỗi bên ô; không bao giờ đè lên phần tử taskbar khác.
- `AppSettings.ShowTaskbarMeter` mặc định `true`.
- Không inject vào Explorer, không sửa file hệ thống. Không gọi UIA trên luồng của ô.
- Build bật `TreatWarningsAsErrors` + analyzer `latest-recommended` — code mới phải sạch cảnh báo.
- Màu chữ (tối / sáng): chữ thường `#FFFFFF` / `#1A1A1A`; nhãn (`RAM`, `CPU`, `App`, `C:`, `·`) `#B8B8B8` / `#5C5C5C`;
  khóa (vàng) `#FFD43B` / `#9A6700`; cam `#FF9F43` / `#C25E00`; đỏ `#FF6B6B` / `#C42B1C`.
  Nền dự phòng đặc (nếu spike cho thấy trong suốt không chạy): `#202020` / `#F3F3F3`.

## Review Focus

1. **Ô tự thấy chính mình qua UIA** (cửa sổ con của ta nằm trong cây `Shell_TrayWnd`) → coi mình là vật cản và
   nhảy chỗ/tự ẩn. Kỳ vọng: phần tử của tiến trình mình bị bỏ qua. → test `Place_IgnoresOwnElement` (Task 2).
2. **Mở nhiều app làm nút Start trượt trái** → chỗ trống hẹp dần. Kỳ vọng: Full → Compact → Hidden, không bao giờ
   đè. → test `Place_ShrinksThenHides_WhenGapNarrows` (Task 2).
3. **Không còn ổ nào đọc được / ổ bị rút** (BitLocker khóa, ổ chưa sẵn sàng) → không crash, dòng 2 hiện `—`.
   → test `Build_NoDisks_ShowsDash` (Task 1).
4. **Lần đo CPU đầu tiên chưa có mẫu trước** → không được hiện 0% hay số rác. Kỳ vọng: `CPU --`.
   → test `Build_CpuUnknown_ShowsDashes` (Task 1).
5. **Explorer khởi động lại** → cửa sổ con chết theo taskbar. Kỳ vọng: ô tự gắn lại trong ≤ 5 giây, không có
   "bóng ma". → bước kiểm tra tay có lệnh cụ thể trong Task 5.

---

### Task 1: Số liệu, CPU %, ngưỡng màu và chuỗi hiển thị (Core)

**Files:**
- Create: `src/TaskLocker.Core/Monitoring/SystemMetrics.cs`
- Create: `src/TaskLocker.Core/Monitoring/CpuUsage.cs`
- Create: `src/TaskLocker.Core/Monitoring/MetricLevels.cs`
- Create: `src/TaskLocker.Core/Monitoring/MeterText.cs`
- Test: `tests/TaskLocker.Core.Tests/CpuUsageTests.cs`, `MetricLevelsTests.cs`, `MeterTextTests.cs`

**Interfaces:**
- Produces (namespace `TaskLocker.Core.Monitoring`):
  ```csharp
  public readonly record struct CpuTimes(ulong Idle, ulong Kernel, ulong User); // Kernel ĐÃ gồm Idle (như GetSystemTimes)
  public static class CpuUsage { public static double? Compute(CpuTimes? previous, CpuTimes current); }
  public sealed record DiskSpace(string Name, long FreeBytes, long TotalBytes); // Name = "C:"
  public sealed record SystemMetrics(
      long RamUsedBytes, long RamTotalBytes, double? CpuPercent,
      IReadOnlyList<DiskSpace> Disks, int RunningApps, int LockedRunningApps, string ActiveProfile)
  { public double RamPercent { get; } } // Used/Total*100, Total 0 → 0
  public enum MetricLevel { Normal, Warning, Critical }
  public static class MetricLevels {
      public static MetricLevel ForUsage(double percent);          // >85 Warning, >95 Critical
      public static MetricLevel ForFreeSpace(long free, long total); // <10% Warning, <5% Critical; total<=0 → Normal
  }
  public enum MeterTone { Label, Value, Locked, Warning, Critical }
  public sealed record MeterSegment(string Text, MeterTone Tone);
  public sealed record MeterContent(
      IReadOnlyList<MeterSegment> Line1, IReadOnlyList<MeterSegment> Line2,
      IReadOnlyList<string> Tooltip);
  public static class MeterText {
      public static MeterContent Build(SystemMetrics metrics);
      public static string FormatSize(long bytes); // "28,5 GB" / "1,2 TB"
  }
  ```

- [ ] **Step 1: Viết test thất bại**

  `CpuUsageTests`:
  ```csharp
  [Fact] public void Compute_NoPrevious_ReturnsNull() =>
      Assert.Null(CpuUsage.Compute(null, new CpuTimes(100, 200, 50)));
  [Fact] public void Compute_QuarterBusy() // delta idle 300, kernel 400 (gồm idle), user 0 → busy 100/400
      => Assert.Equal(25, CpuUsage.Compute(new CpuTimes(0, 0, 0), new CpuTimes(300, 400, 0))!.Value, 3);
  [Fact] public void Compute_UserTimeCounts()
      => Assert.Equal(50, CpuUsage.Compute(new CpuTimes(0, 0, 0), new CpuTimes(200, 200, 200))!.Value, 3);
  [Fact] public void Compute_NoElapsedTime_ReturnsNull() =>
      Assert.Null(CpuUsage.Compute(new CpuTimes(5, 5, 5), new CpuTimes(5, 5, 5)));
  [Fact] public void Compute_CounterWentBackwards_ReturnsNull() =>   // ví dụ sau khi máy ngủ dậy
      Assert.Null(CpuUsage.Compute(new CpuTimes(500, 900, 100), new CpuTimes(100, 200, 50)));
  ```
  `MetricLevelsTests`:
  ```csharp
  [Theory]
  [InlineData(85.0, MetricLevel.Normal)] [InlineData(85.1, MetricLevel.Warning)]
  [InlineData(95.0, MetricLevel.Warning)] [InlineData(95.1, MetricLevel.Critical)]
  public void ForUsage_Thresholds(double p, MetricLevel expected) => Assert.Equal(expected, MetricLevels.ForUsage(p));
  [Fact] public void ForFreeSpace_UserDriveC_IsWarning() // 28,5 / 318,5 GB ≈ 8,9%
      => Assert.Equal(MetricLevel.Warning, MetricLevels.ForFreeSpace(28_500, 318_500));
  [Fact] public void ForFreeSpace_Below5Percent_IsCritical() => Assert.Equal(MetricLevel.Critical, MetricLevels.ForFreeSpace(4, 100));
  [Fact] public void ForFreeSpace_Exactly10Percent_IsNormal() => Assert.Equal(MetricLevel.Normal, MetricLevels.ForFreeSpace(10, 100));
  [Fact] public void ForFreeSpace_ZeroTotal_IsNormal() => Assert.Equal(MetricLevel.Normal, MetricLevels.ForFreeSpace(0, 0));
  ```
  `MeterTextTests` (helper `static string Text(IEnumerable<MeterSegment> s) => string.Concat(s.Select(x => x.Text));`,
  `const long GB = 1L << 30;`):
  ```csharp
  static SystemMetrics Sample(double? cpu = 14, IReadOnlyList<DiskSpace>? disks = null) => new(
      RamUsedBytes: 62 * GB / 10, RamTotalBytes: 10 * GB, CpuPercent: cpu,
      Disks: disks ?? [new("C:", (long)(28.5 * GB), (long)(318.5 * GB)), new("D:", (long)(79.4 * GB), (long)(144.6 * GB))],
      RunningApps: 12, LockedRunningApps: 3, ActiveProfile: "Mặc định");

  [Fact] public void Build_Line1_Text() => Assert.Equal("RAM 62%   CPU 14%   App 3/12", Text(MeterText.Build(Sample()).Line1));
  [Fact] public void Build_LockedCount_IsYellowSegment()
  {
      var line = MeterText.Build(Sample()).Line1;
      Assert.Contains(line, s => s is { Text: "3", Tone: MeterTone.Locked });
      Assert.Contains(line, s => s is { Text: "/12", Tone: MeterTone.Value });
  }
  [Fact] public void Build_Line2_Text() => Assert.Equal("C: 28,5 GB · D: 79,4 GB", Text(MeterText.Build(Sample()).Line2));
  [Fact] public void Build_LowDisk_IsWarningTone() =>
      Assert.Contains(MeterText.Build(Sample()).Line2, s => s is { Text: "28,5 GB", Tone: MeterTone.Warning });
  [Fact] public void Build_HighRam_IsCriticalTone()
  {
      var m = Sample() with { RamUsedBytes = 97 * GB / 10 };
      Assert.Contains(MeterText.Build(m).Line1, s => s is { Text: "97%", Tone: MeterTone.Critical });
  }
  [Fact] public void Build_CpuUnknown_ShowsDashes() => Assert.Contains("CPU --", Text(MeterText.Build(Sample(cpu: null)).Line1));
  [Fact] public void Build_NoDisks_ShowsDash() => Assert.Equal("—", Text(MeterText.Build(Sample(disks: [])).Line2));
  [Fact] public void Build_RoundsPercent() => Assert.Contains("CPU 100%", Text(MeterText.Build(Sample(cpu: 99.6)).Line1));
  [Fact] public void FormatSize_Terabytes() => Assert.Equal("1,5 TB", MeterText.FormatSize(1536 * GB));
  [Fact] public void Build_Tooltip_HasDetails()
  {
      var tip = MeterText.Build(Sample()).Tooltip;
      Assert.Equal(new[]
      {
          "RAM: 6,2 / 10,0 GB (62%)",
          "CPU: 14%",
          "C: trống 28,5 / 318,5 GB",
          "D: trống 79,4 / 144,6 GB",
          "Ứng dụng đang mở: 12 · đang khóa: 3",
          "Hồ sơ: Mặc định",
          "Bấm: mở TaskLocker · Chuột phải: menu",
      }, tip);
  }
  ```

- [ ] **Step 2: Chạy test, xác nhận thất bại**
  Run: `dotnet test tests/TaskLocker.Core.Tests --filter "FullyQualifiedName~CpuUsageTests|FullyQualifiedName~MetricLevelsTests|FullyQualifiedName~MeterTextTests"`
  Expected: lỗi biên dịch — `CpuUsage`, `MetricLevels`, `MeterText` chưa tồn tại.

- [ ] **Step 3: Cài đặt các kiểu ở mục Interfaces**
  - `CpuUsage.Compute`: total = Δkernel + Δuser; busy = total − Δidle; null nếu previous null, total = 0, hoặc bất
    kỳ delta âm; kết quả kẹp 0–100.
  - Phần trăm hiển thị = `Math.Round(x, MidpointRounding.AwayFromZero)`; tone của giá trị RAM/CPU lấy từ
    `MetricLevels.ForUsage` (Normal → `Value`), giá trị ổ cứng từ `ForFreeSpace`.
  - Line1 phân đoạn đúng: `["RAM ",Label] ["62%",*] ["   CPU ",Label] ["14%",*] ["   App ",Label] ["3",Locked] ["/12",Value]`.
  - Line2: `["C: ",Label] ["28,5 GB",*] [" · ",Label] ["D: ",Label] ["79,4 GB",*]`; rỗng → `[("—", Label)]`.
  - Tooltip: đúng 7 dòng như test; CPU null → `"CPU: đang đo…"`; mỗi ổ một dòng.
  - Văn hóa `vi-VN` (như `TaskLocker.App/Infrastructure/Formatting.cs`).

- [ ] **Step 4: Chạy test, xác nhận đạt**
  Run: lệnh Step 2. Expected: PASS toàn bộ; `dotnet test` cả solution vẫn đạt (88 + test mới).

- [ ] **Step 5: Commit**
  `git add src/TaskLocker.Core/Monitoring tests/TaskLocker.Core.Tests && git commit -m "feat(core): metrics model, CPU usage, thresholds and meter text"`

---

### Task 2: Chọn chỗ trên taskbar (Core)

**Files:**
- Create: `src/TaskLocker.Core/Monitoring/TaskbarLayout.cs`
- Test: `tests/TaskLocker.Core.Tests/TaskbarLayoutTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  public sealed record TaskbarElement(int Left, int Right, string AutomationId, bool IsOwn); // toạ độ màn hình, px vật lý
  public enum MeterMode { Hidden, Compact, Full }
  public sealed record MeterPlacement(MeterMode Mode, int Left, int Width);
  public static class TaskbarLayout
  {
      public const string WidgetsButtonId = "WidgetsButton";
      public static MeterPlacement Place(int taskbarLeft, int taskbarRight, IReadOnlyList<TaskbarElement> elements,
                                         int fullWidth, int compactWidth, int margin = 8);
  }
  ```

- [ ] **Step 1: Viết test thất bại** — dữ liệu thật đo trên máy người dùng (taskbar 0→1920):
  ```csharp
  static readonly TaskbarElement Frame = new(0, 1920, "TaskbarFrame", false);
  static readonly TaskbarElement Widgets = new(6, 158, "WidgetsButton", false);
  static readonly TaskbarElement WeatherText = new(16, 152, "", false);   // nằm trong Widgets
  static readonly TaskbarElement Start = new(474, 519, "StartButton", false);
  static readonly TaskbarElement Tray = new(1653, 1685, "SystemTrayIcon", false);
  static TaskbarElement[] Centered(int startLeft = 474) => [Frame, Widgets, WeatherText, Start with { Left = startLeft, Right = startLeft + 45 }, Tray];

  [Fact] public void Place_RightOfWidgets_Full()
      => Assert.Equal(new MeterPlacement(MeterMode.Full, 166, 200), TaskbarLayout.Place(0, 1920, Centered(), 200, 150));
  [Fact] public void Place_IgnoresOwnElement()
  {
      var withSelf = Centered().Append(new TaskbarElement(166, 366, "", IsOwn: true)).ToArray();
      Assert.Equal(new MeterPlacement(MeterMode.Full, 166, 200), TaskbarLayout.Place(0, 1920, withSelf, 200, 150));
  }
  [Fact] public void Place_IgnoresElementsSpanningHalfTheTaskbar() // TaskbarFrame không phải vật cản
      => Assert.Equal(MeterMode.Full, TaskbarLayout.Place(0, 1920, Centered(), 200, 150).Mode);
  [Theory]
  [InlineData(380, MeterMode.Full)]     // gap 158→380 = 222 ≥ 200+16
  [InlineData(330, MeterMode.Compact)]  // gap 172: không đủ 216, đủ 150+16
  [InlineData(300, MeterMode.Hidden)]   // gap 142 < 166
  public void Place_ShrinksThenHides_WhenGapNarrows(int startLeft, MeterMode expected)
      => Assert.Equal(expected, TaskbarLayout.Place(0, 1920, Centered(startLeft), 200, 150).Mode);
  [Fact] public void Place_NoWidgets_UsesLeftEdge()
      => Assert.Equal(new MeterPlacement(MeterMode.Full, 8, 200), TaskbarLayout.Place(0, 1920, [Frame, Start, Tray], 200, 150));
  [Fact] public void Place_LeftAligned_WidgetsNearTray_PlacesLeftOfWidgets()
  {
      // Taskbar căn trái: app kết thúc ở x=700, Widgets ở 1500→1600, khay ngay sau.
      var els = new[] { Frame, new TaskbarElement(0, 700, "StartButton", false), new TaskbarElement(1500, 1600, "WidgetsButton", false), new TaskbarElement(1604, 1640, "SystemTrayIcon", false) };
      Assert.Equal(new MeterPlacement(MeterMode.Full, 1292, 200), TaskbarLayout.Place(0, 1920, els, 200, 150)); // 1500-8-200
  }
  [Fact] public void Place_ZeroWidths_Hidden()
      => Assert.Equal(MeterMode.Hidden, TaskbarLayout.Place(0, 1920, Centered(), 0, 0).Mode);
  ```

- [ ] **Step 2: Chạy test, xác nhận thất bại**
  Run: `dotnet test tests/TaskLocker.Core.Tests --filter FullyQualifiedName~TaskbarLayoutTests`
  Expected: lỗi biên dịch — `TaskbarLayout` chưa tồn tại.

- [ ] **Step 3: Cài đặt `TaskbarLayout.Place`**
  Bỏ phần tử `IsOwn`, phần tử rộng ≥ ½ taskbar, và phần tử nằm trọn trong Widgets. Có Widgets: khe phải =
  [Widgets.Right, Left nhỏ nhất của vật cản có Left ≥ Widgets.Right (không có → taskbarRight)], khe trái =
  [Right lớn nhất của vật cản có Right ≤ Widgets.Left (không có → taskbarLeft), Widgets.Left]. Thứ tự thử:
  phải-Full, trái-Full, phải-Compact, trái-Compact, Hidden. Vừa = `width + 2*margin ≤ độ rộng khe`. Khe phải →
  `Left = khe.Left + margin`; khe trái → `Left = khe.Right − margin − width`. Không có Widgets: khe từ taskbarLeft
  tới vật cản đầu tiên, `Left = taskbarLeft + margin`. Width = 0 → Hidden.

- [ ] **Step 4: Chạy test, xác nhận đạt** — lệnh Step 2, Expected: PASS.

- [ ] **Step 5: Commit**
  `git add src/TaskLocker.Core/Monitoring/TaskbarLayout.cs tests/TaskLocker.Core.Tests/TaskbarLayoutTests.cs && git commit -m "feat(core): taskbar gap placement for meter"`

---

### Task 3: Cửa sổ con trên taskbar + bộ vẽ + bộ định vị + bản thử (Platform, Probe) — CÓ ĐIỂM DỪNG

**Files:**
- Modify: `src/TaskLocker.Platform.Windows/TaskLocker.Platform.Windows.csproj` — thêm `<UseWPF>true</UseWPF>` kèm
  chú thích "chỉ để dùng UIAutomationClient/UIAutomationTypes cho TaskbarLocator".
- Create: `src/TaskLocker.Platform.Windows/Interop/User32.Window.cs` (RegisterClassExW, CreateWindowExW,
  DestroyWindow, DefWindowProcW, GetMessageW/TranslateMessage/DispatchMessageW, PostThreadMessageW, PostQuitMessage,
  FindWindowW, IsWindow, SetWindowPos, ScreenToClient, GetWindowRect, UpdateLayeredWindow, TrackMouseEvent,
  RegisterShellHookWindow/DeregisterShellHookWindow, GetDpiForWindow)
- Modify: `src/TaskLocker.Platform.Windows/Interop/Gdi32.cs` (CreateFontW, SetTextColor, SetBkMode, SetBkColor,
  ExtTextOutW/DrawTextW, GetTextExtentPoint32W)
- Create: `src/TaskLocker.Platform.Windows/Taskbar/MeterRenderer.cs`
- Create: `src/TaskLocker.Platform.Windows/Taskbar/TaskbarLocator.cs`
- Create: `src/TaskLocker.Platform.Windows/Taskbar/TaskbarMeterWindow.cs`
- Modify: `tools/TaskLocker.Probe/Program.cs` — thêm `--taskbar` và `--taskbar-meter [--opaque] [--seconds N]`

**Interfaces:**
- Consumes: `TaskbarElement`, `TaskbarLayout.Place`, `MeterContent`, `MeterSegment`, `MeterTone` (Task 1–2).
- Produces (namespace `TaskLocker.Platform.Windows.Taskbar`):
  ```csharp
  public sealed record TaskbarSnapshot(nint TaskbarHandle, int Left, int Top, int Width, int Height, int Dpi,
                                       IReadOnlyList<TaskbarElement> Elements);
  public static class TaskbarLocator { public static TaskbarSnapshot? Locate(); } // null nếu không có Shell_TrayWnd
  public sealed record MeterTheme(bool IsLight, bool OpaqueBackground)
  { public static MeterTheme FromSystem(bool opaqueBackground); } // đọc HKCU\...\Themes\Personalize\SystemUsesLightTheme
  public sealed class TaskbarMeterWindow : IDisposable
  {
      public TaskbarMeterWindow(MeterTheme theme);
      public bool Attach(out string? error);        // tạo luồng + cửa sổ con; chờ ≤ 2 s
      public bool IsAttached { get; }
      public MeterMode CurrentMode { get; }
      public void Update(MeterContent content);     // an toàn đa luồng; chỉ vẽ lại khi nội dung khác
      public void UpdateLayout(TaskbarSnapshot snapshot); // an toàn đa luồng; gọi TaskbarLayout.Place
      public void SetTheme(MeterTheme theme);
      public event EventHandler? LeftClick;      // phát trên luồng của ô
      public event EventHandler? RightClick;
      public event EventHandler? TaskbarChanged; // shell hook: cửa sổ có nút taskbar được tạo/huỷ
      public event EventHandler? Detached;       // cửa sổ cha biến mất / WM_DESTROY ngoài ý muốn
      public void Dispose();                     // DestroyWindow trên luồng của ô, join luồng (≤ 2 s)
  }
  ```

- [ ] **Step 1: `TaskbarLocator.Locate`** — `FindWindow("Shell_TrayWnd")`, `AutomationElement.FromHandle`, một
  `FindAll(TreeScope.Descendants, TrueCondition)` với `CacheRequest` cho `BoundingRectangle`, `AutomationId`,
  `ProcessId` (giảm gọi chéo tiến trình). Giữ phần tử có rect không rỗng và cao ≥ 16 px; `IsOwn = ProcessId ==
  Environment.ProcessId`. Dpi = `GetDpiForWindow(taskbar)`. Bắt `ElementNotAvailableException`/`COMException` →
  trả null.

- [ ] **Step 2: Probe `--taskbar`** in mỗi phần tử (AutomationId, Left–Right), thời gian `Locate()` (ms), và
  `TaskbarLayout.Place(..., 200, 150)`.
  Run: `dotnet build tools/TaskLocker.Probe -c Debug && tools\TaskLocker.Probe\bin\Debug\net10.0-windows\TaskLocker.Probe.exe --taskbar`
  Expected: có dòng `WidgetsButton  6–158`, `StartButton  474–…`, `Place: Full @ 166 w 200`; thời gian < 150 ms.

- [ ] **Step 3: `MeterRenderer`** (internal, dùng trên luồng của ô):
  `MeterBitmap Render(IReadOnlyList<IReadOnlyList<MeterSegment>> lines, int height, int dpi, MeterTheme theme)` và
  `int Measure(IReadOnlyList<IReadOnlyList<MeterSegment>> lines, int dpi)`; `MeterBitmap` = DIB 32bpp top-down +
  HDC + kích thước (IDisposable). Cách vẽ: font "Segoe UI Variable Text" (dự phòng "Segoe UI"), cao
  `MulDiv(12, dpi, 96)` px, `ANTIALIASED_QUALITY` (không ClearType). Mỗi đoạn vẽ chữ trắng trên nền đen vào DIB,
  sau đó với từng pixel trong vùng đoạn: `a = R`, màu = màu tone (bảng Global Constraints) nhân trước alpha.
  Dòng được căn giữa theo chiều dọc trong `height`; 2 dòng cách nhau 0 px thêm. `OpaqueBackground` → tô nền màu đặc
  trước và đặt alpha 255 toàn bộ.

- [ ] **Step 4: `TaskbarMeterWindow`** — luồng STA riêng (`IsBackground = true`, tên "TaskbarMeter") chạy vòng
  `GetMessage`. Cửa sổ: `CreateWindowExW(WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, cls, "",
  WS_CHILD | WS_CLIPSIBLINGS, …, parent: Shell_TrayWnd)`, `SetWindowPos(HWND_TOP, SWP_NOACTIVATE)` để nổi trên
  lớp XAML của taskbar. Lệnh từ luồng khác: lưu vào trường có `lock`, rồi `PostMessage(hwnd, WM_APP+n)`.
  `UpdateLayout`: đo Full (cả 2 dòng) và Compact (Line1) bằng renderer, `TaskbarLayout.Place`, đổi toạ độ màn hình
  → client của cha bằng `ScreenToClient`, `Hidden` → `ShowWindow(SW_HIDE)`. Vẽ: `UpdateLayeredWindow(ULW_ALPHA,
  AC_SRC_ALPHA, SourceConstantAlpha 255)`. Chuột: `WM_LBUTTONUP` → LeftClick, `WM_RBUTTONUP` → RightClick;
  `WM_MOUSEMOVE` + `TrackMouseEvent(TME_HOVER|TME_LEAVE)` → tooltip là một cửa sổ popup layered riêng
  (`WS_POPUP`, `WS_EX_TOPMOST|WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE|WS_EX_TRANSPARENT|WS_EX_LAYERED`) vẽ
  `MeterContent.Tooltip` bằng cùng renderer trên nền đặc bo góc, đặt ngay trên ô; `WM_MOUSELEAVE` → ẩn.
  `RegisterShellHookWindow(hwnd)` + `RegisterWindowMessage("SHELLHOOK")`: wParam `HSHELL_WINDOWCREATED(1)` /
  `HSHELL_WINDOWDESTROYED(2)` → `TaskbarChanged`. `WM_DESTROY` không do Dispose → `Detached`, thoát vòng lặp.

- [ ] **Step 5: Probe `--taskbar-meter`** — `Locate()`, tạo `TaskbarMeterWindow(MeterTheme.FromSystem(opaque))`,
  `Attach`, `Update(MeterText.Build(<số liệu giả: RAM 62%, CPU 14%, 3/12 app, C 28,5/318,5 GB, D 79,4/144,6 GB>))`,
  `UpdateLayout(snapshot)` mỗi 3 giây, in "Click trái"/"Click phải" khi có sự kiện, tự thoát sau `--seconds`
  (mặc định 30) và gỡ ô sạch.
  Run: `dotnet build tools/TaskLocker.Probe -c Debug && tools\TaskLocker.Probe\bin\Debug\net10.0-windows\TaskLocker.Probe.exe --taskbar-meter`
  Expected: in `Attached`, không có ngoại lệ; sau 30 giây in `Detached cleanly`, taskbar không còn dấu vết.

- [ ] **Step 6: Build sạch** — Run: `dotnet build TaskLocker.slnx -c Debug` · Expected: `0 Warning(s) 0 Error(s)`.

- [ ] **Step 7: ⛔ ĐIỂM DỪNG — người dùng xem tận mắt.** Báo người dùng chạy (hoặc chạy hộ) 3 lần:
  `--taskbar-meter` (quyền thường), `--taskbar-meter --opaque`, và `--taskbar-meter` từ terminal Admin. Hỏi:
  (1) ô có nằm sát phải ô thời tiết, chữ rõ, nền hòa vào taskbar không; (2) bấm trái/phải có in sự kiện không;
  (3) khi chạy Admin có hiện và nhận chuột không. Ghi kết quả vào spec §7. Nếu nền trong suốt hỏng →
  `OpaqueBackground = true` là mặc định ở Task 4. Nếu Admin hỏng → Task 4 tắt ô khi `IsElevated`.
  **Không làm Task 4 trước khi người dùng trả lời.**

- [ ] **Step 8: Commit**
  `git add src/TaskLocker.Platform.Windows tools/TaskLocker.Probe && git commit -m "feat(platform): taskbar meter child window, GDI renderer, UIA locator"`

---

### Task 4: Nối vào ứng dụng — controller, cài đặt, menu khay

**Files:**
- Create: `src/TaskLocker.Platform.Windows/SystemInfo/Win32CpuTimes.cs` — `public static CpuTimes Read()` qua
  `GetSystemTimes` (thêm khai báo vào `Interop/Kernel32.cs`; FILETIME → ulong).
- Create: `src/TaskLocker.App/Taskbar/TaskbarMeterController.cs`
- Modify: `src/TaskLocker.Core/Models/AppSettings.cs` — `public bool ShowTaskbarMeter { get; set; } = true;`
- Modify: `src/TaskLocker.Platform.Windows/Shell/TrayIcon.cs` — `public event EventHandler? TaskbarRecreated;`
  phát trong nhánh `TaskbarCreated` của `HandleMessage` (sau khi `Show()` lại).
- Modify: `src/TaskLocker.App/ViewModels/IAppShell.cs` — `void ApplyTaskbarMeter(); string TaskbarMeterStatus { get; } bool TaskbarMeterSupported { get; }`
- Modify: `src/TaskLocker.App/ViewModels/SettingsViewModel.cs` — `ShowTaskbarMeter` (lưu + `_shell.ApplyTaskbarMeter()`),
  `TaskbarMeterStatus`, `TaskbarMeterSupported`.
- Modify: `src/TaskLocker.App/Views/WidgetWindow.xaml` — mục "Chung", sau "Luôn nổi trên cùng":
  `CheckBox "Hiện chỉ số trên taskbar (RAM, CPU, ổ cứng)"` (Visibility theo `TaskbarMeterSupported`) + `TextBlock`
  Caption hiện `TaskbarMeterStatus` khi không rỗng.
- Modify: `src/TaskLocker.App/AppController.cs` — tạo/huỷ controller, menu khay, TaskbarCreated, WM_SETTINGCHANGE.
- Test: `tests/TaskLocker.Core.Tests/JsonSettingsStoreTests.cs`

**Interfaces:**
- Consumes: `TaskbarMeterWindow`, `TaskbarLocator`, `MeterTheme` (Task 3); `MeterText`, `SystemMetrics`,
  `CpuUsage`, `DiskSpace` (Task 1); `RunningAppsService`, `LockService`, `ISystemMemory` (có sẵn).
- Produces:
  ```csharp
  internal sealed class TaskbarMeterController : IDisposable
  {
      public TaskbarMeterController(RunningAppsService apps, LockService locks, ISystemMemory memory,
                                    Dispatcher ui, Action openWidget, Action showMenu);
      public string Status { get; }            // "" khi đang chạy tốt
      public event EventHandler? StatusChanged;
      public static bool IsSupported { get; }  // Build >= 22000
      public void Start();                     // idempotent
      public void Stop();                      // huỷ ô ngay
      public void RefreshNow();                // khóa/mở khóa → cập nhật số app ngay
      public void OnTaskbarRecreated();        // gắn lại ô
      public void OnThemeChanged();
  }
  ```

- [ ] **Step 1: Test thất bại cho cài đặt** trong `JsonSettingsStoreTests`:
  `Load_OldFileWithoutShowTaskbarMeter_DefaultsTrue` (file JSON không có khóa → `true`) và
  `SaveLoad_ShowTaskbarMeterFalse_RoundTrips`. Theo đúng cách các test hiện có tạo file tạm.
  Run: `dotnet test tests/TaskLocker.Core.Tests --filter FullyQualifiedName~JsonSettingsStoreTests` · Expected: FAIL
  (thuộc tính chưa có → lỗi biên dịch).

- [ ] **Step 2: Thêm `ShowTaskbarMeter` vào `AppSettings`**, chạy lại lệnh Step 1 · Expected: PASS.

- [ ] **Step 3: `Win32CpuTimes.Read()` và `TaskbarMeterController`.**
  - Số liệu: `DispatcherTimer` 2 s trên luồng UI chính: RAM từ `ISystemMemory`, CPU từ `CpuUsage.Compute(_prev,
    Win32CpuTimes.Read())`, app = `apps.GetRunningApps()`, khóa = đếm AppId thuộc `locks.GetLockedAppIds()`,
    profile = `locks.ActiveProfile`, ổ cứng = bản lưu gần nhất → `window.Update(MeterText.Build(...))`.
  - Ổ cứng: mỗi 30 s `Task.Run` đọc `DriveInfo.GetDrives()` (Fixed + IsReady; bắt `IOException`/
    `UnauthorizedAccessException` từng ổ và bỏ qua ổ đó), tên `"C:"`.
  - Định vị: `System.Threading.Timer` 3 s trên thread pool gọi `TaskbarLocator.Locate()` → `window.UpdateLayout`;
    `TaskbarChanged` → hẹn một lần định vị sau 250 ms và thêm một lần sau 800 ms (taskbar chạy animation). Không
    chồng lần gọi (cờ `Interlocked`).
  - Vòng đời: `Start()` không làm gì nếu `!IsSupported` (Status `"Chỉ hỗ trợ Windows 11."`); `Attach` lỗi → Status
    `"Không gắn được vào taskbar: <lỗi>"`, log Warn, thử lại ở `OnTaskbarRecreated` hoặc mỗi 10 s tối đa 6 lần.
    `Detached` → dọn ô, thử gắn lại mỗi 1 s tối đa 10 s (Explorer đang khởi động lại). Nếu Task 3 Step 7 cho thấy
    Admin hỏng: khi `Win32WindowSource.IsSelfElevated` thì không gắn, Status `"Tắt khi chạy quyền Admin."`.
  - Sự kiện chuột từ luồng ô → `ui.BeginInvoke(openWidget)` / `ui.BeginInvoke(showMenu)`.
  - `MeterTheme.FromSystem(opaqueBackground: <kết quả Task 3 Step 7>)`.

- [ ] **Step 4: Nối vào `AppController`.** Trong `Start()` sau khi tạo `_viewModel`: tạo controller với
  `ShowWidget` và `ShowTrayMenu`, gọi `ApplyTaskbarMeter()`. `ApplyTaskbarMeter()` = Start/Stop theo
  `ShowTaskbarMeter`. `_locks.Changed` → `RefreshNow()`. `_tray.TaskbarRecreated` → `OnTaskbarRecreated()`.
  `HostWndProc`: `WM_SETTINGCHANGE (0x001A)` có lParam là chuỗi `"ImmersiveColorSet"` → `OnThemeChanged()`.
  Menu khay: thêm `MenuTaskbarMeter = 12` "Hiện chỉ số trên taskbar" (checked theo cài đặt; chỉ khi `IsSupported`),
  đặt sau "Khởi động cùng Windows"; chọn → đảo `Settings.ShowTaskbarMeter` qua `SettingsViewModel`. `Dispose()` và
  `EmergencyCleanup()` gọi `Stop()` trước khi dispose tray.

- [ ] **Step 5: Cài đặt + XAML** theo mục Files; `StatusChanged` → `OnPropertyChanged(nameof(TaskbarMeterStatus))`.

- [ ] **Step 6: Build + test** — Run: `dotnet build TaskLocker.slnx -c Debug && dotnet test` · Expected: 0 cảnh báo,
  mọi test đạt.

- [ ] **Step 7: Chạy app thật** — `dotnet run --project src\TaskLocker.App -- --tray`. Kiểm: ô hiện cạnh ô thời
  tiết; số RAM/CPU đổi mỗi ~2 s; khóa một app trong widget → số vàng tăng ngay; bấm trái mở widget; bấm phải hiện
  menu khay; tắt công tắc trong Cài đặt → ô biến mất ngay; bật lại → hiện lại.

- [ ] **Step 8: Commit**
  `git add src tests && git commit -m "feat(app): taskbar meter with RAM/CPU/disk/app counts"`

---

### Task 5: Kiểm tra tình huống khó, đo RAM, README, bản cài

**Files:**
- Modify: `README.md` (bảng Tính năng thêm dòng **Chỉ số trên taskbar**; mục RAM khay cập nhật số đo thật)
- Modify: `build/publish.ps1` không đổi; `installer/TaskLocker.iss` không đổi.

- [ ] **Step 1: Kiểm tra tay (app đang chạy `--tray`), ghi kết quả từng dòng:**
  1. Explorer khởi động lại: `taskkill /f /im explorer.exe; Start-Process explorer.exe` → ô quay lại ≤ 5 s, không
     có ô thừa.
  2. Mở thêm ~10 app cho nút Start trượt trái → ô chuyển gọn 1 dòng rồi ẩn, không lúc nào đè Start quá ~0,5 s.
  3. Tắt Widgets (Settings → Personalization → Taskbar → Widgets) → ô về sát mép trái; bật lại → về cạnh thời tiết.
  4. Video YouTube toàn màn hình (F11) / game → ô ẩn theo taskbar.
  5. Đổi theme sáng/tối (Settings → Personalization → Colors) → màu chữ đổi trong ≤ 2 s.
  6. Đổi Scale 100% → 125% → chữ và vị trí đúng sau ≤ 3 s.
  7. Taskbar tự ẩn (Automatically hide the taskbar) → ô ẩn/hiện cùng taskbar.
  8. Thoát app từ menu khay → ô biến mất ngay.

- [ ] **Step 2: Đo RAM chạy nền** — sau khi ẩn widget 10 s:
  `Get-Process TaskLocker | Select-Object @{n='WS_MB';e={[math]::Round($_.WorkingSet64/1MB,1)}}, @{n='Private_MB';e={[math]::Round($_.PrivateMemorySize64/1MB,1)}}`
  Expected: WS ≤ ~25 MB. Vượt xa → ghi lại và báo người dùng, chưa tối ưu thêm trong kế hoạch này.
  Đo CPU trung bình 1 phút: `(Get-Counter '\Process(TaskLocker)\% Processor Time' -SampleInterval 2 -MaxSamples 30).CounterSamples.CookedValue | Measure-Object -Average`
  Expected: trung bình / số nhân < 0,5%.

- [ ] **Step 3: README** — thêm dòng bảng tính năng, cập nhật số RAM khay bằng số đo Step 2, thêm `--taskbar`,
  `--taskbar-meter` vào mục Kiểm thử (Probe).

- [ ] **Step 4: Build bản cài** — Run: `powershell -ExecutionPolicy Bypass -File build\publish.ps1 -Version 1.1.0`
  Expected: test đạt, có `publish\TaskLocker-Setup-1.1.0.exe`.

- [ ] **Step 5: Commit**
  `git add README.md && git commit -m "docs: taskbar meter in README"`
