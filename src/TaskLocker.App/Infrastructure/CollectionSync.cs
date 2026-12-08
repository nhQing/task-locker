using System.Collections.ObjectModel;

namespace TaskLocker.App.Infrastructure;

public static class CollectionSync
{
    /// <summary>
    /// Cập nhật <paramref name="target"/> cho khớp <paramref name="source"/> theo khóa, giữ nguyên item cũ
    /// (chỉ cập nhật thuộc tính) → danh sách không nhấp nháy, không mất vị trí cuộn/menu đang mở.
    /// </summary>
    public static void Sync<TItem, TSource>(
        ObservableCollection<TItem> target,
        IReadOnlyList<TSource> source,
        Func<TSource, string> sourceKey,
        Func<TItem, string> itemKey,
        Func<TSource, TItem> create,
        Action<TItem, TSource> update)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);

        var existing = new Dictionary<string, TItem>(StringComparer.Ordinal);
        foreach (var item in target)
        {
            existing.TryAdd(itemKey(item), item);
        }

        for (var i = 0; i < source.Count; i++)
        {
            var key = sourceKey(source[i]);
            if (existing.Remove(key, out var item))
            {
                update(item, source[i]);
                var currentIndex = target.IndexOf(item);
                if (currentIndex != i)
                {
                    target.Move(currentIndex, i);
                }
            }
            else
            {
                target.Insert(i, create(source[i]));
            }
        }

        while (target.Count > source.Count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }
}
