using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Metriquee.QueryApi.Apps;
using Metriquee.QueryApi.Audit;
using Metriquee.QueryApi.Mcp;
using Metriquee.QueryApi.Models;
using Metriquee.Shared.Apps;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace Metriquee.QueryApi.Tests;

/// <summary>The MCP endpoint, its OAuth server and its settings, over HTTP as an assistant uses them.</summary>
[Collection(MongoCollectionFixture.Name)]
public class McpTests(MongoFixture mongo)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Callback = "https://claude.ai/api/mcp/auth_callback";
    private const string Verifier = "test-verifier-0123456789-0123456789-0123456789";
    private const string OtherApp = "0193b4c2a1f07c3d9e8f00112233ccdd";

    [SkippableFact]
    public async Task Mcp_is_off_until_a_superadmin_turns_it_on()
    {
        await using var t = await StartAsync(enable: false);
        var token = await t.TokenAsync(readOnly: true);

        Assert.Equal(HttpStatusCode.NotFound, (await t.RpcAsync(token, "tools/list")).StatusCode);
        foreach (var path in new[]
                 {
                     "/.well-known/oauth-protected-resource", "/.well-known/oauth-protected-resource/mcp",
                     "/.well-known/oauth-authorization-server", "/oauth/authorize", "/api/oauth/consent"
                 })
            Assert.Equal(HttpStatusCode.NotFound, (await t.Admin.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await t.RegisterClientAsync(Callback)).StatusCode);

        var info = (await t.Admin.GetFromJsonAsync<McpInfoResponse>("/api/mcp", Json))!;
        Assert.Equal((false, "http://localhost/mcp"), (info.Enabled, info.Url));
        var settings = (await t.Admin.GetFromJsonAsync<McpSettingsResponse>("/api/settings/mcp", Json))!;
        Assert.False(settings.Enabled);
        Assert.Equal(18, settings.Tools.Count);

        // Only a superadmin sees or changes the settings.
        var viewer = await t.JoinAsync("viewer@test.local", "viewer");
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/settings/mcp")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync("/api/settings/mcp", Settings())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/mcp")).StatusCode);

        foreach (var bad in new[]
                 {
                     Settings(callsPerMinute: 0), Settings(callsPerMinute: 601), Settings(maxRows: 1),
                     Settings(maxRows: 201), Settings(disabledTools: ["api_request"])
                 })
            Assert.Equal(HttpStatusCode.BadRequest, (await t.Admin.PutAsJsonAsync("/api/settings/mcp", bad)).StatusCode);

        (await t.Admin.PutAsJsonAsync("/api/settings/mcp", Settings())).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await t.RpcAsync(token, "tools/list")).StatusCode);
        Assert.Contains("off → on", (await t.AuditAsync(AuditActions.McpSettingsChanged)).Single()["Details"]["enabled"].AsString);
    }

    [SkippableFact]
    public async Task Api_tokens_work_and_a_read_only_one_gets_only_read_tools()
    {
        await using var t = await StartAsync();

        // Without credentials the client is told where to sign in; the browser's cookie is not enough.
        foreach (var refused in new[] { await t.RpcAsync(null, "tools/list"), await t.RpcAsync("mq_pat_wrong", "tools/list"),
                     await t.Admin.SendAsync(Rpc(null, "tools/list", null)) })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Contains("resource_metadata=\"http://localhost/.well-known/oauth-protected-resource/mcp\"",
                refused.Headers.WwwAuthenticate.ToString());
        }

        var read = await t.TokenAsync(readOnly: true);
        var write = await t.TokenAsync(readOnly: false);
        var readTools = await t.ToolsAsync(read);
        Assert.Contains("list_exceptions", readTools);
        Assert.DoesNotContain("update_issue", readTools);
        Assert.DoesNotContain("get_alert_history", readTools);
        var all = await t.ToolsAsync(write);
        Assert.Equal(18, all.Count);

        // Every tool says what it does to the data.
        var list = await t.ResultAsync(write, "tools/list");
        foreach (var tool in list.GetProperty("tools").EnumerateArray())
        {
            var hints = tool.GetProperty("annotations");
            Assert.False(string.IsNullOrEmpty(hints.GetProperty("title").GetString()));
            Assert.True(hints.TryGetProperty("readOnlyHint", out _));
            Assert.True(hints.TryGetProperty("destructiveHint", out _));
        }

        var (error, apps) = await t.CallAsync(read, "list_apps");
        Assert.False(error);
        Assert.Contains(QueryApiFactory.TestAppId, apps);

        (error, var text) = await t.CallAsync(read, "set_log_level", new { level = "Debug" });
        Assert.True(error);
        Assert.Contains("admin role", text);

        (error, text) = await t.CallAsync(write, "set_log_level", new { level = "Debug", category = "MyApp.Orders" });
        Assert.False(error, text);
        Assert.Contains("MyApp.Orders", text);
        Assert.Contains(t.Factory.Published.Messages, m => m.Message.ToString()!.Length > 0);

        // Every call is in the audit log, the refused one too, and names the token.
        var calls = await t.AuditAsync(AuditActions.McpToolCall);
        Assert.Equal(["list_apps", "set_log_level", "set_log_level"], calls.Select(c => c["Target"].AsString).Order());
        Assert.Contains(calls, c => c["Details"]["result"] == "refused");
        Assert.All(calls, c => Assert.StartsWith("API token", c["Details"]["via"].AsString));

        // A token used here is a connection, and revoking it there ends it.
        var connections = (await t.Admin.GetFromJsonAsync<List<McpConnectionView>>("/api/settings/mcp/connections", Json))!;
        Assert.Equal(2, connections.Count);
        var row = connections.Single(c => c.ReadOnly);
        Assert.Equal(("token", "operator@test.local"), (row.Kind, row.Email));
        Assert.NotNull(row.LastUsedAt);
        Assert.Equal(HttpStatusCode.NoContent,
            (await t.Admin.DeleteAsync($"/api/settings/mcp/connections/token/{row.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await t.RpcAsync(read, "tools/list")).StatusCode);
    }

    [SkippableFact]
    public async Task Every_read_tool_answers_on_an_app_without_data()
    {
        await using var t = await StartAsync();
        var token = await t.TokenAsync(readOnly: false);
        foreach (var (tool, args) in new (string, object?)[]
                 {
                     ("list_apps", null), ("get_app_overview", null), ("list_exceptions", null), ("search_logs", null),
                     ("list_requests", null), ("list_endpoints", null), ("get_metrics", null),
                     ("get_health", null), ("list_uptime_checks", null), ("list_slos", null), ("get_alert_history", null)
                 })
        {
            var (error, text) = await t.CallAsync(token, tool, args);
            Assert.False(error, $"{tool}: {text}");
            // Steps without data are left out, so an app that sent nothing has no points.
            if (tool == "get_metrics") Assert.DoesNotContain("\"t\":", text);
        }

        // What does not exist is said plainly, not as a server error.
        foreach (var (tool, args) in new (string, object)[]
                 {
                     ("get_exception_group", new { groupId = "none" }),
                     ("get_request", new { traceId = "0123456789abcdef0123456789abcdef" }),
                     ("get_trace", new { traceId = "0123456789abcdef0123456789abcdef" }),
                     ("list_requests", new { app = "Nope" }),
                     ("search_events", new { app = "Nope", query = "timeout" })
                 })
        {
            var (error, text) = await t.CallAsync(token, tool, args);
            Assert.True(error, $"{tool}: {text}");
            Assert.DoesNotContain("could not answer", text);
        }

        // A missing parameter is named, and a search without Elasticsearch says it is an outage.
        Assert.Contains("query", (await t.CallAsync(token, "search_events")).Text);
        var (failed, reason) = await t.CallAsync(token, "search_events", new { query = "timeout" });
        Assert.True(failed);
        Assert.Contains("storage is not available", reason);
    }

    [SkippableFact]
    public async Task Settings_limit_tools_apps_and_calls()
    {
        await using var t = await StartAsync();
        await t.RegisterAppAsync(OtherApp, "Secret App");
        var token = await t.TokenAsync(readOnly: false);
        (await t.Admin.PutAsJsonAsync("/api/settings/mcp", Settings(callsPerMinute: 4, disabledTools: ["search_logs"],
            appIds: [QueryApiFactory.TestAppId, "deleted-app"]))).EnsureSuccessStatusCode();

        Assert.DoesNotContain("search_logs", await t.ToolsAsync(token));
        Assert.Contains("turned off", (await t.CallAsync(token, "search_logs")).Text);
        var (_, apps) = await t.CallAsync(token, "list_apps");
        Assert.DoesNotContain("Secret App", apps);
        Assert.True((await t.CallAsync(token, "get_health", new { app = OtherApp })).Error);
        Assert.False((await t.CallAsync(token, "get_health")).Error); // The one open app is the default.
        Assert.False((await t.CallAsync(token, "list_apps")).Error);
        var (limited, why) = await t.CallAsync(token, "list_apps");
        Assert.True(limited);
        Assert.Contains("Too many calls", why);
    }

    [SkippableFact]
    public async Task Other_websites_cannot_call_the_endpoint()
    {
        await using var t = await StartAsync();
        var token = await t.TokenAsync(readOnly: true);
        foreach (var (origin, expected) in new[]
                 {
                     ("https://evil.test", HttpStatusCode.Forbidden), ("null", HttpStatusCode.Forbidden),
                     ("http://claude.ai", HttpStatusCode.Forbidden), ("https://claude.ai", HttpStatusCode.OK),
                     ("https://chatgpt.com", HttpStatusCode.OK), ("http://localhost:6274", HttpStatusCode.OK)
                 })
            Assert.Equal(expected, (await t.RpcAsync(token, "tools/list", origin: origin)).StatusCode);
    }

    [SkippableFact]
    public async Task OAuth_connects_an_assistant_that_registers_itself()
    {
        await using var t = await StartAsync();
        var meta = await t.Anonymous.GetFromJsonAsync<JsonElement>("/.well-known/oauth-authorization-server");
        Assert.Equal("http://localhost", meta.GetProperty("issuer").GetString());
        Assert.Equal("S256", meta.GetProperty("code_challenge_methods_supported")[0].GetString());
        var resource = await t.Anonymous.GetFromJsonAsync<JsonElement>("/.well-known/oauth-protected-resource/mcp");
        Assert.Equal("http://localhost/mcp", resource.GetProperty("resource").GetString());

        foreach (var bad in new[] { "http://evil.test/cb", "javascript:alert(1)", "https://a.test/cb#x", "data:text/html,x" })
            Assert.Equal(HttpStatusCode.BadRequest, (await t.RegisterClientAsync(bad)).StatusCode);
        var clientId = await t.ClientIdAsync(Callback);

        // The browser goes to the consent page with the query as it came.
        var query = Authorize(clientId, Callback);
        var start = await t.Anonymous.GetAsync("/oauth/authorize?" + query);
        Assert.Equal("/connect/authorize?" + query, start.Headers.Location!.ToString());

        // Only a signed-in browser may look or approve; an API token may not.
        Assert.Equal(HttpStatusCode.Unauthorized, (await t.Anonymous.GetAsync("/api/oauth/consent?" + query)).StatusCode);
        var byToken = new HttpRequestMessage(HttpMethod.Get, "/api/oauth/consent?" + query);
        byToken.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await t.TokenAsync(readOnly: false));
        Assert.Equal(HttpStatusCode.Forbidden, (await t.Anonymous.SendAsync(byToken)).StatusCode);

        var view = (await t.Admin.GetFromJsonAsync<McpConsentView>("/api/oauth/consent?" + query, Json))!;
        Assert.Equal(new McpConsentView("Test Assistant", null, "claude.ai", true, null), view);

        // An address it did not register is never redirected to.
        Assert.Equal(HttpStatusCode.BadRequest, (await t.Admin.GetAsync(
            "/api/oauth/consent?" + Authorize(clientId, "https://evil.test/cb"))).StatusCode);

        // Declined, no PKCE, another server's resource: back to the assistant with the error.
        Assert.Equal("access_denied", (await t.ConsentAsync(clientId, approve: false))["error"]);
        Assert.Equal("invalid_request", (await t.ConsentAsync(clientId, method: "plain"))["error"]);
        Assert.Equal("invalid_target", (await t.ConsentAsync(clientId, resource: "https://other.test/mcp"))["error"]);

        var answer = await t.ConsentAsync(clientId);
        Assert.Equal(("st&te", "http://localhost"), (answer["state"].ToString(), answer["iss"].ToString()));

        // A wrong verifier does not get tokens.
        Assert.Equal("invalid_grant", (await t.TokenErrorAsync(Redeem(clientId, answer["code"]!, verifier: "x" + Verifier))));

        var code = (await t.ConsentAsync(clientId))["code"].ToString();
        var tokens = await t.TokensAsync(Redeem(clientId, code));
        var access = tokens.GetProperty("access_token").GetString()!;
        Assert.Equal("metriquee:read", tokens.GetProperty("scope").GetString());
        Assert.DoesNotContain("update_issue", await t.ToolsAsync(access));
        Assert.False((await t.CallAsync(access, "list_apps")).Error);
        Assert.Equal("AI assistant \"Test Assistant\"",
            (await t.AuditAsync(AuditActions.McpToolCall)).Single()["Details"]["via"].AsString);

        // It is good for MCP alone.
        var api = new HttpRequestMessage(HttpMethod.Get, "/api/apps");
        api.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        Assert.Equal(HttpStatusCode.Unauthorized, (await t.Anonymous.SendAsync(api)).StatusCode);

        // Rotation: the new pair works.
        var refreshed = await t.TokensAsync(Refresh(clientId, tokens.GetProperty("refresh_token").GetString()!));
        var newAccess = refreshed.GetProperty("access_token").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await t.RpcAsync(newAccess, "tools/list")).StatusCode);

        // Using the code again ends the whole connection.
        Assert.Equal("invalid_grant", await t.TokenErrorAsync(Redeem(clientId, code)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await t.RpcAsync(newAccess, "tools/list")).StatusCode);
    }

    [SkippableFact]
    public async Task A_connection_never_exceeds_its_owner_and_ends_when_revoked()
    {
        await using var t = await StartAsync();
        var clientId = await t.ClientIdAsync(Callback);

        async Task<(string Access, string Scope)> Connect(HttpClient browser, bool readOnly)
        {
            var code = (await t.ConsentAsync(clientId, readOnly: readOnly, browser: browser))["code"].ToString();
            var tokens = await t.TokensAsync(Redeem(clientId, code));
            return (tokens.GetProperty("access_token").GetString()!, tokens.GetProperty("scope").GetString()!);
        }

        var (admin, scope) = await Connect(t.Admin, readOnly: false);
        Assert.Equal("metriquee:read metriquee:write", scope);
        Assert.Contains("update_issue", await t.ToolsAsync(admin));

        // A viewer who asks for write gets read.
        var viewerBrowser = await t.JoinAsync("viewer@test.local", "viewer");
        var (viewer, viewerScope) = await Connect(viewerBrowser, readOnly: false);
        Assert.Equal("metriquee:read", viewerScope);
        Assert.DoesNotContain("update_issue", await t.ToolsAsync(viewer));

        // People see and revoke their own connections; a superadmin sees all.
        var own = (await viewerBrowser.GetFromJsonAsync<List<McpConnectionView>>("/api/mcp/connections", Json))!;
        Assert.Equal(("Test Assistant", "claude.ai"), (own.Single().Name, own.Single().RedirectHost));
        var all = (await t.Admin.GetFromJsonAsync<List<McpConnectionView>>("/api/settings/mcp/connections", Json))!;
        Assert.Equal(2, all.Count);
        var adminId = all.Single(c => c.Email == "operator@test.local").Id;
        Assert.Equal(HttpStatusCode.NotFound, (await viewerBrowser.DeleteAsync($"/api/mcp/connections/{adminId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await viewerBrowser.DeleteAsync($"/api/mcp/connections/{own.Single().Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await t.RpcAsync(viewer, "tools/list")).StatusCode);

        // The assistant itself may end it, and turning MCP off ends everything at once.
        var (second, _) = await Connect(viewerBrowser, readOnly: true);
        (await t.FormAsync("/oauth/revoke", new() { ["token"] = second })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await t.RpcAsync(second, "tools/list")).StatusCode);
        (await t.Admin.PutAsJsonAsync("/api/settings/mcp", Settings(enabled: false))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await t.RpcAsync(admin, "tools/list")).StatusCode);
    }

    [SkippableFact]
    public async Task A_client_known_by_its_metadata_url_connects_without_registering()
    {
        const string url = "https://assistant.test/oauth/client.json";
        var documents = new Dictionary<string, string>
        {
            [url] = $$"""{"client_id":"{{url}}","client_name":"Meta Client","redirect_uris":["http://localhost/callback"]}""",
            ["https://assistant.test/liar.json"] = $$"""{"client_id":"{{url}}","client_name":"Liar","redirect_uris":["https://x.test/cb"]}"""
        };
        await using var t = await StartAsync(services: s => s.AddHttpClient(McpClientResolver.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new Documents(documents)));

        // Its own machine, whatever port it listens on.
        const string callback = "http://localhost:53111/callback";
        var view = (await t.Admin.GetFromJsonAsync<McpConsentView>("/api/oauth/consent?" + Authorize(url, callback), Json))!;
        Assert.Equal(("Meta Client", "assistant.test", "this computer"), (view.ClientName, view.ClientHost, view.RedirectHost));
        var code = (await t.ConsentAsync(url, redirectUri: callback))["code"].ToString();
        var tokens = await t.TokensAsync(Redeem(url, code, callback));
        Assert.Equal(HttpStatusCode.OK, (await t.RpcAsync(tokens.GetProperty("access_token").GetString(), "tools/list")).StatusCode);

        // The document must name the URL it came from.
        Assert.Equal(HttpStatusCode.BadRequest, (await t.Admin.GetAsync(
            "/api/oauth/consent?" + Authorize("https://assistant.test/liar.json", "https://x.test/cb"))).StatusCode);
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.5", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("160.79.104.10", true)]
    [InlineData("2606:4700::1111", true)]
    public void Client_metadata_is_fetched_from_public_addresses_only(string address, bool allowed) =>
        Assert.Equal(allowed, McpClientResolver.IsPublic(IPAddress.Parse(address)));

    // ---------------- Helpers ----------------
    private static object Settings(bool enabled = true, int callsPerMinute = 60, int maxRows = 50,
        string[]? disabledTools = null, string[]? appIds = null) => new
    {
        enabled, callsPerMinute, maxRows, disabledTools = disabledTools ?? [], allApps = appIds is null, appIds
    };

    private static string Challenge => WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));

    private static string Authorize(string clientId, string redirectUri) =>
        $"response_type=code&client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}"
        + $"&code_challenge={Challenge}&code_challenge_method=S256&state=st%26te"
        + $"&resource={Uri.EscapeDataString("http://localhost/mcp")}";

    private static Dictionary<string, string> Redeem(string clientId, string code, string redirectUri = Callback,
        string verifier = Verifier) => new()
    {
        ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["code"] = code,
        ["redirect_uri"] = redirectUri, ["code_verifier"] = verifier, ["resource"] = "http://localhost/mcp"
    };

    private static Dictionary<string, string> Refresh(string clientId, string token) => new()
    {
        ["grant_type"] = "refresh_token", ["client_id"] = clientId, ["refresh_token"] = token
    };

    private static HttpRequestMessage Rpc(string? token, string method, object? parameters, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method, @params = parameters ?? new { } })
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (origin is not null) request.Headers.TryAddWithoutValidation("Origin", origin);
        return request;
    }

    private async Task<Host> StartAsync(bool enable = true, Action<IServiceCollection>? services = null)
    {
        Skip.IfNot(mongo.Available, "Docker is not available.");
        var db = "test_" + Guid.NewGuid().ToString("N");
        var host = new Host(new QueryApiFactory(mongo.ConnectionString, db, configureServices: services),
            new MongoClient(mongo.ConnectionString).GetDatabase(db));
        (await host.Admin.PostAsJsonAsync("/api/auth/register", new AuthRequest("operator@test.local", "test-password")))
            .EnsureSuccessStatusCode();
        await host.RegisterAppAsync(QueryApiFactory.TestAppId, "Test App");
        if (enable) (await host.Admin.PutAsJsonAsync("/api/settings/mcp", Settings())).EnsureSuccessStatusCode();
        return host;
    }

    private sealed class Host(QueryApiFactory factory, IMongoDatabase db) : IAsyncDisposable
    {
        public QueryApiFactory Factory => factory;
        public HttpClient Admin { get; } = Browser(factory);
        public HttpClient Anonymous { get; } = Browser(factory);

        private static HttpClient Browser(QueryApiFactory factory) =>
            factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        public async Task RegisterAppAsync(string id, string name)
        {
            await db.GetCollection<RegisteredAppDocument>("app_registry").InsertOneAsync(
                new RegisteredAppDocument { AppId = id, Name = name, Env = "test", CreatedAt = DateTime.UtcNow });
            await factory.Services.GetRequiredService<RegisteredAppStore>().RefreshAsync(CancellationToken.None);
        }

        public async Task<HttpClient> JoinAsync(string email, string role)
        {
            var invite = await (await Admin.PostAsJsonAsync("/api/users/invites", new { email, role }))
                .Content.ReadFromJsonAsync<JsonElement>();
            var browser = Browser(factory);
            (await browser.PostAsJsonAsync($"/api/auth/invites/{invite.GetProperty("token").GetString()}/accept",
                new { password = "test-password" }))
                .EnsureSuccessStatusCode();
            return browser;
        }

        public async Task<string> TokenAsync(bool readOnly)
        {
            var response = await Admin.PostAsJsonAsync("/api/auth/tokens", new { name = "t" + readOnly, readOnly });
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        }

        public Task<HttpResponseMessage> RpcAsync(string? token, string method, object? parameters = null,
            string? origin = null) => Anonymous.SendAsync(Rpc(token, method, parameters, origin));

        public async Task<JsonElement> ResultAsync(string token, string method, object? parameters = null)
        {
            var response = await RpcAsync(token, method, parameters);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {body}");
            // One answer, as plain JSON or as a single server-sent event.
            var line = body.Split('\n').FirstOrDefault(l => l.StartsWith("data:"))?[5..] ?? body;
            return JsonDocument.Parse(line).RootElement.GetProperty("result");
        }

        public async Task<List<string>> ToolsAsync(string token) =>
            (await ResultAsync(token, "tools/list")).GetProperty("tools").EnumerateArray()
            .Select(x => x.GetProperty("name").GetString()!).ToList();

        public async Task<(bool Error, string Text)> CallAsync(string token, string tool, object? arguments = null)
        {
            var result = await ResultAsync(token, "tools/call", new { name = tool, arguments = arguments ?? new { } });
            return (result.TryGetProperty("isError", out var error) && error.GetBoolean(),
                result.GetProperty("content")[0].GetProperty("text").GetString()!);
        }

        public Task<HttpResponseMessage> RegisterClientAsync(string redirectUri) => Anonymous.PostAsJsonAsync(
            "/oauth/register", new { client_name = "Test Assistant", redirect_uris = new[] { redirectUri } });

        public async Task<string> ClientIdAsync(string redirectUri)
        {
            var response = await RegisterClientAsync(redirectUri);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("client_id").GetString()!;
        }

        public async Task<Dictionary<string, Microsoft.Extensions.Primitives.StringValues>> ConsentAsync(string clientId,
            bool approve = true, bool readOnly = true, string method = "S256", string resource = "http://localhost/mcp",
            string redirectUri = Callback, HttpClient? browser = null)
        {
            var response = await (browser ?? Admin).PostAsJsonAsync("/api/oauth/consent", new
            {
                approve, readOnly, clientId, redirectUri, responseType = "code", codeChallenge = Challenge,
                codeChallengeMethod = method, state = "st&te", resource
            });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var url = (await response.Content.ReadFromJsonAsync<McpConsentResult>(Json))!.RedirectUrl;
            Assert.StartsWith(redirectUri + "?", url);
            return QueryHelpers.ParseQuery(new Uri(url).Query);
        }

        public Task<HttpResponseMessage> FormAsync(string path, Dictionary<string, string> form) =>
            Anonymous.PostAsync(path, new FormUrlEncodedContent(form));

        public async Task<JsonElement> TokensAsync(Dictionary<string, string> form)
        {
            var response = await FormAsync("/oauth/token", form);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            Assert.True(response.Headers.CacheControl!.NoStore);
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        public async Task<string?> TokenErrorAsync(Dictionary<string, string> form)
        {
            var response = await FormAsync("/oauth/token", form);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString();
        }

        public Task<List<BsonDocument>> AuditAsync(string action) =>
            db.GetCollection<BsonDocument>(AuditLog.CollectionName).Find(new BsonDocument("Action", action)).ToListAsync();

        public ValueTask DisposeAsync() => factory.DisposeAsync();
    }

    private sealed class Documents(Dictionary<string, string> byUrl) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(byUrl.TryGetValue(request.RequestUri!.ToString(), out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent(body, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
