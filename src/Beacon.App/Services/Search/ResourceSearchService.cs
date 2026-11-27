using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Beacon.App.Features.Download;
using Beacon.Core.Install;
using Beacon.Core.Mods;

namespace Beacon.App.Services.Search;

/// <summary>
/// 统一的资源检索入口。内容分类同时查询 Modrinth 与 CurseForge，
/// 合并后按默认排列规则排序；为了尽快显示结果，不做跨来源去重。
/// 原版版本也在这里过滤。
/// 后续的类别、加载器、游戏版本筛选都接在这个文件里，不再分散到各页面。
/// 当前暂不实现（已记录）：
/// - 类别分类：合并 Modrinth / CurseForge 的类别体系；
/// - 加载器分类：仅模组资源使用；
/// - 版本分类：按游戏版本筛选/分组；
/// - 按下载量排序：作为第二种排列方式。
/// </summary>
public sealed class ResourceSearchService
{
    public const int PageSize = 40;

    private readonly LauncherContext _context;

    public ResourceSearchService(LauncherContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public ResourceSearchSession CreateContentSession(ContentKind kind, string? query) =>
        new(_context, kind, NormalizeQuery(query));

    /// <summary>
    /// 原版版本检索。后续版本分类/搜索词的变化都走这里，页面只负责显示结果。
    /// </summary>
    public static IReadOnlyList<DownloadItemViewModel> FilterVanilla(
        IReadOnlyList<DownloadItemViewModel> items,
        string? query,
        VanillaVersionFilter filter)
    {
        ArgumentNullException.ThrowIfNull(items);

        IEnumerable<DownloadItemViewModel> filtered = items;

        filtered = filter switch
        {
            VanillaVersionFilter.Release => filtered.Where(item =>
                item.VanillaVersion?.Kind == MinecraftVersionKind.Release),
            VanillaVersionFilter.Snapshot => filtered.Where(item =>
                item.VanillaVersion?.Kind == MinecraftVersionKind.Snapshot),
            VanillaVersionFilter.AprilFools => filtered.Where(item =>
                item.VanillaVersion?.Kind == MinecraftVersionKind.AprilFools),
            VanillaVersionFilter.Ancient => filtered.Where(item =>
                item.VanillaVersion?.Kind is
                    MinecraftVersionKind.OldAlpha or MinecraftVersionKind.OldBeta),
            _ => filtered,
        };

        var text = NormalizeQuery(query);
        if (text.Length > 0)
        {
            filtered = filtered.Where(item =>
                item.Title.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                item.Subtitle.Contains(text, StringComparison.OrdinalIgnoreCase));
        }

        return filtered.ToList();
    }

    internal static void SortProjects(
        List<ModProject> projects,
        ContentKind kind,
        string? query)
    {
        var text = NormalizeQuery(query);
        projects.Sort((left, right) =>
            Score(right, kind, text).CompareTo(Score(left, kind, text)));
    }

    private static double Score(ModProject project, ContentKind kind, string query)
    {
        var weightedDownloads = Math.Max(project.DownloadCount, 1) * SourceWeight(kind, project.Source);
        if (query.Length == 0)
            return weightedDownloads;

        // 默认排列：下载量按对数计权，再叠加名称/简介关联度。
        // 中文名加分依赖外部名称库，这里暂不启用。
        return Math.Log10(weightedDownloads) / 9 + Relevance(project, query);
    }

    private static double SourceWeight(ContentKind kind, ModSource source) => kind switch
    {
        ContentKind.Mod or ContentKind.Modpack =>
            source == ModSource.CurseForge ? 1 : 5,
        ContentKind.DataPack =>
            source == ModSource.CurseForge ? 10 : 1,
        ContentKind.ResourcePack or ContentKind.Shader =>
            source == ModSource.CurseForge ? 1 : 4,
        _ => 1,
    };

    private static double Relevance(ModProject project, string query)
    {
        if (project.Name.Equals(query, StringComparison.OrdinalIgnoreCase))
            return 1.0;

        if (project.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            return 0.9;

        var tokens = query.Split(
            ' ',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length > 1)
        {
            var matches = 0;
            foreach (var token in tokens)
            {
                if (project.Name.Contains(token, StringComparison.OrdinalIgnoreCase))
                    matches++;
            }

            if (matches == tokens.Length)
                return 0.8;
            if (matches > 0)
                return 0.4 * matches / tokens.Length;
        }

        if (project.Slug.Contains(query, StringComparison.OrdinalIgnoreCase))
            return 0.7;

        if (project.Summary.Contains(query, StringComparison.OrdinalIgnoreCase))
            return 0.05;

        return 0;
    }

    private static string NormalizeQuery(string? query) => (query ?? string.Empty).Trim();
}

/// <summary>
/// 一次内容检索的分页状态。分页池按默认排列顺序维护，
/// 每页固定取出 40 条；只有来源耗尽（最后一页）时才可能少于 40 条。
/// 搜索词或分类变化时由页面丢弃并重新创建。
/// </summary>
public sealed class ResourceSearchSession
{
    private const int PageSize = ResourceSearchService.PageSize;

    private readonly LauncherContext _context;
    private readonly ContentKind _kind;
    private readonly string _query;
    private readonly HashSet<ModSource> _failedSources = [];
    private readonly HashSet<ModSource> _exhaustedSources = [];
    private readonly Dictionary<ModSource, int> _offsets = [];
    private readonly Dictionary<ModSource, int> _totals = [];
    private readonly List<ModProject> _pending = [];
    private readonly Dictionary<int, ContentSearchPage> _pages = [];

    internal ResourceSearchSession(
        LauncherContext context,
        ContentKind kind,
        string query)
    {
        _context = context;
        _kind = kind;
        _query = query;
    }

    public async Task<ContentSearchPage> GetPageAsync(
        int pageIndex,
        CancellationToken cancellationToken = default)
    {
        if (pageIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(pageIndex));

        if (_pages.TryGetValue(pageIndex, out var cached))
            return cached;

        await FillPendingAsync(cancellationToken).ConfigureAwait(false);

        var count = Math.Min(PageSize, _pending.Count);
        var projects = count == 0
            ? []
            : _pending.GetRange(0, count);
        if (count > 0)
            _pending.RemoveRange(0, count);

        var hasNext = _pending.Count > 0 || HasMoreSources();
        var result = new ContentSearchPage(projects, pageIndex > 0, hasNext);
        _pages[pageIndex] = result;
        return result;
    }

    /// <summary>
    /// 持续补齐分页池，直到够一页、或所有来源都没有更多资源。
    /// 不做跨来源去重；取用后剩下的结果会留到下一页，避免为了凑整页而丢弃资源。
    /// </summary>
    private async Task FillPendingAsync(CancellationToken cancellationToken)
    {
        while (_pending.Count < PageSize && HasMoreSources())
        {
            var queries = CreateQueries(cancellationToken);
            if (queries.Count == 0)
                break;

            var results = new List<(ModSource Source, ModSearchPage Page)>();
            Exception? firstError = null;
            var anySuccess = false;

            foreach (var (source, task) in queries)
            {
                try
                {
                    var page = await task.ConfigureAwait(false);
                    var offset = _offsets.GetValueOrDefault(source);
                    _totals[source] = page.TotalCount;
                    _offsets[source] = offset + page.Projects.Count;
                    anySuccess = true;
                    results.Add((source, page));

                    if (page.Projects.Count == 0)
                        _exhaustedSources.Add(source);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    firstError ??= ex;
                    _failedSources.Add(source);
                }
            }

            if (!anySuccess)
            {
                if (firstError is not null)
                    throw firstError;

                break;
            }

            foreach (var (_, page) in results)
                _pending.AddRange(page.Projects);

            ResourceSearchService.SortProjects(_pending, _kind, _query);
        }
    }

    private List<(ModSource Source, Task<ModSearchPage> Task)> CreateQueries(
        CancellationToken cancellationToken)
    {
        var queries = new List<(ModSource Source, Task<ModSearchPage> Task)>();

        if (CanQuery(ModSource.CurseForge))
        {
            var offset = _offsets.GetValueOrDefault(ModSource.CurseForge);
            queries.Add((
                ModSource.CurseForge,
                _context.ModCatalog.SearchSourceAsync(
                    ModSource.CurseForge,
                    _kind,
                    _query,
                    offset,
                    PageSize,
                    cancellationToken)));
        }

        if (_kind.ModrinthProjectType() is not null && CanQuery(ModSource.Modrinth))
        {
            var offset = _offsets.GetValueOrDefault(ModSource.Modrinth);
            queries.Add((
                ModSource.Modrinth,
                _context.ModCatalog.SearchSourceAsync(
                    ModSource.Modrinth,
                    _kind,
                    _query,
                    offset,
                    PageSize,
                    cancellationToken)));
        }

        return queries;
    }

    private bool CanQuery(ModSource source) =>
        !_failedSources.Contains(source) &&
        !_exhaustedSources.Contains(source) &&
        (!_totals.TryGetValue(source, out var total) ||
         _offsets.GetValueOrDefault(source) < total);

    private bool HasMoreSources() =>
        CanQuery(ModSource.CurseForge) ||
        (_kind.ModrinthProjectType() is not null && CanQuery(ModSource.Modrinth));
}

public sealed record ContentSearchPage(
    IReadOnlyList<ModProject> Projects,
    bool HasPrevious,
    bool HasNext);
