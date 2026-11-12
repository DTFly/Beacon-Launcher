using Beacon.Core.Configuration;

namespace Beacon.Core.Tests;

public sealed class IsolationPolicyTests
{
    [Theory]
    [InlineData("always", IsolationPolicy.Always)]
    [InlineData("on", IsolationPolicy.Always)]
    [InlineData("modded", IsolationPolicy.Modded)]
    [InlineData("auto", IsolationPolicy.Modded)]
    [InlineData("never", IsolationPolicy.Never)]
    [InlineData("off", IsolationPolicy.Never)]
    [InlineData(null, IsolationPolicy.Modded)]
    public void Normalize_maps_old_and_new_values(string? input, string expected)
    {
        Assert.Equal(expected, IsolationPolicy.Normalize(input));
    }

    [Theory]
    [InlineData(IsolationPolicy.Always, false, true)]
    [InlineData(IsolationPolicy.Always, true, true)]
    [InlineData(IsolationPolicy.Modded, false, false)]
    [InlineData(IsolationPolicy.Modded, true, true)]
    [InlineData(IsolationPolicy.Never, false, false)]
    [InlineData(IsolationPolicy.Never, true, false)]
    public void ShouldIsolate_uses_the_strategy_and_loader_state(
        string strategy,
        bool modded,
        bool expected)
    {
        Assert.Equal(expected, IsolationPolicy.ShouldIsolate(strategy, modded));
    }
}
