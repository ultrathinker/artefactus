using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Artefactus.Core;
using Artefactus.Core.Storage;

namespace Artefactus.Server.Tests;

internal static class TestLogSetup
{
    [ModuleInitializer]
    internal static void Initialize() =>
        Log.Initialize(Path.Combine(Path.GetTempPath(), "artefactus-tests", "logs"));
}

internal sealed class ManualClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);
}

internal sealed class MemorySettings(ArtefactusSettings initial) : ISettingsStore
{
    public ArtefactusSettings Current { get; private set; } = initial;

    public event EventHandler<ArtefactusSettings>? Changed;

    public void Update(Func<ArtefactusSettings, ArtefactusSettings> change)
    {
        Current = change(Current);
        Changed?.Invoke(this, Current);
    }
}

internal sealed class FixedToken : ILanTokenStore
{
    public const string Value = "test-token-0123456789abcdefghijklmnopqrstuvw";

    public string GetOrCreate() => Value;

    public string Regenerate() => Value;
}

/// <summary>
/// A real store, style registry and server on a temporary root. Ports are chosen by the system; the MCP server listens on
/// loopback even with AllowLan on, and the header X-Test-Remote pretends a request came from that network address.
/// </summary>
internal sealed class ServerHarness : IAsyncDisposable
{
    public const string RemoteHeader = "X-Test-Remote";

    ServerHarness(string root, ArtefactusPaths paths, ArtifactStore store, StyleRegistry styles, MemorySettings settings, ArtefactusServer server,
        ManualClock clock)
    {
        Root = root;
        Paths = paths;
        Store = store;
        Styles = styles;
        Settings = settings;
        Server = server;
        Clock = clock;
        Http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
    }

    public string Root { get; }
    public ArtefactusPaths Paths { get; }
    public ArtifactStore Store { get; }
    public StyleRegistry Styles { get; }
    public MemorySettings Settings { get; }
    public ArtefactusServer Server { get; }
    public ManualClock Clock { get; }
    public HttpClient Http { get; }
    int _rpcId;

    public static async Task<ServerHarness> StartAsync(bool allowLan = false, Action<string>? makeStyles = null, bool start = true)
    {
        var root = Path.Combine(Path.GetTempPath(), "artefactus-tests", "srv-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(root);
        var paths = new ArtefactusPaths(Path.Combine(root, "data"));
        var settings = new MemorySettings(new ArtefactusSettings { AllowLan = allowLan, McpPort = 0, ContentPort = 0 });
        var clock = new ManualClock();
        var store = await ArtifactStore.OpenAsync(paths, settings, clock,
            new StoreOptions { WatchWorkingFolders = false, BackgroundRetention = false }, CancellationToken.None);
        var stylesRoot = Path.Combine(root, "styles");
        (makeStyles ?? DefaultStyles)(stylesRoot);
        var styles = new StyleRegistry(stylesRoot, settings);
        var server = new ArtefactusServer(store, styles, settings, new FixedToken())
        {
            LanBindAddressOverride = IPAddress.Loopback,
            RemoteAddressOverride = context =>
                context.Request.Headers.TryGetValue(RemoteHeader, out var value) && IPAddress.TryParse(value.ToString(), out var address)
                    ? address
                    : null,
        };
        var harness = new ServerHarness(root, paths, store, styles, settings, server, clock);
        if (start) await server.StartAsync();
        return harness;
    }

    public static void DefaultStyles(string stylesRoot)
    {
        var pack = Path.Combine(stylesRoot, "artefactus");
        Directory.CreateDirectory(Path.Combine(pack, "templates"));
        Directory.CreateDirectory(Path.Combine(pack, "kit"));
        File.WriteAllText(Path.Combine(pack, "pack.json"), """
            { "id": "artefactus", "name": "Artefactus", "description": "The house style.", "license": "MIT",
              "templates": [ { "name": "report", "title": "Report", "file": "report.html" } ] }
            """);
        File.WriteAllText(Path.Combine(pack, "GUIDE.md"), "Use cards and KPI tiles.");
        File.WriteAllText(Path.Combine(pack, "templates", "report.html"), "<!doctype html><title>Report template</title><p>tpl</p>");
        File.WriteAllText(Path.Combine(pack, "kit", "artefactus.css"), "body{color:red}");

        var other = Path.Combine(stylesRoot, "html-reports");
        Directory.CreateDirectory(Path.Combine(other, "templates"));
        File.WriteAllText(Path.Combine(other, "pack.json"), """{ "name": "HTML reports", "description": "Dark reports." }""");
        File.WriteAllText(Path.Combine(other, "templates", "dark.html"), "<!doctype html><title>Dark</title>");
    }

    public string McpUrl => Server.McpLocalUrl;

    // ---------------------------------------------------------------- MCP calls

    public async Task<HttpResponseMessage> PostRawAsync(string body, Action<HttpRequestMessage>? adjust = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, McpUrl) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        adjust?.Invoke(request);
        return await Http.SendAsync(request);
    }

