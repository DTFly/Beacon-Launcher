using Beacon.Core.Mods;

namespace Beacon.Core.Tests;

public sealed class ContentKindTests
{
    [Fact]
    public void Content_kinds_use_the_expected_curseforge_classes()
    {
        Assert.Equal(6, ContentKind.Mod.CurseForgeClassId());
        Assert.Equal(4471, ContentKind.Modpack.CurseForgeClassId());
        Assert.Equal(12, ContentKind.ResourcePack.CurseForgeClassId());
        Assert.Equal(6945, ContentKind.DataPack.CurseForgeClassId());
        Assert.Equal(6552, ContentKind.Shader.CurseForgeClassId());
        Assert.Equal(17, ContentKind.World.CurseForgeClassId());
    }

    [Fact]
    public void Only_worlds_do_not_support_modrinth()
    {
        Assert.True(ContentKind.Mod.SupportsModrinth());
        Assert.True(ContentKind.Modpack.SupportsModrinth());
        Assert.True(ContentKind.ResourcePack.SupportsModrinth());
        Assert.True(ContentKind.Shader.SupportsModrinth());
        Assert.True(ContentKind.DataPack.SupportsModrinth());
        Assert.False(ContentKind.World.SupportsModrinth());
    }
}
