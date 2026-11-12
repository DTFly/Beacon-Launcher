using Beacon.Core.Versions;

namespace Beacon.Core.Tests;

public sealed class VersionWikiTests
{
    [Fact]
    public void Modern_versions_link_directly_to_the_chinese_wiki()
    {
        Assert.Equal(
            "https://zh.minecraft.wiki/w/Java%E7%89%8826.3",
            VersionWiki.GetUrl("26.3"));
        Assert.Equal(
            "https://zh.minecraft.wiki/w/Java%E7%89%881.21.1",
            VersionWiki.GetUrl("1.21.1"));
    }

    [Fact]
    public void Legacy_and_special_versions_fall_back_to_wiki_search()
    {
        var beta = VersionWiki.GetUrl("b1.7.3");
        Assert.StartsWith("https://zh.minecraft.wiki/w/Special:Search?search=", beta);
        Assert.Contains("Java%E7%89%88%20b1.7.3", beta);

        var combat = VersionWiki.GetUrl("1_14_combat-212796");
        Assert.StartsWith("https://zh.minecraft.wiki/w/Special:Search?search=", combat);
    }

    [Fact]
    public void Empty_version_id_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => VersionWiki.GetUrl(" "));
    }
}
