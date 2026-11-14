using Beacon.Core.Mods;

namespace Beacon.Core.Tests;

public sealed class ModRankingTests
{
    [Fact]
    public void Default_sort_prefers_modrinth_by_its_source_weight()
    {
        var curseForge = Project(ModSource.CurseForge, "CurseForge Mod", 5000);
        var modrinth = Project(ModSource.Modrinth, "Modrinth Mod", 1000);
        var projects = new List<ModProject> { curseForge, modrinth };

        ModRanking.SortDefault(projects, null);

        Assert.Equal("Modrinth Mod", projects[0].Name);
        Assert.Equal("CurseForge Mod", projects[1].Name);
    }

    [Fact]
    public void Default_sort_orders_one_source_by_downloads()
    {
        var popular = Project(ModSource.CurseForge, "Popular", 9000);
        var niche = Project(ModSource.CurseForge, "Niche", 100);
        var projects = new List<ModProject> { niche, popular };

        ModRanking.SortDefault(projects, "");

        Assert.Equal("Popular", projects[0].Name);
        Assert.Equal("Niche", projects[1].Name);
    }

    [Fact]
    public void Default_sort_lets_a_name_match_outrank_more_downloads()
    {
        var exact = Project(ModSource.CurseForge, "JEI", 100);
        var unrelated = Project(ModSource.CurseForge, "Some Popular Mod", 100_000_000);
        var projects = new List<ModProject> { unrelated, exact };

        ModRanking.SortDefault(projects, "JEI");

        Assert.Equal("JEI", projects[0].Name);
    }

    private static ModProject Project(
        ModSource source,
        string name,
        long downloads) =>
        new(
            source,
            $"{source}-{name}",
            name.ToLowerInvariant().Replace(' ', '-'),
            name,
            string.Empty,
            null,
            downloads,
            null,
            Array.Empty<string>(),
            null);
}
