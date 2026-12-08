# TaskLocker

Khóa (ghim) các ứng dụng đang chạy trên Windows 10/11 để không bị tắt nhầm, rồi **Dọn dẹp** mọi app chưa khóa — và cả tiến trình chạy nền — chỉ với 1 cú bấm hoặc phím tắt. Lấy cảm hứng từ màn hình đa nhiệm Android.

**Stack:** C# / .NET 10 LTS · WPF (Fluent theme, nền Mica trên Win11) · Win32 API qua `[LibraryImport]`

## Tính năng

| | Tính năng | Ghi chú |
|---|---|---|
| **Widget** | Thẻ nổi bo góc, nền Mica, luôn nổi trên cùng (tắt được), kéo ở thanh tiêu đề, tự hít vào cạnh màn hình, nhớ vị trí | Esc / nút — : ẩn xuống khay |
| **Ứng dụng** | Danh sách app đang mở với icon thật, số cửa sổ, RAM (gồm cả tiến trình con), nút ổ khóa | Chrome/VS Code nhiều cửa sổ gom thành 1 dòng; app UWP hiện đúng tên thật |
| **Dọn dẹp** | Đóng mọi app chưa khóa bằng `WM_CLOSE` — app có dữ liệu chưa lưu được hỏi lưu như khi bấm X | App không đóng sau N giây được báo "đang chờ bạn lưu", **không bao giờ bị kill tự động** |
| **Buộc đóng** | Chuột phải một app → Force Kill (có xác nhận) | Cho app bị treo |
| **Chạy nền** | Liệt kê và dọn tiến trình chạy ngầm không có cửa sổ (app ở khay, updater…) | Xem [mô hình an toàn](#mô-hình-an-toàn-khi-dọn-tiến-trình-nền) |
| **Chống tắt nhầm** | Chặn **Alt+F4** trên app đã khóa (mọi app); làm mờ **nút X** (app dùng khung chuẩn Windows) | Tùy chọn trong Cài đặt |
| **Hồ sơ làm việc** | Nhiều bộ khóa: "Làm việc", "Giải trí"… chuyển nhanh ở góc trên hoặc menu khay | |
| **RAM** | Ước tính RAM sẽ giải phóng trước khi dọn; đo RAM trống tăng thêm sau khi dọn | Dùng "RAM riêng" như cột Bộ nhớ của Task Manager |
| **Chỉ số trên taskbar** | Ngay cạnh ô thời tiết: RAM %, CPU %, số app đã khóa/tổng (số khóa màu vàng), dung lượng trống ổ C, D… Rê chuột: tooltip chi tiết. Click: mở widget. Chuột phải: menu khay | Windows 11; bật/tắt trong Cài đặt hoặc menu khay. Thiếu chỗ thì thu gọn một dòng rồi tự ẩn; tự gắn lại khi Explorer khởi động lại |
| **Khay hệ thống** | Click trái: hiện/ẩn widget. Click phải: dọn dẹp, đổi hồ sơ, khởi động cùng Windows, chạy với quyền Admin, thoát | Tự thêm lại icon khi Explorer khởi động lại |
| **Phím tắt** | `Ctrl+Alt+X` dọn dẹp · `Ctrl+Alt+L` khóa/mở khóa cửa sổ đang dùng · `Ctrl+Alt+T` hiện/ẩn widget | Đổi được; báo khi bị app khác chiếm |
| **Khởi động cùng Windows** | Chạy ngầm ở khay (~16 MB theo cột Bộ nhớ của Task Manager, CPU ~0,2% một nhân) | Nhận biết cả khi bị tắt trong Task Manager → Startup apps |

## Cài đặt & chạy

**Người dùng:** chạy `publish\TaskLocker-Setup-1.1.0.exe` (cài cho người dùng hiện tại, không cần Admin), hoặc chạy thẳng `publish\portable\TaskLocker.exe` (một file, không cần cài .NET).

**Nhà phát triển:**

```powershell
winget install Microsoft.DotNet.SDK.10        # một lần
dotnet build
dotnet test                                    # 128 unit test
dotnet run --project src\TaskLocker.App        # chạy app
powershell -ExecutionPolicy Bypass -File build\publish.ps1   # test + publish + bộ cài
```

Tham số dòng lệnh: `--tray` (khởi động ẩn ở khay), `--wait-pid <pid>` (dùng nội bộ khi khởi động lại với quyền Admin).

Cấu hình: `%AppData%\TaskLocker\settings.json` (JSON có thể sửa tay — hỗ trợ comment; file hỏng được tự sao lưu thành `settings.corrupt-*.json`). Log lỗi: `%AppData%\TaskLocker\logs\`.

## Kiến trúc

```
TaskLocker.slnx
├─ src/
│  ├─ TaskLocker.Core/               Domain + use case — net10.0 thuần, không biết Win32 → test được
│  │  ├─ Models/                     RunningApp, WindowSnapshot, ProcessSnapshot, AppSettings, HotkeyGesture…
│  │  ├─ Abstractions/               IWindowSource, IProcessSource, IProcessController, IAppIconProvider,
│  │  │                              ISystemMemory, ISettingsStore
│  │  ├─ Filtering/                  WindowFilter (app nào hiển thị), BackgroundTaskClassifier (tiến trình nền
│  │  │                              nào được dọn), SystemCatalog (danh mục hệ thống/driver/bộ gõ)
│  │  └─ Services/                   RunningAppsService, SystemScanner, CleanupService, LockService, ProcessTree
│  ├─ TaskLocker.Persistence/        JsonSettingsStore — ghi nguyên tử, tự phục hồi file hỏng
│  ├─ TaskLocker.Platform.Windows/   Implement các interface của Core bằng Win32
│  │  ├─ Interop/                    P/Invoke: User32, Kernel32, Advapi32, Dwmapi, Shell32, Gdi32, Ntdll
│  │  ├─ Windowing/                  EnumWindows, phân giải app UWP, vùng làm việc màn hình
│  │  ├─ Processes/                  NtQuerySystemInformation, đọc quyền/đường dẫn, WM_CLOSE / TerminateProcess
│  │  ├─ Icons/                      HICON → pixel BGRA (chỉ dùng GDI)
│  │  ├─ Guard/                      CloseGuard: hook bàn phím chặn Alt+F4, làm mờ nút X
│  │  ├─ Shell/                      TrayIcon (Shell_NotifyIcon viết tay, không kéo WinForms)
│  │  ├─ Taskbar/                    Ô chỉ số: cửa sổ con của taskbar (luồng riêng), vẽ bằng WPF, định vị qua UI Automation
│  │  ├─ Input/                      RegisterHotKey
│  │  ├─ Ui/                         Mica, bo góc, thanh tiêu đề tối
│  │  └─ SystemInfo/                 RAM hệ thống, khởi động cùng Windows
│  └─ TaskLocker.App/                WPF (MVVM): AppController (composition root, khay, phím tắt, guard),
│                                    WidgetWindow, ViewModels
├─ tests/TaskLocker.Core.Tests/      xUnit: bộ lọc, phân loại nền, cây tiến trình, khóa/hồ sơ, dọn dẹp,
│                                    phím tắt, lưu cấu hình
├─ tools/
│  ├─ TaskLocker.Probe/              Công cụ kiểm tra engine trên máy thật + kiểm thử tích hợp Win32
│  └─ make-icon.ps1                  Sinh icon ổ khóa
├─ build/publish.ps1                 Test → publish 3 bản → bộ cài
└─ installer/TaskLocker.iss          Inno Setup
```

Chiều phụ thuộc: `App → Core ← Platform.Windows`, `App → Persistence → Core`. Core không phụ thuộc ai.

## Mô hình an toàn khi dọn tiến trình nền

Nguyên tắc: **thà bỏ sót còn hơn kill nhầm.** Một tiến trình nền chỉ là "ứng viên dọn" khi vượt qua mọi điều kiện sau (kiểm tra theo thứ tự, lý do bảo vệ hiển thị trong mục "Được bảo vệ"):

1. Không phải TaskLocker hay tiến trình cha của nó (terminal đã mở TaskLocker…).
2. Cùng session với người dùng — dịch vụ Windows (session 0) không bao giờ bị đụng.
3. Không nằm trong danh mục hệ thống, driver (Realtek, Intel, NVIDIA, Synaptics…), **bộ gõ tiếng Việt (UniKey, EVKey, OpenKey)**, hạ tầng (WSL, Docker engine, bàn phím cảm ứng).
4. Không nằm trong `C:\Windows` hay thư mục bảo mật/driver (Windows Defender, ASUS, Lenovo, Dell, HP, Logitech…).
5. TaskLocker có quyền với tiến trình (không chạy Admin, không phải protected process).
6. Không đang khóa, không phải con cháu của app đang khóa.
7. Không phải app đang có cửa sổ, không phải con cháu của app đang mở (helper Chrome, terminal trong VS Code…).
8. Không phải con của thành phần Windows (ví dụ WebView2 của Widgets/Search) — dừng xét ở "trình khởi chạy" như explorer.exe, vì app người dùng tự mở đều là con của explorer.
9. **Không phải chương trình dòng lệnh** (node, python, dotnet, bash…) — thường là dev server/tác vụ bạn đang chạy. Có thể bật trong Cài đặt.

Thêm vào đó: danh sách tiến trình tối quan trọng (csrss, lsass, svchost, explorer…) bị chặn ở **mọi** đường kill, kể cả Force Kill thủ công; trước khi kill luôn mở handle và kiểm tra lại tên exe để không bao giờ kill nhầm khi PID bị Windows cấp lại cho tiến trình khác; trạng thái khóa được kiểm tra lại ngay trước khi hành động.

## Kiểm thử

```powershell
dotnet test                                                       # 128 unit test
$probe = ".\tools\TaskLocker.Probe\bin\Debug\net10.0-windows\TaskLocker.Probe.exe"
& $probe --selftest     # Kiểm thử tích hợp Win32 trên cửa sổ test riêng (không đụng app của bạn)
& $probe                # Danh sách app (đúng những gì widget hiển thị)
& $probe --all          # Mọi cửa sổ visible kèm lý do bị loại
& $probe --background   # Ứng viên dọn nền + tiến trình được bảo vệ theo từng lý do
& $probe --icons        # Xuất icon ra .\probe-icons\
& $probe --bench-scan   # Đo tốc độ quét toàn hệ thống
& $probe --taskbar      # Phần tử taskbar đọc qua UI Automation + chỗ ô chỉ số sẽ đặt
& $probe --taskbar-meter [--opaque] [--seconds N]   # Gắn thử ô chỉ số (số liệu giả)
& $probe --bench-taskbar [--no-uia]                 # Đo CPU (của ta và Explorer) từng việc định kỳ của ô
```

Kịch bản kiểm tra thủ công:

1. **Khóa & dọn dẹp:** mở Notepad gõ vài chữ + mở Paint. Khóa Paint → Dọn dẹp → Notepad hỏi lưu (TaskLocker báo "đang chờ bạn lưu"), Paint còn nguyên.
2. **Force Kill:** chuột phải Notepad → Buộc đóng → xác nhận → đóng ngay.
3. **Alt+F4:** khóa một app → Alt+F4 trên nó → bị chặn, có thông báo. `Ctrl+Alt+L` để mở khóa → Alt+F4 đóng được.
4. **Nút X:** bật "Vô hiệu nút X" → khóa Notepad → nút X mờ. Mở khóa → nút X trở lại.
5. **Hồ sơ:** tạo hồ sơ "Giải trí", khóa app khác → đổi qua lại, danh sách khóa đổi theo.
6. **Chạy nền:** tab Chạy nền → xem mục "Được bảo vệ" để biết vì sao từng tiến trình không bị dọn. Khóa những gì muốn giữ (ví dụ OneDrive đang đồng bộ).
7. **Quyền Admin:** mở Terminal bằng *Run as administrator* → hiện nhãn "Admin". Cài đặt → Khởi động lại với quyền Admin → nhãn biến mất, đóng được.
8. **Khởi động cùng Windows:** bật trong Cài đặt → đăng xuất/đăng nhập → TaskLocker chạy ẩn ở khay.

## Hiệu năng (đo trên máy dev, ~440 tiến trình)

| | |
|---|---|
| Quét toàn hệ thống (cửa sổ + tiến trình + phân loại) | ~13 ms (lần đầu ~120 ms) |
| RAM khi ẩn ở khay (bật ô chỉ số) | ~16 MB private working set (cột Bộ nhớ của Task Manager), ~28 MB working set |
| CPU khi ẩn ở khay (bật ô chỉ số) | ~0,2% một nhân (trước tối ưu: ~1,9%) |
| Ô chỉ số: vẽ lại mỗi 2 giây | ~1,5–2 ms (dùng lại bitmap, chữ đã đo) |
| Ô chỉ số: định vị | Kiểm tra rẻ ~0,1 ms mỗi 2 giây; quét UI Automation cả taskbar (~8 ms + ~20 ms của Explorer) chỉ khi taskbar đổi hoặc mỗi 30 giây |
| RAM khi widget đang mở (bản cài) | ~80 MB private (nền tảng WPF chiếm phần lớn) |
| Bộ cài / portable / framework-dependent | 44 MB / 64 MB / 0,7 MB |

## Hạn chế đã biết

- **File Explorer** (`explorer.exe`) không hiển thị và không bao giờ bị đóng.
- **Nút X** chỉ làm mờ được với app dùng khung chuẩn Windows; Chrome, VS Code, Electron tự vẽ thanh tiêu đề (Alt+F4 vẫn được chặn). Nếu TaskLocker bị kill đột ngột, nút X được trả lại ở lần khởi động sau.
- **Virtual Desktop:** cửa sổ ở desktop ảo khác chưa được liệt kê. App UWP đang thu nhỏ tạm thời không hiện.
- **AppId = tên exe** (để không mất trạng thái khóa khi app cập nhật đổi thư mục) → các host chung như `python.exe` bị gom làm một.
- **App chạy Admin** cần chạy TaskLocker với quyền Admin mới đóng được; chế độ khởi động cùng Windows luôn chạy quyền thường.
- **Chưa có chữ ký số** → Windows SmartScreen sẽ cảnh báo lần đầu chạy bộ cài; chưa có tự động cập nhật.
- Chỉ hỗ trợ Windows 64-bit.

`TaskLockerWidget.py` là prototype Python ban đầu, giữ lại để tham khảo.
