using System.Text.Json;
using Beacon.Core.Launching;

namespace Beacon.Core.Tests;

public sealed class RuleEvaluatorTests
{
    [Fact]
    public void Missing_rules_are_allowed()
    {
        using var document = JsonDocument.Parse("{}");
        Assert.True(RuleEvaluator.IsAllowed(default, new RuleContext(false)));
        Assert.True(RuleEvaluator.IsAllowed(
            document.RootElement,
            new RuleContext(false)));
    }

    [Fact]
    public void Empty_rules_are_allowed()
    {
        Assert.True(Evaluate("[]", false));
    }

    [Fact]
    public void Windows_allow_rule_matches_on_windows()
    {
        Assert.Equal(
            OperatingSystem.IsWindows(),
            Evaluate("""[{ "action": "allow", "os": { "name": "windows" } }]""", false));
    }

    [Fact]
    public void Linux_allow_rule_does_not_match_on_windows()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.False(Evaluate(
                """[{ "action": "allow", "os": { "name": "linux" } }]""",
                false));
        }
    }

    [Fact]
    public void Disallow_rule_overrides_allow()
    {
        if (!OperatingSystem.IsWindows())
            return;

        Assert.False(Evaluate(
            """
            [
              { "action": "allow", "os": { "name": "windows" } },
              { "action": "disallow", "os": { "name": "windows" } }
            ]
            """,
            false));
    }

    [Fact]
    public void Universal_os_name_matches_any_operating_system()
    {
        Assert.True(Evaluate(
            """[{ "action": "allow", "os": { "name": "universal" } }]""",
            false));
    }

    [Fact]
    public void Feature_rules_follow_the_context()
    {
        const string json =
            """[{ "action": "allow", "features": { "has_custom_resolution": true } }]""";

        Assert.True(Evaluate(json, true));
        Assert.False(Evaluate(json, false));
    }

    [Fact]
    public void Rule_without_os_or_features_matches()
    {
        Assert.True(Evaluate("""[{ "action": "allow" }]""", false));
    }

    private static bool Evaluate(string rulesJson, bool hasCustomResolution)
    {
        using var document = JsonDocument.Parse(rulesJson);
        return RuleEvaluator.IsAllowed(
            document.RootElement,
            new RuleContext(hasCustomResolution));
    }
}
