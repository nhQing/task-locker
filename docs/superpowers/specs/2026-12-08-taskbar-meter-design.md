# Thiết kế: Ô chỉ số trên taskbar (Taskbar Meter)

Ngày: 2026-12-08 · Trạng thái: đã duyệt (2026-12-08)

## 1. Mục đích

Khi TaskLocker đang ẩn ở khay, người dùng vẫn muốn **liếc thấy tình trạng máy** — RAM, CPU, dung lượng ổ
cứng còn trống, số app đang chạy / đang khóa — mà không phải mở cửa sổ. Bấm vào là mở TaskLocker.

Người dùng chọn đặt ô này **ngay trên taskbar, sát bên phải ô thời tiết (Widgets) của Windows**, vì phần
taskbar bên trái còn trống nhiều (taskbar căn giữa).

## 2. Hình dạng (đã chốt với người dùng)

Hai dòng chữ số, cao bằng taskbar (48 px ở 100% DPI):

```
 ☁ 79°F        │ 🔒 RAM 62%   CPU 14%   App 3/12
   Mostly cloudy│    C: 28,5 GB · D: 79,4 GB
```

- **Dòng 1:** `RAM xx%` · `CPU xx%` · `App <khóa>/<tổng>` — số **app đang khóa hiển thị màu vàng**.
- **Dòng 2:** dung lượng **còn trống** của mọi ổ cứng cố định (C:, D:…), đơn vị GB, 1 chữ số thập phân,
  dấu phẩy thập phân kiểu Việt. Bỏ qua USB/ổ mạng/ổ quang.
- **Màu cảnh báo:** RAM/CPU > 85% → cam, > 95% → đỏ. Ổ cứng còn < 10% → cam, < 5% → đỏ.
- **Rê chuột:** tooltip chi tiết — RAM đã dùng/tổng (GB), từng ổ trống/tổng, số app đang mở, số app đang
  khóa, hồ sơ đang dùng.
- **Bấm trái:** mở cửa sổ TaskLocker chính (nếu đang mở thì đưa lên trước).
- **Bấm phải:** đúng menu của icon khay (Dọn dẹp ngay, hồ sơ, khởi động cùng Windows, Thoát…).

### Định nghĩa số liệu

| Chỉ số | Cách tính | Chu kỳ |
|---|---|---|
| RAM % | `(Total − Available) / Total` từ `GlobalMemoryStatusEx` (đã có `Win32SystemMemory`) | 2 giây |
| CPU % | Tổng mọi nhân, từ chênh lệch `GetSystemTimes` (idle/kernel/user) giữa hai lần đo | 2 giây |
| Ổ cứng | `GetDiskFreeSpaceEx` cho các ổ `DriveType.Fixed` đang sẵn sàng | 30 giây |
| App tổng | Số app trong tab "Ứng dụng" — `RunningAppsService.GetRunningApps()` (quét nhanh ~1–2 ms) | 2 giây |
| App khóa | Số app **đang chạy** trong đó có AppId bị khóa ở hồ sơ hiện tại (không phải tổng số mục khóa) | 2 giây + ngay khi khóa/mở khóa |

## 3. Mục tiêu / Không làm / Tuyệt đối tránh

**Mục tiêu**
- Ô hiện đúng chỗ, bám theo ô thời tiết khi chữ thời tiết đổi độ rộng.
- Tự ẩn khi taskbar bị che (game/video toàn màn hình) — vì ô là con của taskbar nên tự có.
- Sống sót qua: Explorer khởi động lại, đổi DPI/độ phân giải, taskbar tự ẩn, đổi theme sáng/tối.

**Không làm (lần này)**
- Màn hình phụ (chỉ hiện trên taskbar màn hình chính).
- Deskband cho Windows 10 (Win10 vẫn chạy được cách này nếu `Shell_TrayWnd` cho phép, nhưng không cam kết).
- GPU, mạng, nhiệt độ.
- Tùy biến chỉ số/ngưỡng màu trong giao diện (ngưỡng là hằng số; có thể đưa vào settings.json sau).

**Tuyệt đối tránh**
- Làm treo hoặc sập Explorer/taskbar.
- Đè lên nút Start, ô tìm kiếm hay icon app.
- Ăn CPU thấy được (mục tiêu < 0,5% CPU trung bình khi chạy nền).

## 4. Các cách đã cân nhắc

