using TaskLocker.Core.Models;

namespace TaskLocker.Core.Services;

/// <summary>
/// Cây tiến trình cha–con dựng từ một lần chụp. Mọi phép duyệt đều chống vòng lặp:
/// Windows không đảm bảo ParentProcessId còn đúng (cha chết, PID bị tái sử dụng có thể tạo chu trình).
/// </summary>
public sealed class ProcessTree
{
    private const int MaxDepth = 64;

    private readonly Dictionary<int, ProcessSnapshot> _byPid = [];
    private readonly Dictionary<int, List<int>> _children = [];

    public ProcessTree(IEnumerable<ProcessSnapshot> processes)
    {
        ArgumentNullException.ThrowIfNull(processes);

        foreach (var process in processes)
        {
            _byPid.TryAdd(process.ProcessId, process);
        }

        foreach (var process in _byPid.Values)
        {
            if (process.ParentProcessId == process.ProcessId || !_byPid.ContainsKey(process.ParentProcessId))
            {
                continue;
            }

            if (!_children.TryGetValue(process.ParentProcessId, out var list))
            {
                _children[process.ParentProcessId] = list = [];
            }

            list.Add(process.ProcessId);
        }
    }

    public IReadOnlyCollection<ProcessSnapshot> All => _byPid.Values;

    public ProcessSnapshot? Get(int processId) => _byPid.GetValueOrDefault(processId);

    /// <summary>Chuỗi tiến trình cha (cha, ông, ...) còn tồn tại trong snapshot.</summary>
    public IEnumerable<ProcessSnapshot> Ancestors(int processId)
    {
        var visited = new HashSet<int> { processId };
        var current = Get(processId);
        for (var depth = 0; current is not null && depth < MaxDepth; depth++)
        {
            if (!visited.Add(current.ParentProcessId) || Get(current.ParentProcessId) is not { } parent)
            {
                yield break;
            }

            yield return parent;
            current = parent;
        }
    }

    /// <summary>Tập PID gồm các gốc và toàn bộ con cháu của chúng.</summary>
    public IReadOnlySet<int> DescendantsAndSelf(IEnumerable<int> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);

        var result = new HashSet<int>();
        var queue = new Queue<int>();
        foreach (var root in roots)
        {
            if (_byPid.ContainsKey(root) && result.Add(root))
            {
                queue.Enqueue(root);
            }
        }

        while (queue.TryDequeue(out var pid))
        {
            if (!_children.TryGetValue(pid, out var children))
            {
                continue;
            }

            foreach (var child in children)
            {
                if (result.Add(child))
                {
                    queue.Enqueue(child);
                }
            }
        }

        return result;
    }

    /// <summary>Tổng working set của các PID (bỏ qua PID không còn).</summary>
    public long SumWorkingSet(IEnumerable<int> processIds) =>
        processIds.Sum(pid => Get(pid)?.WorkingSetBytes ?? 0);
}
