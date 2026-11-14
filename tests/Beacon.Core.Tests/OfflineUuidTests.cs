using Beacon.Core.Auth;

namespace Beacon.Core.Tests;

public sealed class OfflineUuidTests
{
    [Fact]
    public void Steve_matches_the_standard_offline_uuid_vector()
    {
        var uuid = OfflineUuid.ComputeString("Steve");

        Assert.Equal("5627dd98-e6be-3c21-b8a8-e92344183641", uuid);
    }

    [Fact]
    public void Offline_uuid_uses_version_3_and_the_ietf_variant()
    {
        var uuid = OfflineUuid.ComputeString("Alex");
        var parts = uuid.Split('-');

        Assert.Equal(5, parts.Length);
        Assert.StartsWith("3", parts[2]);
        Assert.Contains(parts[3][0], "89ab");
    }

    [Fact]
    public void Offline_uuid_is_deterministic_for_the_same_name()
    {
        Assert.Equal(OfflineUuid.ComputeString("Steve"), OfflineUuid.ComputeString("Steve"));
        Assert.NotEqual(OfflineUuid.ComputeString("Steve"), OfflineUuid.ComputeString("Alex"));
    }

    [Fact]
    public void Account_save_does_not_leave_a_backup_file()
    {
        using var temp = new TempDirectory();
        var service = new AccountService(new Beacon.Core.Configuration.BlPaths(temp.Path));

        service.LoginOffline("Steve");
        Assert.False(File.Exists(service.AccountsFile + ".bak"));

        File.WriteAllText(service.AccountsFile + ".bak", "stale backup");
        service.LoginOffline("Alex");

        Assert.False(File.Exists(service.AccountsFile + ".bak"));
    }

    [Fact]
    public void Account_session_does_not_write_a_token_to_the_account_file()
    {
        using var temp = new TempDirectory();
        var service = new AccountService(new Beacon.Core.Configuration.BlPaths(temp.Path));
        var account = service.LoginOffline("Steve");
        var session = AccountService.CreateSession(account);
        var json = File.ReadAllText(service.AccountsFile);

        Assert.Equal("Steve", session.Name);
        Assert.Equal("5627dd98-e6be-3c21-b8a8-e92344183641", session.Uuid);
        Assert.Equal("legacy", session.UserType);
        Assert.DoesNotContain(session.AccessToken, json, StringComparison.Ordinal);
        Assert.DoesNotContain("accessToken", json, StringComparison.OrdinalIgnoreCase);
    }
}