| Cách | Ưu | Nhược | Kết luận |
|---|---|---|---|
| **A. Cửa sổ con gắn vào `Shell_TrayWnd`** (kiểu TrafficMonitor) | Không sửa hệ thống, không inject; tự ẩn theo taskbar; rủi ro tệ nhất là lệch chỗ | Phải tự định vị bằng UI Automation; cập nhật Windows lớn có thể làm lệch | **Chọn** |
| B. Inject DLL vào explorer.exe (kiểu Windhawk/StartAllBack) | Tích hợp thật | Dễ làm sập Explorer mỗi bản cập nhật, antivirus chặn, cần C++ | Loại |
| C. Deskband `IDeskBand` | API chính chủ | Windows 11 đã bỏ | Loại (máy người dùng là Win11) |
| D. Widget nổi luôn-trên-cùng + tự ẩn khi chơi game | Dễ làm | Người dùng muốn nằm trên taskbar; phải tự đoán "đang chơi game" | Loại (người dùng chọn A) |
| E. Icon khay hiển thị số | Rất nhẹ | Chỉ 2–3 ký tự, Win11 hay giấu vào ^ | Loại |

## 5. Thiết kế kỹ thuật (quyết định của người viết — người dùng có thể sửa)

### 5.1 Cửa sổ
- Cửa sổ Win32 thuần (không phải WPF `Window`) tạo với `WS_CHILD | WS_CLIPSIBLINGS`, `WS_EX_LAYERED`, cha là
  `Shell_TrayWnd` của màn hình chính. Vẽ bằng `UpdateLayeredWindow` với bitmap BGRA premultiplied → nền trong
  suốt thật, hòa vào nền Mica/acrylic của taskbar. (Layered child window cần manifest khai báo Win8+; manifest
  hiện có GUID Win10 nên đủ.)
- **Chạy trên một luồng UI riêng** (STA, vòng message riêng). Lý do: cửa sổ con khác tiến trình bị Windows gắn
  chung hàng đợi input với Explorer — nếu luồng UI chính của TaskLocker bị nghẽn (menu, dialog, quét nặng),
  taskbar sẽ đơ theo. Luồng riêng chỉ làm việc nhẹ: nhận snapshot số liệu, vẽ, xử lý chuột.
- **Vẽ nội dung**: dùng WPF `DrawingVisual` + `FormattedText` (font Segoe UI Variable, giống taskbar) →
  `RenderTargetBitmap` → copy pixel vào DIB section → `UpdateLayeredWindow`. Chỉ vẽ lại khi chuỗi/màu thay đổi.
- Màu chữ theo theme taskbar: đọc `SystemUsesLightTheme` (HKCU\…\Themes\Personalize), theo dõi
  `WM_SETTINGCHANGE`. Màu vàng/cam/đỏ có hai biến thể sáng/tối để đủ tương phản.

### 5.2 Định vị
- Dùng **UI Automation** đọc các phần tử con của `Shell_TrayWnd` (đã kiểm chứng trên máy người dùng:
  `WidgetsButton` = x 6→158, `StartButton` bắt đầu x 474, taskbar 1920×48).
- Quy tắc: tìm khoảng trống **ngay bên phải `WidgetsButton`** tới phần tử kế tiếp (Start/Search/app…). Không có
  Widgets → khoảng trống sát mép trái taskbar. Nếu taskbar căn trái (Widgets nằm bên phải) → khoảng trống ngay
  bên phải/trái `WidgetsButton`, ưu tiên bên trái nếu bên phải là khay hệ thống.
- Khoảng trống đủ cho bản 2 dòng → hiện 2 dòng. Chỉ đủ 1 dòng → bản gọn `RAM 62% CPU 14% App 3/12` (ổ cứng
  chuyển vào tooltip). Không đủ → tạm ẩn. Chừa lề 8 px mỗi bên.
- Gọi UIA trên **luồng nền** (không phải luồng của ô, tránh deadlock khi Explorer gửi message ngược lại), mỗi
  3 giây và ngay khi có: `TaskbarCreated`, đổi DPI/màn hình, thay đổi kích thước taskbar.
- Phần tính toán chọn khoảng trống là **hàm thuần trong Core** (nhận danh sách hình chữ nhật, trả vị trí +
  chế độ hiển thị) → unit test được.

### 5.3 Dữ liệu
- Một bộ thu thập số liệu chạy theo timer trên luồng nền, phát snapshot `{RamPercent, CpuPercent, Disks[],
  RunningApps, LockedRunningApps, RamUsed/Total}` cho ô. CPU% và định dạng chuỗi/ngưỡng màu là logic thuần
  trong Core → unit test.
