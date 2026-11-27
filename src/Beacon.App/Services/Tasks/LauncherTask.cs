using Avalonia.Media;
using Beacon.App.ViewModels;

namespace Beacon.App.Services.Tasks;

public enum LauncherTaskKind
{
    GameInstall,
    ContentInstall,
    ModpackInstall,
    Repair,
}

public enum LauncherTaskStatus
{
    Running,
    Completed,
    Failed,
    Canceled,
}

/// <summary>启动器中一个可见的下载、安装或修复任务。</summary>
public sealed class LauncherTask : ObservableObject
{
    private static readonly IBrush RunningBrush = new SolidColorBrush(Color.Parse("#1F9E91"));
    private static readonly IBrush CompletedBrush = new SolidColorBrush(Color.Parse("#1F7A4D"));
    private static readonly IBrush FailedBrush = new SolidColorBrush(Color.Parse("#B42318"));
    private static readonly IBrush CanceledBrush = new SolidColorBrush(Color.Parse("#8A919C"));

    private readonly CancellationTokenSource _cancellation = new();
    private LauncherTaskStatus _status = LauncherTaskStatus.Running;
    private string _statusText = "准备中";
    private string _detailText = string.Empty;
    private string _progressText = string.Empty;
    private double _progress;
    private bool _hasProgress;
    private bool _cancelRequested;
    private DateTimeOffset? _finishedAt;

    public LauncherTask(
        LauncherTaskKind kind,
        string title,
        string subtitle)
    {
        Kind = kind;
        Title = title ?? throw new ArgumentNullException(nameof(title));
        Subtitle = subtitle ?? string.Empty;
        StartedAt = DateTimeOffset.Now;
    }

    public LauncherTaskKind Kind { get; }

    public string Title { get; }

    public string Subtitle { get; }

    public DateTimeOffset StartedAt { get; }

    public DateTimeOffset? FinishedAt => _finishedAt;

    public LauncherTaskStatus Status => _status;

    public bool IsTerminal => _status is LauncherTaskStatus.Completed or
        LauncherTaskStatus.Failed or LauncherTaskStatus.Canceled;

    public string KindLabel => Kind switch
    {
        LauncherTaskKind.ModpackInstall => "整合包",
        LauncherTaskKind.Repair => "修复",
        _ => "安装",
    };

    public string StatusText => _statusText;

    public string DetailText => _detailText;

    public string ProgressText => _progressText;

    public double Progress => _progress;

    public bool HasProgress => _hasProgress;

    public bool CanCancel => _status == LauncherTaskStatus.Running && !_cancelRequested;

    public IBrush StatusBrush => _status switch
    {
        LauncherTaskStatus.Completed => CompletedBrush,
        LauncherTaskStatus.Failed => FailedBrush,
        LauncherTaskStatus.Canceled => CanceledBrush,
        _ => RunningBrush,
    };

    public string ElapsedText
    {
        get
        {
            var elapsed = (_finishedAt ?? DateTimeOffset.Now) - StartedAt;
            if (elapsed < TimeSpan.Zero)
                elapsed = TimeSpan.Zero;

            return elapsed.TotalHours >= 1
                ? $"用时 {elapsed:h\\:mm\\:ss}"
                : $"用时 {elapsed:mm\\:ss}";
        }
    }

    internal CancellationToken Token => _cancellation.Token;

    public bool RequestCancel()
    {
        if (!CanCancel)
            return false;

        _cancelRequested = true;
        _statusText = "正在取消…";
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(CanCancel));

        try
        {
            _cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 任务刚好结束；忽略这次取消请求。
        }

        return true;
    }

    internal void Report(string status, string? detail, double? percent)
    {
        if (IsTerminal || _cancelRequested)
            return;

        _statusText = string.IsNullOrWhiteSpace(status) ? _statusText : status;
        if (!string.IsNullOrEmpty(detail))
            _detailText = detail;

        if (percent is { } value)
        {
            _progress = Math.Clamp(value, 0, 100);
            _progressText = $"{_progress:0}%";
            _hasProgress = true;
        }
        else
        {
            _hasProgress = false;
            _progressText = string.Empty;
        }

        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(HasProgress));
    }

    internal void Complete(string detail) =>
        Finish(LauncherTaskStatus.Completed, "已完成", detail);

    internal void Fail(string detail) =>
        Finish(LauncherTaskStatus.Failed, "失败", detail);

    internal void Cancel(string detail) =>
        Finish(LauncherTaskStatus.Canceled, "已取消", detail);

    internal void Tick()
    {
        if (!IsTerminal)
            OnPropertyChanged(nameof(ElapsedText));
    }

    private void Finish(LauncherTaskStatus status, string statusText, string detail)
    {
        if (IsTerminal)
            return;

        _status = status;
        _statusText = statusText;
        _detailText = detail;
        _finishedAt = DateTimeOffset.Now;
        _hasProgress = false;
        _progressText = string.Empty;

        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsTerminal));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(StatusBrush));
        OnPropertyChanged(nameof(HasProgress));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(FinishedAt));
        OnPropertyChanged(nameof(ElapsedText));

        try
        {
            _cancellation.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // 已经释放，忽略。
        }
    }

}
