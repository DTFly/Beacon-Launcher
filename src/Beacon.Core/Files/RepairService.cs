using System.Diagnostics;

namespace Beacon.Core.Files;

public sealed class RepairService
{
    private readonly RepairPlanner _planner;
    private readonly Downloader _downloader;

    public RepairService(RepairPlanner planner, Downloader downloader)
    {
        _planner = planner ?? throw new ArgumentNullException(nameof(planner));
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
    }

    public async Task<RepairResult> RepairAsync(
        RepairPlan plan,
        MirrorMode mirror,
        IProgress<RepairProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var stopwatch = Stopwatch.StartNew();
        var reporter = new RepairProgressReporter(progress);
        var failures = new List<RepairFailure>();
        var warnings = new List<string>(plan.Warnings);
        var counters = new Counters();

        foreach (var issue in plan.Issues)
        {
            failures.Add(new RepairFailure(
                issue.Path,
                RepairItem.GetKindName(issue.Kind),
                issue.Message));
        }

        async Task<int> RunPhaseAsync(
            string phase,
            IReadOnlyList<RepairItem> items,
            int maxConcurrency)
        {
            if (items.Count == 0)
                return 0;

            reporter.StartPhase(phase, items.Count);
            var phaseFailures = 0;
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = maxConcurrency,
                CancellationToken = cancellationToken,
            };

            await Parallel.ForEachAsync(items, parallelOptions, async (item, token) =>
            {
                void AddFailure(string message)
                {
                    lock (failures)
                    {
                        failures.Add(new RepairFailure(item.Path, item.KindName, message));
                    }

                    Interlocked.Increment(ref phaseFailures);
                }

                reporter.FileStarted(item.DisplayName);
                try
                {
                    var outcome = await _downloader
                        .DownloadAsync(item, mirror, reporter.AddBytes, token)
                        .ConfigureAwait(false);
                    counters.Add(outcome);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (DownloadFailedException ex)
                {
                    AddFailure(ex.Message);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                               NotSupportedException or ArgumentException)
                {
                    AddFailure(ex.Message);
                }
                finally
                {
                    counters.MarkChecked();
                    reporter.FileCompleted();
                }
            }).ConfigureAwait(false);

            reporter.CompletePhase();
            return phaseFailures;
        }

        var indexFailed = false;
        if (plan.AssetIndexItem is not null)
        {
            indexFailed = await RunPhaseAsync(
                    "资源索引",
                    [plan.AssetIndexItem],
                    _downloader.MaxConcurrency)
                .ConfigureAwait(false) > 0;
        }

        await RunPhaseAsync("基础文件", plan.Items, _downloader.MaxConcurrency)
            .ConfigureAwait(false);

        var indexBlocked = plan.Issues.Any(issue => issue.Kind == RepairItemKind.AssetIndex);
        if (plan.AssetIndex is not null && !indexFailed && !indexBlocked)
        {
            AssetRepairPlan? assetPlan = null;
            try
            {
                assetPlan = _planner.BuildAssetItems(plan);
            }
            catch (RepairException ex)
            {
                failures.Add(new RepairFailure(
                    plan.AssetIndex.Path,
                    RepairItem.GetKindName(RepairItemKind.AssetIndex),
                    ex.Message));
            }

            if (assetPlan is not null)
            {
                foreach (var issue in assetPlan.Issues)
                {
                    failures.Add(new RepairFailure(
                        issue.Path,
                        RepairItem.GetKindName(issue.Kind),
                        issue.Message));
                }

                warnings.AddRange(assetPlan.Warnings);

                await RunPhaseAsync(
                        "资源对象",
                        assetPlan.Items,
                        _downloader.AssetConcurrency)
                    .ConfigureAwait(false);

                MapLegacyAssets(plan, failures, warnings, cancellationToken);
            }
        }

        stopwatch.Stop();

        return new RepairResult(
            Checked: counters.Checked,
            Downloaded: counters.Downloaded,
            Skipped: counters.Skipped,
            Failed: failures.Count,
            BytesDownloaded: counters.BytesDownloaded,
            HttpRequests: _downloader.HttpRequests,
            Duration: stopwatch.Elapsed,
            Failures: failures,
            Warnings: warnings.Distinct(StringComparer.Ordinal).ToList());
    }

