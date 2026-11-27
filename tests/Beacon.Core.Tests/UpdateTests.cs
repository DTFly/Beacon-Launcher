using System.Security.Cryptography;
using System.Text;
using Beacon.Core.Updates;

namespace Beacon.Core.Tests;

public sealed class UpdateTests
{
    [Theory]
    [InlineData("0.2.0", "0.2.0")]
    [InlineData("v0.3.0", "0.3.0")]
    [InlineData("1.2", "1.2.0")]
    [InlineData("1.2.3.4", "1.2.3.4")]
    [InlineData("1.2.0+abc", "1.2.0")]
    public void Versions_parse_supported_forms(string text, string expected)
    {
        Assert.True(LauncherVersion.TryParse(text, out var version));
        Assert.Equal(expected, version.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1.2.3-beta")]
    [InlineData("abc")]
    [InlineData("-1.2")]
    public void Versions_reject_invalid_forms(string text) =>
        Assert.False(LauncherVersion.TryParse(text, out _));

    [Fact]
    public void Versions_compare_numerically()
    {
        Assert.True(LauncherVersion.Parse("0.10.0") > LauncherVersion.Parse("0.9.9"));
        Assert.True(LauncherVersion.Parse("1.0.0") > LauncherVersion.Parse("0.99.99"));
        Assert.Equal(
            LauncherVersion.Parse("0.3.0"),
            LauncherVersion.Parse("v0.3.0"));
    }

    [Fact]
    public void Manifest_parser_reads_assets()
    {
        var release = UpdateManifestParser.Parse(BuildManifest());

        Assert.Equal("0.3.0", release.Version.ToString());
        Assert.Equal("测试更新", release.Notes);
        var asset = Assert.Single(release.Assets);
        Assert.Equal("win-x64", asset.Rid);
        Assert.Equal(new string('A', 64), asset.Sha256);
        Assert.Equal(1234, asset.Size);
        Assert.Equal("https://example.com/update.exe", Assert.Single(asset.Urls).AbsoluteUri);
        Assert.Same(asset, UpdateManifestParser.SelectAsset(release, "WIN-X64"));
    }

    [Fact]
    public void Manifest_parser_rejects_bad_hash()
    {
        var json = Encoding.UTF8.GetBytes(
            """
            {"version":"0.3.0","assets":[{"rid":"win-x64","urls":["https://example.com/a.exe"],"sha256":"bad","size":1}]}
            """);

        Assert.Throws<UpdateException>(() => UpdateManifestParser.Parse(json));
    }

    [Fact]
    public void Manifest_parser_rejects_plain_http_url()
    {
        var json = Encoding.UTF8.GetBytes(
            """
            {"version":"0.3.0","assets":[{"rid":"win-x64","urls":["http://example.com/a.exe"],"sha256":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA","size":1}]}
            """);

        Assert.Throws<UpdateException>(() => UpdateManifestParser.Parse(json));
    }

    [Fact]
    public void Manifest_parser_allows_loopback_http_for_local_tests()
    {
        var release = UpdateManifestParser.Parse(
            Encoding.UTF8.GetBytes(
                """
                {"version":"0.3.0","assets":[{"rid":"win-x64","urls":["http://127.0.0.1:8080/a.exe"],"sha256":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA","size":1}]}
                """));

        Assert.Single(release.Assets);
    }

    [Fact]
    public void Signature_verifier_accepts_valid_signature_and_rejects_tampering()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var manifest = BuildManifest();
        var signature = key.SignData(
            manifest,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);

        Assert.True(UpdateSignatureVerifier.Verify(manifest, signature, publicKey));

        manifest[0] ^= 0x01;
        Assert.False(UpdateSignatureVerifier.Verify(manifest, signature, publicKey));

        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var otherPublicKey = Convert.ToBase64String(otherKey.ExportSubjectPublicKeyInfo());
        Assert.False(UpdateSignatureVerifier.Verify(BuildManifest(), signature, otherPublicKey));
    }

    [Fact]
    public async Task Package_verifier_checks_size_and_hash()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "update.exe");
        var contents = new byte[] { 1, 2, 3, 4, 5 };
        await File.WriteAllBytesAsync(path, contents, TestContext.Current.CancellationToken);
        var hash = Convert.ToHexString(SHA256.HashData(contents));

        Assert.True(await UpdatePackageVerifier.VerifyAsync(
            path,
            contents.Length,
            hash,
            TestContext.Current.CancellationToken));
        Assert.False(await UpdatePackageVerifier.VerifyAsync(
            path,
            contents.Length + 1,
            hash,
            TestContext.Current.CancellationToken));
        Assert.False(await UpdatePackageVerifier.VerifyAsync(
            path,
            contents.Length,
            new string('B', 64),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public void File_swap_replaces_target_and_can_clean_up_backup()
    {
        using var temp = new TempDirectory();
        var target = Path.Combine(temp.Path, "Beacon Launcher.exe");
        var update = Path.Combine(temp.Path, "update.exe");
        File.WriteAllText(target, "old");
        File.WriteAllText(update, "new");

        UpdateFileSwap.Apply(target, update);

        Assert.Equal("new", File.ReadAllText(target));
        Assert.Equal("old", File.ReadAllText(target + UpdateFileSwap.BackupSuffix));
        Assert.False(File.Exists(update));

        File.WriteAllText(target + ".update.lock", string.Empty);
        UpdateFileSwap.TryCleanupBackup(target);
        Assert.False(File.Exists(target + UpdateFileSwap.BackupSuffix));
        Assert.False(File.Exists(target + ".update.lock"));
    }

    [Fact]
    public void File_swap_leaves_target_when_update_is_missing()
    {
        using var temp = new TempDirectory();
        var target = Path.Combine(temp.Path, "Beacon Launcher.exe");
        File.WriteAllText(target, "old");

        Assert.Throws<UpdateException>(() =>
            UpdateFileSwap.Apply(target, Path.Combine(temp.Path, "missing.exe")));
        Assert.Equal("old", File.ReadAllText(target));
    }

    [Fact]
    public void Signature_uri_appends_sig_before_query()
    {
        var uri = UpdateService.GetSignatureUri(
            new Uri("https://example.com/releases/latest.json?x=1"));

        Assert.Equal("https://example.com/releases/latest.json.sig?x=1", uri.AbsoluteUri);
    }

    [Fact]
    public void Update_state_throttles_automatic_checks_for_24_hours()
    {
        using var temp = new TempDirectory();
        var store = new UpdateStateStore(temp.Path);
        var now = DateTimeOffset.UtcNow;

        Assert.True(store.ShouldAutoCheck(now));

        store.Save(new UpdateState { LastCheckUtc = now.AddHours(-1) });
        Assert.False(store.ShouldAutoCheck(now));

        store.Save(new UpdateState { LastCheckUtc = now.AddHours(-25) });
        Assert.True(store.ShouldAutoCheck(now));

        // 系统时间回拨时也允许重新检查，避免永远卡住。
        store.Save(new UpdateState { LastCheckUtc = now.AddHours(1) });
        Assert.True(store.ShouldAutoCheck(now));
    }

    private static byte[] BuildManifest() =>
        Encoding.UTF8.GetBytes(
            """
            {
              "version": "0.3.0",
              "publishedAt": "2026-12-01T08:00:00Z",
              "notes": "测试更新",
              "assets": [
                {
                  "rid": "win-x64",
                  "urls": ["https://example.com/update.exe"],
                  "sha256": "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
                  "size": 1234
                }
              ]
            }
            """);
}
