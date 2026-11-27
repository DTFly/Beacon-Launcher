using System.Diagnostics;

namespace Beacon.App.Services.Navigation;

/// <summary>
/// 记录用户可见的页面操作。每个操作保存一个恢复动作，
/// 鼠标第 4 键执行时按栈顶逐次恢复到上一个操作页面。
/// </summary>
public sealed class NavigationHistory
{
    private const int MaxEntries = 64;

    private readonly List<NavigationOperation> _operations = [];
    private int _restoreDepth;

    public bool IsRestoring => _restoreDepth > 0;

    public bool CanGoBack => _operations.Count > 0;

    public NavigationOperation? Push(string description, Action restore)
    {
        if (IsRestoring)
            return null;

        var operation = new NavigationOperation(this, description, restore);
        _operations.Add(operation);

        if (_operations.Count > MaxEntries)
            _operations.RemoveAt(0);

        return operation;
    }

    public bool GoBack()
    {
        while (_operations.Count > 0)
        {
            var operation = _operations[^1];
            _operations.RemoveAt(_operations.Count - 1);

            if (operation.IsRemoved)
                continue;

            _restoreDepth++;
            try
            {
                operation.Restore();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"返回操作失败：{operation.Description}\n{ex}");
            }
            finally
            {
                _restoreDepth--;
            }

            return true;
        }

        return false;
    }

    internal void Remove(NavigationOperation operation) =>
        _operations.Remove(operation);
}

public sealed class NavigationOperation
{
    private readonly NavigationHistory _owner;

    internal NavigationOperation(
        NavigationHistory owner,
        string description,
        Action restore)
    {
        _owner = owner;
        Description = description;
        Restore = restore;
    }

    public string Description { get; }

    internal Action Restore { get; }

    public bool IsRemoved { get; private set; }

    /// <summary>
    /// 当对应页面状态已经被其他方式关闭时调用，避免历史里留下无效操作。
    /// </summary>
    public void Remove()
    {
        if (IsRemoved)
            return;

        IsRemoved = true;
        _owner.Remove(this);
    }
}
