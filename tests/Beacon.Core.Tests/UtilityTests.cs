using System.Text.Json;
using Beacon.Core.Utilities;

namespace Beacon.Core.Tests;

public sealed class UtilityTests
{
    [Fact]
    public void Json_reader_handles_strings_numbers_and_arrays()
    {
        using var document = JsonDocument.Parse(
            """
            {
              "name": "Test",
              "projectID": 123,
              "downloads": [ "a", "", "b" ]
            }
            """);
        var root = document.RootElement;

        Assert.Equal("Test", root.GetString("name"));
        Assert.Equal("123", root.GetStringOrNumber("projectID"));
        Assert.Equal(["a", "b"], root.GetStringArray("downloads"));
    }

    [Fact]
    public void Path_sanitizer_replaces_invalid_characters()
    {
        Assert.Equal("a_b", PathUtility.SanitizeFileName("a/b", "fallback"));
        Assert.Equal("fallback", PathUtility.SanitizeFileName(" ", "fallback"));
        Assert.Equal("1.20.1", PathUtility.StripMavenExtension("1.20.1@zip"));
    }

    [Theory]
    [InlineData(1024, "1.0 KB")]
    [InlineData(1024 * 1024, "1.0 MB")]
    public void Byte_formatter_is_consistent(long bytes, string expected)
    {
        Assert.Equal(expected, ByteFormatter.Format(bytes));
    }
}