- Khi khóa/mở khóa (`LockService.Changed`) → cập nhật số app khóa ngay.

### 5.4 Tích hợp
- `AppSettings.ShowTaskbarMeter` (bool, **mặc định bật**). Công tắc trong tab Cài đặt và trong menu khay.
- Ô **luôn hiện khi bật**, kể cả lúc cửa sổ chính đang mở (đơn giản, nhất quán) — quyết định của người viết.
- `AppController` tạo/huỷ ô; bấm trái → `ShowWidget()`; bấm phải → `ShowTrayMenu()` (menu chạy trên luồng
  chính như hiện nay).
- Không gắn được (không tìm thấy `Shell_TrayWnd`, `SetParent` lỗi…) → ghi log, không làm phiền người dùng;
  tab Cài đặt hiện dòng "Không gắn được vào taskbar".
- Thoát app / tắt công tắc → huỷ cửa sổ con ngay (không để lại "bóng ma" trên taskbar).

### 5.5 RAM của chính TaskLocker
Luồng UI thứ hai + render WPF sẽ làm tăng RAM chạy nền (hiện ~5–10 MB). Cơ chế trim hiện có vẫn giữ.
Mục tiêu: chạy nền có ô ≤ ~25 MB working set; đo lại và cập nhật README.

### 5.6 Các quyết định bổ sung sau vòng review (quyết định của người viết)
- **Không đè lên Start/icon khi taskbar thay đổi:** ngoài poll 3 giây, cài `SetWinEventHook` (out-of-context,
  rẻ) cho sự kiện cửa sổ top-level được tạo/huỷ/hiện/ẩn → định vị lại ngay (gom trong ~250 ms). Chấp nhận đè
  tối đa ~0,5 giây trong lúc taskbar đang chạy animation.
- **Ngân sách RAM ~25 MB là mục tiêu, không phải cổng cứng.** Người làm được phép thay WPF render bằng
  GDI/DirectWrite vẽ thẳng vào DIB nếu đo thấy WPF vượt xa mục tiêu.
- **Chạy với quyền Admin:** bản thử (spike) kiểm cả khi chạy thường và chạy Admin. Nếu Admin không gắn
  được/không nhận chuột → khi chạy Admin thì ô tự tắt, Cài đặt ghi rõ lý do.
- **Windows 10:** tính năng **chỉ dành cho Windows 11** (build ≥ 22000). Trên Win10 công tắc bị ẩn và ô
  không được tạo; không viết logic định vị cho taskbar Win10.
- **Sau bản thử:** dừng lại cho người dùng xem ô thật trên taskbar rồi mới làm tiếp.

## 6. Kiểm thử
- **Unit test (Core):** chọn khoảng trống/chế độ hiển thị từ các hình chữ nhật; tính CPU% từ hai mẫu
  `GetSystemTimes`; phân loại ngưỡng màu; định dạng chuỗi (dấu phẩy thập phân, `App 3/12`).
- **Probe:** thêm `--taskbar` in ra các phần tử taskbar đọc được qua UIA và vị trí ô sẽ chọn.
- **Kiểm tra tay:** đổi chữ thời tiết (tắt/bật Widgets), mở nhiều app cho Start dịch trái, taskbar tự ẩn,
  game/video toàn màn hình, restart Explorer (`taskkill /f /im explorer.exe` rồi chạy lại), đổi theme sáng/tối,
  đổi DPI 100%→125%, thoát app.

## 7. Rủi ro & bước đầu tiên
Rủi ro lớn nhất là cửa sổ layered con trong `Shell_TrayWnd` hiển thị nền trong suốt đúng trên Win11 hiện tại.
**Bước đầu tiên của kế hoạch là một bản thử (spike) chỉ để kiểm chứng điều này** trên máy người dùng trước khi
xây phần còn lại.

**Phương án dự phòng (người dùng chọn):** nếu nền trong suốt không hoạt động → vẫn gắn vào taskbar nhưng dùng
**nền đặc** có màu gần với màu taskbar (theo theme sáng/tối). Không chuyển sang cửa sổ nổi.

## 8. Để người làm tự quyết
Tên lớp/file cụ thể, cấu trúc thư mục trong Platform.Windows, chi tiết tooltip (Win32 tooltip hay popup tự vẽ),
cỡ chữ chính xác (đề xuất ~11–12 px), khoảng cách giữa các cụm số.
