using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace Authelia_Auth.E2E;

/// <summary>
/// A fresh Jellyfin started by e2e/run.sh: completes its startup wizard and configures the plugin.
/// </summary>
public sealed class JellyfinServer : IAsyncLifetime
{
    public const string PluginId = "6bb8dbba-2aaa-4b19-9da4-f3bbb6c44091";
    public const string ProviderId = "Jellyfin.Plugin.Authelia_Auth.AutheliaAuthenticationProviderPlugin";
    public const string AdminGroup = "jellyfin-admins";

    private const string AdminName = "admin";
    private const string AdminPassword = "admin-password";

    public HttpClient Http { get; } = new() { BaseAddress = new Uri(Env("JELLYFIN_URL")) };

    public string AdminToken { get; private set; } = string.Empty;

    public static string Env(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"{name} is not set, run the end-to-end tests with e2e/run.sh");

    public async Task InitializeAsync()
    {
        var info = await WaitUntilUp();
        if (info["StartupWizardCompleted"]?.GetValue<bool>() != true)
        {
            await Send(HttpMethod.Post, "/Startup/Configuration", null, new JsonObject
            {
                ["UICulture"] = "en-US",
                ["MetadataCountryCode"] = "US",
                ["PreferredMetadataLanguage"] = "en",
            });
            await Send(HttpMethod.Get, "/Startup/User", null);
            await Send(HttpMethod.Post, "/Startup/User", null, new JsonObject
            {
                ["Name"] = AdminName,
                ["Password"] = AdminPassword,
            });
            await Send(HttpMethod.Post, "/Startup/Complete", null);
        }

        var admin = await Login(AdminName, AdminPassword);
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        AdminToken = (await ReadJson(admin))["AccessToken"]!.GetValue<string>();

        // Jellyfin starts without a plugin it cannot load, and says why only in its log.
        var plugin = await FindPlugin();
        Assert.True(
            plugin?["Status"]?.GetValue<string>() == "Active",
            $"The plugin is not loaded ({plugin?.ToJsonString() ?? "not installed"}), see the Jellyfin log below.");

        // The same settings the plugin's configuration page would post.
        await Send(HttpMethod.Post, $"/Plugins/{PluginId}/Configuration", AdminToken, new JsonObject
        {
            ["AutheliaServer"] = Env("AUTHELIA_URL"),
            ["AutheliaRootCa"] = await File.ReadAllTextAsync(Env("AUTHELIA_ROOT_CA_FILE")),
            ["AutheliaAdminGroup"] = AdminGroup,
            ["CreateUserIfNotExists"] = true,
            ["JellyfinUrl"] = Env("JELLYFIN_PUBLIC_URL"),
        });
    }

    public Task DisposeAsync()
    {
        Http.Dispose();
        return Task.CompletedTask;
    }

    public Task<HttpResponseMessage> Login(string username, string password)
    {
        var request = Request(HttpMethod.Post, "/Users/AuthenticateByName", null);
        request.Content = JsonContent.Create(new JsonObject { ["Username"] = username, ["Pw"] = password });
        return Http.SendAsync(request);
    }

    public async Task<JsonObject?> FindPlugin()
    {
        var plugins = (JsonArray)await ReadJson(await Send(HttpMethod.Get, "/Plugins", AdminToken));
        return plugins.OfType<JsonObject>().SingleOrDefault(p => Guid.Parse(p["Id"]!.GetValue<string>()) == Guid.Parse(PluginId));
    }

    public async Task<JsonObject?> FindUser(string name)
    {
        var users = (JsonArray)await ReadJson(await Send(HttpMethod.Get, "/Users", AdminToken));
        return users.OfType<JsonObject>().SingleOrDefault(u =>
            string.Equals(u["Name"]?.GetValue<string>(), name, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? token, JsonNode? body = null)
    {
        var request = Request(method, path, token);
        if (body != null)
        {
            request.Content = JsonContent.Create(body);
        }

        var response = await Http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            Assert.Fail($"{method} {path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }

        return response;
    }

    public static async Task<JsonNode> ReadJson(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    private HttpRequestMessage Request(HttpMethod method, string path, string? token)
    {
        var request = new HttpRequestMessage(method, path);
        var auth = "MediaBrowser Client=\"e2e\", Device=\"e2e\", DeviceId=\"authelia-e2e\", Version=\"1.0.0\"";
        if (token != null)
        {
            auth += $", Token=\"{token}\"";
        }

        request.Headers.TryAddWithoutValidation("Authorization", auth);
        return request;
    }

    private async Task<JsonNode> WaitUntilUp()
    {
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (true)
        {
            // While starting, Jellyfin answers every request with a 503 or an HTML page of its own.
            try
            {
                using var health = await Http.GetAsync("/health");
                if (health.IsSuccessStatusCode && await health.Content.ReadAsStringAsync() == "Healthy")
                {
                    using var response = await Http.GetAsync("/System/Info/Public");
                    if (response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "application/json")
                    {
                        return await ReadJson(response);
                    }
                }
            }
            catch (HttpRequestException) when (DateTime.UtcNow < deadline)
            {
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Jellyfin did not start in time");
            }

            await Task.Delay(1000);
        }
    }
}
