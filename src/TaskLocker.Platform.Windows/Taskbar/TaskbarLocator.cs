using System.Runtime.InteropServices;
using System.Windows.Automation;
using TaskLocker.Core.Monitoring;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Taskbar;

/// <summary>Taskbar màn hình chính tại một thời điểm: vị trí, DPI và các phần tử UI Automation bên trong.</summary>
public sealed record TaskbarSnapshot(
    nint TaskbarHandle, int Left, int Top, int Width, int Height, int Dpi, IReadOnlyList<TaskbarElement> Elements)
{
    /// <summary>Các phần tử quyết định vị trí ô (<see cref="TaskbarLayout.Anchors"/>), giữ tham chiếu sống để kiểm tra lại rẻ.</summary>
    internal IReadOnlyList<WatchedElement> Watch { get; init; } = [];

    /// <summary>Số phần tử neo đang theo dõi (0 → không kiểm tra rẻ được, phải quét lại).</summary>
    public int AnchorCount => Watch.Count;
}

/// <param name="Element">Tham chiếu UI Automation sống (đọc lại toạ độ hiện tại bằng một lời gọi).</param>
internal sealed record WatchedElement(AutomationElement Element, int Left, int Right);

/// <summary>
/// Đọc bố cục taskbar Windows 11 qua UI Automation (nút Widgets/thời tiết, Start, icon app, khay…).
/// Gọi chéo tiến trình sang Explorer → chỉ gọi trên luồng nền, KHÔNG gọi trên luồng của ô (Explorer có thể gửi
/// message ngược lại cửa sổ con của ta → deadlock).
/// <para>
/// <see cref="Locate"/> quét cả taskbar (~10 ms của ta + ~20 ms của Explorer) nên chỉ gọi khi cần;
/// <see cref="HasChanged"/> chỉ đọc lại vài phần tử neo (~1 ms) để biết lúc nào cần quét lại.
/// </para>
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
            var cache = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full };
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.AutomationIdProperty);
            cache.Add(AutomationElement.ProcessIdProperty);

            // Phần tử gốc lấy NGOÀI vùng cache.
            var root = AutomationElement.FromHandle(taskbar);
            AutomationElementCollection found;
            using (cache.Activate())
            {
                found = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            }

            var ownPid = Environment.ProcessId;
            var elements = new List<TaskbarElement>(found.Count);
            var live = new List<AutomationElement>(found.Count);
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
                live.Add(element);
            }

            var left = rect.Left;
            var width = rect.Right - rect.Left;
            var watch = TaskbarLayout.Anchors(left, left + width, elements)
                .Select(i => new WatchedElement(live[i], elements[i].Left, elements[i].Right))
                .ToList();

            var dpi = (int)User32.GetDpiForWindow(taskbar);
            return new TaskbarSnapshot(taskbar, left, rect.Top, width, rect.Bottom - rect.Top, dpi == 0 ? 96 : dpi, elements)
            {
                Watch = watch,
            };
        }
        catch (Exception ex) when (IsUiaFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Taskbar có khác <paramref name="snapshot"/> ở những gì ảnh hưởng tới vị trí ô không: cửa sổ taskbar
    /// (handle, vị trí, kích thước, DPI) và toạ độ các phần tử neo. Lỗi đọc → coi như đã đổi.
    /// </summary>
    public static bool HasChanged(TaskbarSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var taskbar = User32.FindWindow(TaskbarClassName, null);
        if (taskbar != snapshot.TaskbarHandle || !User32.GetWindowRect(taskbar, out var rect)
            || rect.Left != snapshot.Left || rect.Top != snapshot.Top
            || rect.Right - rect.Left != snapshot.Width || rect.Bottom - rect.Top != snapshot.Height)
        {
            return true;
        }

        var dpi = (int)User32.GetDpiForWindow(taskbar);
        if ((dpi == 0 ? 96 : dpi) != snapshot.Dpi)
        {
            return true;
        }

        try
        {
            foreach (var watched in snapshot.Watch)
            {
                var bounds = watched.Element.Current.BoundingRectangle;
                if (bounds.IsEmpty || double.IsInfinity(bounds.Width)
                    || (int)Math.Round(bounds.Left) != watched.Left || (int)Math.Round(bounds.Right) != watched.Right)
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (IsUiaFailure(ex))
        {
            return true;
        }
    }

    private static bool IsUiaFailure(Exception ex) =>
        ex is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException;
}
