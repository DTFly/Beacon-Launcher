using Beacon.Core.Build;

namespace Beacon.Core.Tests;

public sealed class BuildSecretsTests
{
    [Fact]
    public void Secrets_are_readable_and_consistent()
    {
        Assert.NotNull(BuildSecrets.MsClientId);
        Assert.Equal(
            BuildSecrets.HasMsClientId,
            !string.IsNullOrWhiteSpace(BuildSecrets.MsClientId));
    }
}
