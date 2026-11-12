using Beacon.Core.Build;

namespace Beacon.Core.Tests;

public sealed class BuildInfoTests
{
    [Fact]
    public void Version_is_expected()
    {
        Assert.Equal("0.2.0", BuildInfo.Version);
    }

    [Fact]
    public void User_agent_uses_launcher_name_and_version()
    {
        Assert.Equal("BeaconLauncher/0.2.0", BuildInfo.UserAgent);
    }

    [Fact]
    public void Game_launcher_fields_are_set()
    {
        Assert.Equal("BeaconLauncher", BuildInfo.GameLauncherName);
        Assert.Equal("0.2.0", BuildInfo.GameLauncherVersion);
    }
}
