namespace Beacon.Core.Mods;

/// <summary>
/// 默认排序：按来源加权的下载量排序；有搜索词时叠加名称/简介相关性。
/// </summary>
public static class ModRanking
{
    private const double ModrinthWeight = 7.0;
    private const double CurseForgeWeight = 1.0;

    public static void SortDefault(List<ModProject> projects, string? query)
    {
        ArgumentNullException.ThrowIfNull(projects);
        if (projects.Count < 2)
            return;

        var text = (query ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            var sorted = projects
                .OrderByDescending(WeightedDownloads)
                .ToList();
            projects.Clear();
            projects.AddRange(sorted);
            return;
        }

        var relevance = new double[projects.Count];
        var maxRelevance = 0d;
        for (var index = 0; index < projects.Count; index++)
        {
            relevance[index] = SearchRelevance(projects[index], text);
            if (relevance[index] > maxRelevance)
                maxRelevance = relevance[index];
        }

        var scored = new List<(ModProject Project, double Score)>(projects.Count);
        for (var index = 0; index < projects.Count; index++)
        {
            var project = projects[index];
            var popularity = Math.Log10(Math.Max(project.DownloadCount, 1) * Weight(project)) / 9;
            var relevanceScore = maxRelevance > 0 ? relevance[index] / maxRelevance : 0;
            scored.Add((project, popularity + relevanceScore));
        }

        var ordered = scored
            .OrderByDescending(item => item.Score)
            .Select(item => item.Project)
            .ToList();
        projects.Clear();
        projects.AddRange(ordered);
    }

    public static double WeightedDownloads(ModProject project) =>
        project.DownloadCount * Weight(project);

    private static double Weight(ModProject project) =>
        project.Source == ModSource.Modrinth ? ModrinthWeight : CurseForgeWeight;

    private static double SearchRelevance(ModProject project, string query)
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
}
