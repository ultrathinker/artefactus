using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Artefactus.Core;

namespace Artefactus.Server.Tests;

public class McpProtocolTests
{
    [Fact]
    public async Task Initialize_announces_tools_and_instructions()
    {
        await using var h = await ServerHarness.StartAsync();
        var reply = await h.RpcAsync("initialize", new JsonObject { ["protocolVersion"] = "2025-06-18" });
        var result = reply["result"]!;
        Assert.Equal("2025-06-18", result["protocolVersion"]!.GetValue<string>());
        Assert.Equal("artefactus", result["serverInfo"]!["name"]!.GetValue<string>());
        Assert.Contains("get_style_guide", result["instructions"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.NotNull(result["capabilities"]!["tools"]);

        var unknown = await h.RpcAsync("initialize", new JsonObject { ["protocolVersion"] = "1999-01-01" });
        Assert.Equal("2025-11-25", unknown["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.NotNull((await h.RpcAsync("ping"))["result"]);
    }

    [Fact]
    public async Task Tools_list_has_eleven_tools_with_schemas_and_annotations()
    {
        await using var h = await ServerHarness.StartAsync();
        var tools = (await h.RpcAsync("tools/list"))["result"]!["tools"]!.AsArray();
        var names = tools.Select(t => t!["name"]!.GetValue<string>()).ToList();
        Assert.Equal(
            ["get_style_guide", "get_template", "create_artifact", "publish_artifact", "edit_artifact", "update_artifact", "get_artifact",
                "list_artifacts", "list_facets", "import_path", "show_artifact"],
            names);
        foreach (var tool in tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(tool!["description"]!.GetValue<string>()));
            Assert.Equal("object", tool["inputSchema"]!["type"]!.GetValue<string>());
            Assert.False(tool["inputSchema"]!["additionalProperties"]!.GetValue<bool>());
            Assert.NotNull(tool["annotations"]!["readOnlyHint"]);
        }

        var create = tools.Single(t => t!["name"]!.GetValue<string>() == "create_artifact")!;
        Assert.Equal(200, create["inputSchema"]!["properties"]!["title"]!["maxLength"]!.GetValue<int>());
        // The texts of the card: required, with the limits of what a card shows.
        Assert.Equal(["title", "headline", "description"], create["inputSchema"]!["required"]!.AsArray().Select(r => r!.GetValue<string>()));
        var headline = create["inputSchema"]!["properties"]!["headline"]!;
        Assert.Equal((2, 16), (headline["minLength"]!.GetValue<int>(), headline["maxLength"]!.GetValue<int>()));
        var description = create["inputSchema"]!["properties"]!["description"]!;
        Assert.Equal((90, 160), (description["minLength"]!.GetValue<int>(), description["maxLength"]!.GetValue<int>()));
        Assert.Contains("2 or 3 short sentences", description["description"]!.GetValue<string>(), StringComparison.Ordinal);
        var import = tools.Single(t => t!["name"]!.GetValue<string>() == "import_path")!;
        Assert.Equal(["path", "headline", "description"], import["inputSchema"]!["required"]!.AsArray().Select(r => r!.GetValue<string>()));
        var update = tools.Single(t => t!["name"]!.GetValue<string>() == "update_artifact")!;
        Assert.NotNull(update["inputSchema"]!["properties"]!["headline"]);
        Assert.Equal(["id"], update["inputSchema"]!["required"]!.AsArray().Select(r => r!.GetValue<string>()));
        Assert.Equal(500, tools.Single(t => t!["name"]!.GetValue<string>() == "publish_artifact")!["inputSchema"]!["properties"]!["note"]!["maxLength"]!.GetValue<int>());
        Assert.True(tools.Single(t => t!["name"]!.GetValue<string>() == "list_artifacts")!["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        Assert.False(create["annotations"]!["readOnlyHint"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Protocol_mistakes_get_clear_answers()
    {
        await using var h = await ServerHarness.StartAsync();

        using (var batch = await h.PostRawAsync("""[{"jsonrpc":"2.0","id":1,"method":"ping"}]"""))
        {
            Assert.Equal(HttpStatusCode.BadRequest, batch.StatusCode);
            Assert.Contains("Batch", await batch.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        using (var broken = await h.PostRawAsync("{ not json"))
            Assert.Equal(HttpStatusCode.BadRequest, broken.StatusCode);

        using (var notification = await h.PostRawAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""))
            Assert.Equal(HttpStatusCode.Accepted, notification.StatusCode);

        using (var version = await h.PostRawAsync("""{"jsonrpc":"2.0","id":1,"method":"ping"}""",
                   r => r.Headers.Add("MCP-Protocol-Version", "1999-01-01")))
            Assert.Equal(HttpStatusCode.BadRequest, version.StatusCode);

        var unknownMethod = await h.RpcAsync("resources/list");
        Assert.Equal(-32601, unknownMethod["error"]!["code"]!.GetValue<int>());

        var unknownTool = await h.RpcAsync("tools/call", new JsonObject { ["name"] = "delete_everything" });
        Assert.Equal(-32602, unknownTool["error"]!["code"]!.GetValue<int>());

        using var get = await h.Http.GetAsync(h.McpUrl);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, get.StatusCode);

        using var other = await h.Http.GetAsync(h.McpUrl.Replace("/mcp", "/other", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }

    [Fact]
    public async Task Requests_from_web_pages_are_refused()
    {
        await using var h = await ServerHarness.StartAsync();
        using var response = await h.PostRawAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""",
            r => r.Headers.Add("Origin", "http://01jabcdefghjkmnpqrstvwxyz0.localhost:39301"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("evil.example.com")]
    [InlineData("localhost.")]
    [InlineData("[::1]")]
    [InlineData("127.0.0.2")]
    public async Task Loopback_callers_must_name_the_loopback_host(string host)
    {
        await using var h = await ServerHarness.StartAsync();
        using var response = await h.PostRawAsync("""{"jsonrpc":"2.0","id":1,"method":"ping"}""",
            r => r.Headers.Host = host + ":" + h.Server.McpPort);
        Assert.Equal(HttpStatusCode.MisdirectedRequest, response.StatusCode);

        using var wrongPort = await h.PostRawAsync("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", r => r.Headers.Host = "localhost:1");
        Assert.Equal(HttpStatusCode.MisdirectedRequest, wrongPort.StatusCode);

        using var fine = await h.PostRawAsync("""{"jsonrpc":"2.0","id":1,"method":"ping"}""",
            r => r.Headers.Host = "localhost:" + h.Server.McpPort);
        Assert.Equal(HttpStatusCode.OK, fine.StatusCode);
    }

    [Fact]
    public async Task Network_callers_need_the_token()
    {
        await using var h = await ServerHarness.StartAsync(allowLan: true);
        using (var none = await h.PostRawAsync("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", ServerHarness.FromNetwork(null)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
            Assert.Contains("Bearer", none.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        }

        using (var wrong = await h.PostRawAsync("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", ServerHarness.FromNetwork("wrong")))
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        using (var almost = await h.PostRawAsync("""{"jsonrpc":"2.0","id":1,"method":"ping"}""",
                   ServerHarness.FromNetwork(FixedToken.Value[..^1] + "x")))
            Assert.Equal(HttpStatusCode.Unauthorized, almost.StatusCode);

        // The network may use any Host name; the token is what matters.
        var ok = await h.RpcAsync("ping", adjust: r =>
        {
            ServerHarness.FromNetwork(FixedToken.Value)(r);
            r.Headers.Host = "pc.lan:" + h.Server.McpPort;
        });
        Assert.NotNull(ok["result"]);

        Assert.All(h.Server.McpLanUrls, url => Assert.EndsWith(":" + h.Server.McpPort + "/mcp", url, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_lan_self_test_reports_per_address()
    {
        await using var h = await ServerHarness.StartAsync(allowLan: true);
        h.Server.LanAddressesOverride = () => ["127.0.0.1", "127.0.0.2"];
        var results = await h.Server.TestLanAsync();
        Assert.Equal(2, results.Count);
        Assert.True(results[0].Ok, results[0].Message);
        Assert.False(results[1].Ok);

        await using var off = await ServerHarness.StartAsync(allowLan: false);
        var refused = Assert.Single(await off.Server.TestLanAsync());
        Assert.False(refused.Ok);

        Assert.Equal("netsh advfirewall firewall add rule name=\"Artefactus MCP\" dir=in action=allow protocol=TCP localport=39300 profile=private",
            ArtefactusServer.FirewallCommand(39300));
    }

    [Fact]
    public async Task Without_lan_network_callers_are_refused_even_with_the_token()
    {
        await using var h = await ServerHarness.StartAsync(allowLan: false);
        using var response = await h.PostRawAsync("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", ServerHarness.FromNetwork(FixedToken.Value));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(h.Server.McpLanUrls);
    }

    [Fact]
    public async Task A_busy_port_is_reported_not_thrown_and_restart_recovers()
    {
        using var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        var busy = ((IPEndPoint)blocker.LocalEndpoint).Port;

        await using var h = await ServerHarness.StartAsync(start: false);
        h.Settings.Update(s => s with { McpPort = busy });
        var changes = 0;
        h.Server.StatusChanged += (_, _) => Interlocked.Increment(ref changes);

        await h.Server.StartAsync();
        Assert.False(h.Server.IsRunning);
        Assert.Contains(busy.ToString(System.Globalization.CultureInfo.InvariantCulture), h.Server.LastError, StringComparison.Ordinal);
        Assert.Equal(1, changes);

        h.Settings.Update(s => s with { McpPort = 0 });
        await h.Server.RestartAsync();
        Assert.True(h.Server.IsRunning);
        Assert.Null(h.Server.LastError);
        Assert.NotEqual(0, h.Server.McpPort);
        Assert.Equal(2, changes);
        Assert.NotNull((await h.RpcAsync("ping"))["result"]);
        blocker.Stop();
    }

    [Fact]
    public async Task The_author_comes_from_the_argument_then_the_gateway_then_the_user_agent()
    {
        await using var h = await ServerHarness.StartAsync();
        var explicitAuthor = await h.OkAsync("create_artifact", Json.New(("title", "a"), ("author", "Codex")),
            r => r.Headers.Add("X-Patchbay-Client", "Claude Code - Personal/helper"));
        var gateway = await h.OkAsync("create_artifact", Json.New(("title", "b")),
            r => r.Headers.Add("X-Patchbay-Client", "Claude Code - Personal/helper"));
        var agent = await h.OkAsync("create_artifact", Json.New(("title", "c")), r => r.Headers.UserAgent.ParseAdd("curl/8.4.0"));
        var nobody = await h.OkAsync("create_artifact", Json.New(("title", "d")));

        Assert.Equal("Codex", await AuthorOf(explicitAuthor));
        Assert.Equal("Claude Code - Personal", await AuthorOf(gateway));
        Assert.Equal("curl", await AuthorOf(agent));
        Assert.Equal("unknown", await AuthorOf(nobody));

        async Task<string?> AuthorOf(JsonObject created) =>
            (await h.Store.GetAsync(created["id"]!.GetValue<string>()))!.Summary.Author;
    }
}