    private static void MapLegacyAssets(
        RepairPlan plan,
        List<RepairFailure> failures,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        if (plan.AssetIndex is null || !File.Exists(plan.AssetIndex.Path))
            return;

        LegacyAssetLayout layout;
        try
        {
            layout = LegacyAssetMapper.ReadLayout(
                plan.AssetIndex.Path,
                plan.AssetsDirectory,
                plan.GameDirectory,
                plan.AssetIndex.Id);
        }
        catch (Exception ex) when (ex is LegacyAssetException or IOException or
                                       UnauthorizedAccessException)
        {
            warnings.Add($"旧版资源映射已跳过：{ex.Message}");
            return;
        }

        warnings.AddRange(layout.Warnings);
        if (!layout.RequiresMapping)
            return;

        var result = LegacyAssetMapper.Materialize(
            layout,
            cancellationToken,
            verifyExistingContent: true);
        warnings.AddRange(result.Warnings);
        failures.AddRange(result.Failures);
    }

    private sealed class Counters
    {
        private int _checked;
        private int _downloaded;
        private int _skipped;
        private long _bytesDownloaded;

        public int Checked => Volatile.Read(ref _checked);
        public int Downloaded => Volatile.Read(ref _downloaded);
        public int Skipped => Volatile.Read(ref _skipped);
        public long BytesDownloaded => Interlocked.Read(ref _bytesDownloaded);

        public void MarkChecked() => Interlocked.Increment(ref _checked);

        public void Add(DownloadOutcome outcome)
        {
            if (outcome.Downloaded)
            {
                Interlocked.Increment(ref _downloaded);
                Interlocked.Add(ref _bytesDownloaded, outcome.BytesDownloaded);
            }
            else
            {
                Interlocked.Increment(ref _skipped);
            }
        }
    }
}

internal sealed class RepairProgressReporter
{
    private readonly IProgress<RepairProgress>? _progress;
    private readonly object _stateGate = new();
    private readonly object _reportGate = new();
    private readonly Stopwatch _phaseWatch = new();

    private string _phase = "准备";
    private int _total;
    private int _completed;
    private long _bytes;
    private string? _currentFile;
    private long _lastReportTick;

    public RepairProgressReporter(IProgress<RepairProgress>? progress)
    {
        _progress = progress;
    }

    public void StartPhase(string phase, int total)
    {
        if (_progress is null)
            return;

        lock (_stateGate)
        {
            _phase = phase;
            _total = total;
            _completed = 0;
            _bytes = 0;
            _currentFile = null;
            _phaseWatch.Restart();
            _lastReportTick = 0;
        }

        Report(force: true);
    }

    public void FileStarted(string displayName)
    {
        if (_progress is null)
            return;

        lock (_stateGate)
            _currentFile = displayName;

        Report(force: false);
    }

    public void FileCompleted()
    {
        if (_progress is null)
            return;

        bool completed;
        lock (_stateGate)
        {
            _completed++;
            completed = _completed >= _total;
        }

        Report(force: completed);
    }

    public void AddBytes(long bytes)
    {
        if (_progress is null || bytes <= 0)
            return;

        lock (_stateGate)
            _bytes += bytes;

        Report(force: false);
    }

    public void CompletePhase() => Report(force: true);

    private void Report(bool force)
    {
        if (_progress is null)
            return;

        lock (_reportGate)
        {
            RepairProgress snapshot;
            lock (_stateGate)
            {
                var now = Environment.TickCount64;
                if (!force && now - _lastReportTick < 150)
                    return;

                _lastReportTick = now;

                var elapsed = _phaseWatch.Elapsed.TotalSeconds;
                var speed = elapsed > 0.2 ? (long)(_bytes / elapsed) : 0;

                snapshot = new RepairProgress(
                    _phase,
                    _completed,
                    _total,
                    _bytes,
                    speed,
                    _currentFile);
            }

            try
            {
                _progress.Report(snapshot);
            }
            catch
            {
                // A progress sink must never break the repair.
            }
        }
    }
}