    public async Task<JsonObject> RpcAsync(string method, JsonObject? parameters = null, Action<HttpRequestMessage>? adjust = null)
    {
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref _rpcId), ["method"] = method };
        if (parameters is not null) message["params"] = parameters;
        using var response = await PostRawAsync(message.ToJsonString(), adjust);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"HTTP {(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!.AsObject();
    }

    /// <summary>Calls a tool and returns its result object (content, structuredContent, isError).</summary>
    public async Task<JsonObject> CallAsync(string tool, JsonObject? arguments = null, Action<HttpRequestMessage>? adjust = null)
    {
        var reply = await RpcAsync("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments ?? new JsonObject() }, adjust);
        Assert.True(reply["error"] is null, "RPC error: " + reply["error"]?.ToJsonString());
        return reply["result"]!.AsObject();
    }

    /// <summary>Calls a tool that must succeed and returns its structured content.</summary>
    public async Task<JsonObject> OkAsync(string tool, JsonObject? arguments = null, Action<HttpRequestMessage>? adjust = null)
    {
        var result = await CallAsync(tool, arguments, adjust);
        Assert.False(result["isError"]!.GetValue<bool>(), "Tool error: " + TextOf(result));
        return result["structuredContent"]!.AsObject();
    }

    /// <summary>Calls a tool that must fail and returns the structured error.</summary>
    public async Task<JsonObject> ErrorAsync(string tool, JsonObject? arguments = null, Action<HttpRequestMessage>? adjust = null)
    {
        var result = await CallAsync(tool, arguments, adjust);
        Assert.True(result["isError"]!.GetValue<bool>(), "Expected a tool error: " + TextOf(result));
        return result["structuredContent"]!.AsObject();
    }

    public static string TextOf(JsonObject result) => result["content"]![0]!["text"]!.GetValue<string>();

    public static Action<HttpRequestMessage> FromNetwork(string? token, string address = "192.168.1.50") => request =>
    {
        request.Headers.Add(RemoteHeader, address);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    };

    // ---------------------------------------------------------------- content calls

    public async Task<HttpResponseMessage> GetContentAsync(string host, string path, HttpMethod? method = null)
    {
        var request = new HttpRequestMessage(method ?? HttpMethod.Get, $"http://127.0.0.1:{Server.ContentPort}{path}");
        request.Headers.Host = host;
        return await Http.SendAsync(request);
    }

    public string HostOf(string id, int? version = null) =>
        (version is { } v ? $"{id.ToLowerInvariant()}-v{v}" : id.ToLowerInvariant()) + ".localhost:" + Server.ContentPort;

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await Server.DisposeAsync();
        Store.Dispose();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(100 * (attempt + 1));
            }
        }
    }
}

internal static class Json
{
    public static JsonObject Args(params (string Name, JsonNode? Value)[] values)
    {
        var result = new JsonObject();
        foreach (var (name, value) in values) result[name] = value;
        return result;
    }

    public static JsonArray Strings(params string[] values) => new(values.Select(v => (JsonNode?)v).ToArray());

    /// <summary>A text for the card that passes its rules: two sentences, between 90 and 160 characters.</summary>
    public const string Description = "A page made by a test agent for the gallery. It shows one table and one chart with sample data.";

    /// <summary>The arguments of a new artifact: what is given, plus the two texts of the card that every new one needs.</summary>
    public static JsonObject New(params (string Name, JsonNode? Value)[] values)
    {
        var result = Args(values);
        if (!result.ContainsKey("headline")) result["headline"] = "Report";
        if (!result.ContainsKey("description")) result["description"] = Description;
        return result;
    }
}
