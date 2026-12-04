using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace Authelia_Auth.E2E;

/// <summary>
/// Logs in to a real Jellyfin through the installed plugin and a real Authelia.
/// Authelia's users are in e2e/authelia/users_database.yml.
/// </summary>
public class LoginTests : IClassFixture<JellyfinServer>
{
    private readonly JellyfinServer _jellyfin;

    public LoginTests(JellyfinServer jellyfin)
    {
        _jellyfin = jellyfin;
    }

    [Fact]
    public async Task PluginIsLoadedInTheExpectedVersion()
    {
        var plugin = await _jellyfin.FindPlugin();

        Assert.NotNull(plugin);
        Assert.Equal("Active", plugin["Status"]!.GetValue<string>());
        Assert.Equal(JellyfinServer.Env("EXPECTED_PLUGIN_VERSION"), plugin["Version"]!.GetValue<string>());
    }

    [Fact]
    public async Task FirstLoginCreatesUserWithAdminRightsFromAutheliaGroup()
    {
        var user = await LoginOk("alice", "alice-password");

        Assert.Equal("alice", user["Name"]!.GetValue<string>());
        Assert.True(user["Policy"]!["IsAdministrator"]!.GetValue<bool>());
        Assert.Equal(JellyfinServer.ProviderId, user["Policy"]!["AuthenticationProviderId"]!.GetValue<string>());
    }

    [Fact]
    public async Task FirstLoginCreatesUserWithoutAdminRightsOutsideAdminGroup()
    {
        var user = await LoginOk("bob", "bob-password");

        Assert.Equal("bob", user["Name"]!.GetValue<string>());
        Assert.False(user["Policy"]!["IsAdministrator"]!.GetValue<bool>());
        Assert.Equal(JellyfinServer.ProviderId, user["Policy"]!["AuthenticationProviderId"]!.GetValue<string>());
    }

    [Fact]
    public async Task ExistingUserLogsInWithTheCasingAutheliaKnows()
    {
        var created = await LoginOk("bob", "bob-password");
        var again = await LoginOk("BOB", "bob-password");

        Assert.Equal(created["Id"]!.GetValue<string>(), again["Id"]!.GetValue<string>());
        Assert.Equal("bob", again["Name"]!.GetValue<string>());
    }

    [Fact]
    public async Task LoginRestoresAdminRightsOfExistingUser()
    {
        var id = (await LoginOk("alice", "alice-password"))["Id"]!.GetValue<string>();

        var user = await _jellyfin.FindUser("alice");
        var policy = user!["Policy"]!.DeepClone();
        policy["IsAdministrator"] = false;
        await _jellyfin.Send(HttpMethod.Post, $"/Users/{id}/Policy", _jellyfin.AdminToken, policy);
        Assert.False((await _jellyfin.FindUser("alice"))!["Policy"]!["IsAdministrator"]!.GetValue<bool>());

        var again = await LoginOk("alice", "alice-password");
        Assert.True(again["Policy"]!["IsAdministrator"]!.GetValue<bool>());
        Assert.True((await _jellyfin.FindUser("alice"))!["Policy"]!["IsAdministrator"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("bob", "wrong-password")]
    [InlineData("mallory", "mallory-password")]
    public async Task WrongCredentialsAreRejected(string username, string password)
    {
        using var response = await _jellyfin.Login(username, password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        if (username == "mallory")
        {
            Assert.Null(await _jellyfin.FindUser(username));
        }
    }

    [Fact]
    public async Task UserWithoutAccessToJellyfinIsRejectedAndNotCreated()
    {
        using var response = await _jellyfin.Login("carol", "carol-password");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(await _jellyfin.FindUser("carol"));
    }

    private async Task<JsonNode> LoginOk(string username, string password)
    {
        using var response = await _jellyfin.Login(username, password);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"login as {username}: {(int)response.StatusCode} {body}");
        return JsonNode.Parse(body)!["User"]!;
    }
}
