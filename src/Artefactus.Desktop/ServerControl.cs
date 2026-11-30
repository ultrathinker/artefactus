using Artefactus.Server;

namespace Artefactus.Desktop;

/// <summary>The MCP and content servers as the settings window sees them; tests use a fake.</summary>
public interface IServerControl
{
    string McpLocalUrl { get; }

    IReadOnlyList<string> McpLanUrls { get; }

    bool IsRunning { get; }

    string? LastError { get; }

    event EventHandler? StatusChanged;

    /// <summary>Starts again with the current settings (the LAN switch, the port).</summary>
    Task RestartAsync();

    /// <summary>Calls the MCP server on every LAN address of this machine with the token, as an agent on another machine would.</summary>
    Task<IReadOnlyList<LanProbeResult>> TestLanAsync();
}

/// <summary>The real servers.</summary>
public sealed class ArtefactusServerControl : IServerControl
{
    readonly ArtefactusServer _server;

    public ArtefactusServerControl(ArtefactusServer server) => _server = server;

    public string McpLocalUrl => _server.McpLocalUrl;

    public IReadOnlyList<string> McpLanUrls => _server.McpLanUrls;

    public bool IsRunning => _server.IsRunning;

    public string? LastError => _server.LastError;

    public event EventHandler? StatusChanged
    {
        add => _server.StatusChanged += value;
        remove => _server.StatusChanged -= value;
    }

    public Task RestartAsync() => _server.RestartAsync();

    public Task<IReadOnlyList<LanProbeResult>> TestLanAsync() => _server.TestLanAsync();
}
