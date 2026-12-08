namespace TaskLocker.Core.Monitoring;

/// <summary>Một phần tử UI Automation trên taskbar (toạ độ màn hình, pixel vật lý).</summary>
/// <param name="IsOwn">Thuộc tiến trình TaskLocker (chính ô của ta) — không phải vật cản.</param>
public sealed record TaskbarElement(int Left, int Right, string AutomationId, bool IsOwn);

public enum MeterMode
{
    Hidden,
    Compact,
    Full,
}

/// <summary>Vị trí ô theo trục X màn hình (pixel vật lý).</summary>
public sealed record MeterPlacement(MeterMode Mode, int Left, int Width)
{
    public static MeterPlacement Hidden { get; } = new(MeterMode.Hidden, 0, 0);
}

/// <summary>Chọn khoảng trống trên taskbar cho ô chỉ số, ưu tiên sát bên phải ô thời tiết (Widgets).</summary>
public static class TaskbarLayout
{
    public const string WidgetsButtonId = "WidgetsButton";

    public static MeterPlacement Place(
        int taskbarLeft,
        int taskbarRight,
        IReadOnlyList<TaskbarElement> elements,
        int fullWidth,
        int compactWidth,
        int margin = 8)
    {
        ArgumentNullException.ThrowIfNull(elements);
        if (fullWidth <= 0 && compactWidth <= 0)
        {
            return MeterPlacement.Hidden;
        }

        var candidates = Candidates(taskbarLeft, taskbarRight, elements);
        var widgets = candidates.FirstOrDefault(e => e.AutomationId == WidgetsButtonId);

        if (widgets is null)
        {
            var firstLeft = candidates.Where(e => e.Left >= taskbarLeft).Select(e => e.Left).DefaultIfEmpty(taskbarRight).Min();
            return FitRight(taskbarLeft, firstLeft) ?? MeterPlacement.Hidden;
        }

        var obstacles = Obstacles(candidates, widgets);

        var rightGapEnd = obstacles.Where(e => e.Left >= widgets.Right).Select(e => e.Left).DefaultIfEmpty(taskbarRight).Min();
        var leftGapStart = obstacles.Where(e => e.Right <= widgets.Left).Select(e => e.Right).DefaultIfEmpty(taskbarLeft).Max();

        return Fit(widgets.Right, rightGapEnd, fullWidth, MeterMode.Full, hugLeft: true)
            ?? Fit(leftGapStart, widgets.Left, fullWidth, MeterMode.Full, hugLeft: false)
            ?? Fit(widgets.Right, rightGapEnd, compactWidth, MeterMode.Compact, hugLeft: true)
            ?? Fit(leftGapStart, widgets.Left, compactWidth, MeterMode.Compact, hugLeft: false)
            ?? MeterPlacement.Hidden;

        MeterPlacement? FitRight(int start, int end) =>
            Fit(start, end, fullWidth, MeterMode.Full, hugLeft: true)
            ?? Fit(start, end, compactWidth, MeterMode.Compact, hugLeft: true);

        MeterPlacement? Fit(int start, int end, int width, MeterMode mode, bool hugLeft)
        {
            if (width <= 0 || width + (2 * margin) > end - start)
            {
                return null;
            }

            return new MeterPlacement(mode, hugLeft ? start + margin : end - margin - width, width);
        }
    }

    /// <summary>
    /// Chỉ số (trong <paramref name="elements"/>) của các phần tử quyết định vị trí ô: nút Widgets và vật cản gần
    /// nhất hai bên nó (không có Widgets → phần tử ngoài cùng bên trái). Theo dõi riêng chúng là đủ biết lúc nào
    /// cần quét lại cả taskbar — rẻ hơn nhiều so với quét định kỳ.
    /// </summary>
    public static IReadOnlyList<int> Anchors(int taskbarLeft, int taskbarRight, IReadOnlyList<TaskbarElement> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        var candidates = Candidates(taskbarLeft, taskbarRight, elements);
        var widgets = candidates.FirstOrDefault(e => e.AutomationId == WidgetsButtonId);
        if (widgets is null)
        {
            var leftmost = candidates.Where(e => e.Left >= taskbarLeft).MinBy(e => e.Left);
            return leftmost is null ? [] : [IndexOf(leftmost)];
        }

        var obstacles = Obstacles(candidates, widgets);
        var right = obstacles.Where(e => e.Left >= widgets.Right).MinBy(e => e.Left);
        var left = obstacles.Where(e => e.Right <= widgets.Left).MaxBy(e => e.Right);
        return new[] { left, widgets, right }.OfType<TaskbarElement>().Select(IndexOf).ToList();

        int IndexOf(TaskbarElement element)
        {
            for (var i = 0; i < elements.Count; i++)
            {
                if (ReferenceEquals(elements[i], element))
                {
                    return i;
                }
            }

            return -1;
        }
    }

    /// <summary>Bỏ ô của chính ta và phần tử phủ từ nửa taskbar trở lên (khung, vùng chứa) — chúng không phải vật cản.</summary>
    private static List<TaskbarElement> Candidates(int taskbarLeft, int taskbarRight, IReadOnlyList<TaskbarElement> elements)
    {
        var halfWidth = (taskbarRight - taskbarLeft) / 2;
        return elements.Where(e => !e.IsOwn && e.Right > e.Left && e.Right - e.Left < halfWidth).ToList();
    }

    /// <summary>Phần tử con của Widgets (chữ thời tiết, icon) không phải vật cản.</summary>
    private static List<TaskbarElement> Obstacles(List<TaskbarElement> candidates, TaskbarElement widgets) =>
        candidates.Where(e => e != widgets && !(e.Left >= widgets.Left && e.Right <= widgets.Right)).ToList();
}
