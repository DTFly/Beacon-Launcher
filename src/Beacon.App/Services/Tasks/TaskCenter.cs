using System.Collections.ObjectModel;

namespace Beacon.App.Services.Tasks;

/// <summary>
/// 应用级任务列表。所有方法都应在 UI 线程调用；进度回调通过
/// <see cref="Progress{T}"/> 回到 UI 线程后再写入这里。
/// </summary>
public sealed class TaskCenter
{
    public ObservableCollection<LauncherTask> Tasks { get; } = [];

    public LauncherTask Start(
        LauncherTaskKind kind,
        string title,
        string subtitle)
    {
        var task = new LauncherTask(kind, title, subtitle);
        Tasks.Insert(0, task);
        return task;
    }

    public void Report(
        LauncherTask task,
        string status,
        string? detail = null,
        double? percent = null) =>
        task.Report(status, detail, percent);

    public void Complete(LauncherTask task, string detail) =>
        task.Complete(detail);

    public void Fail(LauncherTask task, string detail) =>
        task.Fail(detail);

    public void Cancel(LauncherTask task, string detail) =>
        task.Cancel(detail);

    public int ClearTerminal()
    {
        var removed = 0;
        for (var i = Tasks.Count - 1; i >= 0; i--)
        {
            if (!Tasks[i].IsTerminal)
                continue;

            Tasks.RemoveAt(i);
            removed++;
        }

        return removed;
    }
}
