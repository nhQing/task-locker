using System.Runtime.InteropServices;
using System.Windows.Automation;
using TaskLocker.Core.Monitoring;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Taskbar;

/// <summary>Taskbar màn hình chính tại một thời điểm: vị trí, DPI và các phần tử UI Automation bên trong.</summary>
public sealed record TaskbarSnapshot(
    nint TaskbarHandle, int Left, int Top, int Width, int Height, int Dpi, IReadOnlyList<TaskbarElement> Elements);

/// <summary>
/// Đọc bố cục taskbar Windows 11 qua UI Automation (nút Widgets/thời tiết, Start, icon app, khay…).
/// Gọi chéo tiến trình sang Explorer (vài chục ms) → chỉ gọi trên luồng nền, KHÔNG gọi trên luồng của ô
/// (Explorer có thể gửi message ngược lại cửa sổ con của ta → deadlock).
/// </summary>
public static class TaskbarLocator
{
    public const string TaskbarClassName = "Shell_TrayWnd";

    public static TaskbarSnapshot? Locate()
    {
        var taskbar = User32.FindWindow(TaskbarClassName, null);
        if (taskbar == 0 || !User32.GetWindowRect(taskbar, out var rect))
        {
            return null;
        }

        try
        {
            var cache = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.None };
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.AutomationIdProperty);
            cache.Add(AutomationElement.ProcessIdProperty);

            // Phần tử gốc phải lấy NGOÀI vùng cache (chế độ None không giữ handle thật để tìm tiếp).
            var root = AutomationElement.FromHandle(taskbar);
            AutomationElementCollection found;
            using (cache.Activate())
            {
                found = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            }

            var ownPid = Environment.ProcessId;
            var elements = new List<TaskbarElement>(found.Count);
            foreach (AutomationElement element in found)
            {
                var bounds = element.Cached.BoundingRectangle;
                if (bounds.IsEmpty || double.IsInfinity(bounds.Width) || bounds.Width <= 0 || bounds.Height < 16)
                {
                    continue;
                }

                elements.Add(new TaskbarElement(
                    (int)Math.Round(bounds.Left),
                    (int)Math.Round(bounds.Right),
                    element.Cached.AutomationId ?? string.Empty,
                    element.Cached.ProcessId == ownPid));
            }

            var dpi = (int)User32.GetDpiForWindow(taskbar);
            return new TaskbarSnapshot(
                taskbar, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, dpi == 0 ? 96 : dpi, elements);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException)
        {
            return null;
        }
    }
}
