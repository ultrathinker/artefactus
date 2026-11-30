using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Artefactus.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Artefactus.Server;

/// <summary>
/// Hosts the two HTTP servers: the MCP endpoint (http://&lt;host&gt;:McpPort/mcp; all interfaces with a bearer token for
/// non-loopback callers when AllowLan is on, loopback only otherwise) and the loopback content server that serves
/// artifacts to the viewer on per-artifact origins (http://&lt;id&gt;.localhost:ContentPort/).
/// </summary>
public sealed class ArtefactusServer : IAsyncDisposable
{
    /// <summary>The largest MCP request: a 50 MB artifact in base64 plus the JSON around it.</summary>
    public const long McpBodyLimit = 80L * 1024 * 1024;

    readonly IArtifactStore _store;
    readonly IStyleRegistry _styles;
    readonly ISettingsStore _settings;
    readonly ILanTokenStore _token;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly object _statusGate = new();
    CancellationTokenSource _shutdown = new();
    WebApplication? _mcp;
    WebApplication? _content;
    int _mcpPort;
    int _contentPort;
    bool _lanActive;
    string? _lastError;
    bool _disposed;

    public ArtefactusServer(IArtifactStore store, IStyleRegistry styles, ISettingsStore settings, ILanTokenStore token)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(styles);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(token);
        _store = store;
        _styles = styles;
        _settings = settings;
        _token = token;
        _mcpPort = settings.Current.McpPort;
        _contentPort = settings.Current.ContentPort;
    }

    /// <summary>Tests: listen here instead of all interfaces when AllowLan is on (so no firewall prompt appears).</summary>
    internal IPAddress? LanBindAddressOverride { get; set; }

    /// <summary>Tests: the remote address of a request, to simulate callers from the network.</summary>
    internal Func<HttpContext, IPAddress?>? RemoteAddressOverride { get; set; }

    /// <summary>Tests: the addresses <see cref="TestLanAsync"/> probes instead of the network interfaces.</summary>
    internal Func<IReadOnlyList<string>>? LanAddressesOverride { get; set; }

    /// <summary>
    /// The command the owner runs once in an administrator console so that other machines of a private network can reach
    /// the MCP port. The program never changes the firewall itself.
    /// </summary>
    public static string FirewallCommand(int port) =>
        "netsh advfirewall firewall add rule name=\"Artefactus MCP\" dir=in action=allow protocol=TCP localport=" +
        port.ToString(CultureInfo.InvariantCulture) + " profile=private";

    /// <summary>
    /// Calls ping on every LAN address of this machine with the token, as an agent on another machine would. A success
    /// proves that the server listens on the network and accepts the token; it cannot prove that the Windows firewall lets
    /// other machines in (traffic to an own address does not cross it), so the settings also show <see cref="FirewallCommand"/>.
    /// </summary>
    public async Task<IReadOnlyList<LanProbeResult>> TestLanAsync(CancellationToken ct = default)
    {
        if (!Volatile.Read(ref _lanActive))
            return [new LanProbeResult(McpLocalUrl, false, "Access from the local network is off or the server is not running.")];
        var port = McpPort.ToString(CultureInfo.InvariantCulture);
        var urls = (LanAddressesOverride?.Invoke() ?? LanAddresses().ToList()).Select(a => $"http://{a}:{port}/mcp").ToList();
        if (urls.Count == 0) return [new LanProbeResult(McpLocalUrl, false, "This machine has no network address besides loopback.")];

        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(3) })
        {
            Timeout = TimeSpan.FromSeconds(5),
        };
        var results = new List<LanProbeResult>();
        foreach (var url in urls)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}", Encoding.UTF8, "application/json"),
                };
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token.GetOrCreate());
                request.Headers.UserAgent.ParseAdd("Artefactus-LanTest/1.0");
                using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                results.Add(response.IsSuccessStatusCode && body.Contains("\"result\"", StringComparison.Ordinal)
                    ? new LanProbeResult(url, true, "The server answered on this address with the token.")
                    : new LanProbeResult(url, false, $"The server answered HTTP {(int)response.StatusCode}."));
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException or IOException)
            {
                if (ct.IsCancellationRequested) throw;
                results.Add(new LanProbeResult(url, false, "No answer: " + error.Message));
            }
        }

        return results;
    }

    /// <summary>Binds both ports. A busy port is not thrown: it is reported in <see cref="LastError"/> and <see cref="StatusChanged"/>.</summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await StartCoreAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        RaiseStatusChanged();
    }

    /// <summary>Stops and starts again with the current settings (LAN switch, ports).</summary>
    public async Task RestartAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await StopCoreAsync().ConfigureAwait(false);
            await StartCoreAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        RaiseStatusChanged();
    }

    /// <summary>Stops both servers.</summary>
    public async Task StopAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        RaiseStatusChanged();
    }

    /// <summary>http://127.0.0.1:&lt;McpPort&gt;/mcp</summary>
    public string McpLocalUrl => "http://127.0.0.1:" + Volatile.Read(ref _mcpPort).ToString(CultureInfo.InvariantCulture) + "/mcp";

    /// <summary>MCP addresses on the local network interfaces when AllowLan is on; empty otherwise.</summary>
    public IReadOnlyList<string> McpLanUrls
    {
        get
        {
            if (!Volatile.Read(ref _lanActive) || _mcp is null) return [];
            var port = Volatile.Read(ref _mcpPort).ToString(CultureInfo.InvariantCulture);
            return LanAddresses().Select(a => $"http://{a}:{port}/mcp").ToList();
        }
    }

    public int ContentPort => Volatile.Read(ref _contentPort);

    /// <summary>The desktop window, once it is up: show_artifact brings it forward. Null for a server without a window.</summary>
    public IArtifactPresenter? Presenter { get; set; }

    /// <summary>The port the MCP server listens on (the one the system chose when the settings say 0).</summary>
    public int McpPort => Volatile.Read(ref _mcpPort);

    public bool IsRunning
    {
        get
        {
            lock (_statusGate) return _mcp is not null && _content is not null;
        }
    }

    /// <summary>The last start problem (for example a busy port), or null.</summary>
    public string? LastError
    {
        get
        {
            lock (_statusGate) return _lastError;
        }
    }

    public event EventHandler? StatusChanged;

    async Task StartCoreAsync(CancellationToken ct)
    {
        if (_mcp is not null || _content is not null) return;
        var settings = _settings.Current;
        _shutdown.Dispose();
        _shutdown = new CancellationTokenSource();
        var errors = new List<string>();

        var lan = settings.AllowLan;
        var mcpAddress = lan ? LanBindAddressOverride ?? IPAddress.Any : IPAddress.Loopback;
        var (mcp, mcpPort, mcpError) = await TryStartAsync([mcpAddress], settings.McpPort, McpBodyLimit, ConfigureMcp, ct).ConfigureAwait(false);
        if (mcpError is not null) errors.Add("MCP server: " + mcpError);

        // Chromium resolves *.localhost to both loopback addresses; with a fixed port the content server answers on both.
        var contentAddresses = settings.ContentPort != 0 && Socket.OSSupportsIPv6
            ? new[] { IPAddress.Loopback, IPAddress.IPv6Loopback }
            : new[] { IPAddress.Loopback };
        var (content, contentPort, contentError) =
            await TryStartAsync(contentAddresses, settings.ContentPort, 1024 * 1024, ConfigureContent, ct).ConfigureAwait(false);
        if (content is null && contentAddresses.Length > 1)
        {
            Log.Warn("The content server could not listen on [::1]; it listens on 127.0.0.1 only. " + contentError);
            (content, contentPort, contentError) =
                await TryStartAsync([IPAddress.Loopback], settings.ContentPort, 1024 * 1024, ConfigureContent, ct).ConfigureAwait(false);
        }

        if (contentError is not null) errors.Add("Content server: " + contentError);

        lock (_statusGate)
        {
            _mcp = mcp;
            _content = content;
            _lastError = errors.Count == 0 ? null : string.Join(" ", errors);
        }

        Volatile.Write(ref _mcpPort, mcp is null ? settings.McpPort : mcpPort);
        Volatile.Write(ref _contentPort, content is null ? settings.ContentPort : contentPort);
        Volatile.Write(ref _lanActive, lan && mcp is not null);
        Log.Info(errors.Count == 0
            ? $"Servers started: MCP on {(lan ? "all interfaces" : "loopback")} port {McpPort}, content on port {ContentPort}."
            : "Servers started with problems: " + _lastError);
    }

    async Task StopCoreAsync()
    {
        WebApplication? mcp;
        WebApplication? content;
        lock (_statusGate)
        {
            mcp = _mcp;
            content = _content;
            _mcp = null;
            _content = null;
        }

        Volatile.Write(ref _lanActive, false);
        await _shutdown.CancelAsync().ConfigureAwait(false);
        await StopAppAsync(mcp).ConfigureAwait(false);
        await StopAppAsync(content).ConfigureAwait(false);
    }

    static async Task StopAppAsync(WebApplication? app)
    {
        if (app is null) return;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await app.StopAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or ObjectDisposedException)
        {
            Log.Warn("A server did not stop cleanly: " + error.Message);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    async Task<(WebApplication? App, int Port, string? Error)> TryStartAsync(IPAddress[] addresses, int port, long bodyLimit,
        Action<WebApplication> configure, CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = [],
            EnvironmentName = "Production",
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>());
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddProvider(new ServerLoggerProvider());
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(2));
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = bodyLimit;
            foreach (var address in addresses) options.Listen(address, port);
        });

        var app = builder.Build();
        configure(app);
        try
        {
            await app.StartAsync(ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or SocketException or InvalidOperationException)
        {
            await app.DisposeAsync().ConfigureAwait(false);
            return (null, port, DescribeBindFailure(port, error));
        }

        var bound = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        var actual = port;
        foreach (var address in bound)
            if (Uri.TryCreate(address, UriKind.Absolute, out var uri))
            {
                actual = uri.Port;
                break;
            }

        return (app, actual, null);
    }

    void ConfigureMcp(WebApplication app)
    {
        var endpoint = new McpEndpoint(new McpTools(_store, _styles, () => ContentPort, () => Presenter));
        app.Use(async (context, next) =>
        {
            var response = context.Response;
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers["Referrer-Policy"] = "no-referrer";
            response.Headers.CacheControl = "no-store";

            if (context.Request.Headers.ContainsKey("Origin"))
            {
                await HttpJson.WriteTextAsync(context, StatusCodes.Status403Forbidden, "Requests from web pages are not accepted.");
                return;
            }

            var remote = RemoteAddress(context);
            var loopback = remote is null || IPAddress.IsLoopback(remote);
            if (loopback)
            {
                if (!IsLoopbackHost(context.Request.Host))
                {
                    await HttpJson.WriteTextAsync(context, StatusCodes.Status421MisdirectedRequest,
                        "Wrong host: use http://127.0.0.1:" + McpPort.ToString(CultureInfo.InvariantCulture) + "/mcp.");
                    return;
                }
            }
            else
            {
                if (!Volatile.Read(ref _lanActive))
                {
                    await HttpJson.WriteTextAsync(context, StatusCodes.Status403Forbidden, "This server accepts local callers only.");
                    return;
                }

                if (!HasValidToken(context.Request))
                {
                    Log.Call($"{remote} rejected: missing or wrong token");
                    response.Headers.WWWAuthenticate = "Bearer realm=\"Artefactus\"";
                    await HttpJson.WriteTextAsync(context, StatusCodes.Status401Unauthorized,
                        "Send the Artefactus LAN token as 'Authorization: Bearer <token>' (see Settings > Network).");
                    return;
                }
            }

            context.Items[typeof(CallContext)] = new CallContext(loopback, remote?.ToString() ?? "local", DefaultAuthor(context.Request));
            await next(context);
        });

        app.MapPost("/mcp", (HttpContext context) =>
            endpoint.HandleAsync(context, (CallContext)context.Items[typeof(CallContext)]!, _shutdown.Token));
        app.MapGet("/mcp", async context =>
        {
            context.Response.Headers.Allow = "POST";
            await HttpJson.WriteTextAsync(context, StatusCodes.Status405MethodNotAllowed,
                "This MCP server answers POST requests only (stateless streamable HTTP without server-sent events).");
        });
    }

    void ConfigureContent(WebApplication app)
    {
        var endpoint = new ContentEndpoint(_store, _styles, () => ContentPort);
        app.Run(context => endpoint.HandleAsync(context, _shutdown.Token));
    }

    IPAddress? RemoteAddress(HttpContext context)
    {
        var address = RemoteAddressOverride?.Invoke(context) ?? context.Connection.RemoteIpAddress;
        return address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;
    }

    bool IsLoopbackHost(HostString host)
    {
        if (host.Port is not { } port || port != McpPort) return false;
        return host.Host.Equals("127.0.0.1", StringComparison.Ordinal) || host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    }

    bool HasValidToken(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        const string scheme = "Bearer ";
        if (!header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return false;
        var given = Encoding.UTF8.GetBytes(header[scheme.Length..].Trim());
        var expected = Encoding.UTF8.GetBytes(_token.GetOrCreate());
        return CryptographicOperations.FixedTimeEquals(given, expected);
    }

    /// <summary>The author when the agent names none: the client name a gateway passes, else the product of the User-Agent.</summary>
    internal static string DefaultAuthor(HttpRequest request)
    {
        var client = request.Headers["X-Patchbay-Client"].ToString().Trim();
        if (client.Length > 0)
        {
            var slash = client.IndexOf('/');
            var name = (slash > 0 ? client[..slash] : client).Trim();
            if (name.Length > 0) return Clip(name);
        }

        var agent = request.Headers.UserAgent.ToString().Trim();
        if (agent.Length > 0)
        {
            var end = agent.IndexOfAny(['/', ' ', '(']);
            var product = (end > 0 ? agent[..end] : agent).Trim();
            if (product.Length > 0) return Clip(product);
        }

        return "unknown";
    }

    static string Clip(string value) => value.Length <= StoreLimits.MaxAuthor ? value : value[..StoreLimits.MaxAuthor];

    static IEnumerable<string> LanAddresses()
    {
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            yield break;
        }

        foreach (var network in interfaces)
        {
            if (network.OperationalStatus != OperationalStatus.Up ||
                network.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;
            foreach (var unicast in network.GetIPProperties().UnicastAddresses)
            {
                var address = unicast.Address;
                if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address)) continue;
                var bytes = address.GetAddressBytes();
                if (bytes[0] == 169 && bytes[1] == 254) continue;
                yield return address.ToString();
            }
        }
    }

    static string DescribeBindFailure(int port, Exception error)
    {
        var socket = error as SocketException ?? error.InnerException as SocketException;
        if (socket?.SocketErrorCode == SocketError.AccessDenied)
            return $"Windows refused access to port {port}. Choose another port in the settings.";
        if (socket is not null || error is IOException)
            return $"Port {port} is in use by another program. Choose another port in the settings.";
        return $"Could not start on port {port}: {error.Message}";
    }

    void RaiseStatusChanged()
    {
        try
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception error)
        {
            Log.Error("A StatusChanged handler failed.", error);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            await StopCoreAsync().ConfigureAwait(false);
            _shutdown.Dispose();
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>The result of probing one LAN address of the MCP server.</summary>
public sealed record LanProbeResult(string Url, bool Ok, string Message);
