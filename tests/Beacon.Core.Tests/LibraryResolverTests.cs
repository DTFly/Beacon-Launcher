using System.Text.Json;
using Beacon.Core.Launching;

namespace Beacon.Core.Tests;

public sealed class LibraryResolverTests
{
    [Fact]
    public void ResolveElements_uses_natives_classifier_for_legacy_libraries()
    {
        using var temp = new TempDirectory();
        using var document = JsonDocument.Parse("""
        [
          {
            "name": "net.java.jinput:jinput-platform:2.0.5",
            "downloads": {
              "classifiers": {
                "natives-windows": {
                  "path": "net/java/jinput/jinput-platform/2.0.5/jinput-platform-2.0.5-natives-windows.jar",
                  "url": "https://libraries.minecraft.net/net/java/jinput/jinput-platform/2.0.5/jinput-platform-2.0.5-natives-windows.jar",
                  "sha1": "385ee093e01f587f30ee1c8a2ee7d408fd732e16",
                  "size": 155179
                }
              }
            },
            "natives": {
              "windows": "natives-windows"
            }
          }
        ]
        """);

        var libraries = LibraryResolver.ResolveElements(
            document.RootElement.EnumerateArray().Select(element => element.Clone()),
            temp.Path,
            new RuleContext(hasCustomResolution: false));

        var library = Assert.Single(libraries);
        Assert.True(library.IsNative);
        Assert.EndsWith(
            "jinput-platform-2.0.5-natives-windows.jar",
            library.RelativePath,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("jinput-platform-2.0.5.jar", library.RelativePath);
        Assert.Equal(
            "https://libraries.minecraft.net/net/java/jinput/jinput-platform/2.0.5/jinput-platform-2.0.5-natives-windows.jar",
            library.Url);
    }
}
