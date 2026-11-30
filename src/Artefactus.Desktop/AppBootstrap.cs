using Artefactus.Core;
using Artefactus.Server;

namespace Artefactus.Desktop;

/// <summary>
/// The composition root: settings, the store (opened and checked by <see cref="ArtifactStore.OpenAsync"/>), the style packs
/// next to the program, the LAN token, the two servers, the housekeeping timer, the thumbnail queue, Start with Windows and
/// the pipe for second starts. Everything stops in the reverse order.
/// </summary>
public sealed class AppBootstrap : IAsyncDisposable
{
    readonly ArtifactStore _store;
    readonly ArtefactusServer _server;
    readonly MaintenanceScheduler _maintenance;
    readonly ThumbnailService _thumbnails;
    readonly InstanceChannelServer _channel;
    DesktopShell? _shell;
    bool _stopped;
    bool _customDataRoot;

    AppBootstrap(ArtefactusPaths paths, JsonSettingsStore settings, ArtifactStore store, StyleRegistry styles, DpapiLanTokenStore token,
        ArtefactusServer server, IAutostart autostart, MaintenanceScheduler maintenance, ThumbnailService thumbnails)
    {
        Paths = paths;
        Settings = settings;
        _store = store;
        Styles = styles;
        Token = token;
        _server = server;
        Autostart = autostart;
        _maintenance = maintenance;
        _thumbnails = thumbnails;
        _channel = new InstanceChannelServer(InstanceChannelServer.PipeNameFor(paths.Root), HandleSecondStartAsync);
    }

    public ArtefactusPaths Paths { get; }

    public ISettingsStore Settings { get; }

    public IArtifactStore Store => _store;

    public IStyleRegistry Styles { get; }

    public ILanTokenStore Token { get; }

    public IAutostart Autostart { get; }

    /// <summary>Builds and starts everything except the window, which needs Avalonia.</summary>
    public static async Task<AppBootstrap> StartAsync(ArtefactusPaths paths, bool customDataRoot)
    {
        Directory.CreateDirectory(paths.Root);
        var settings = new JsonSettingsStore(paths);
        var store = await ArtifactStore.OpenAsync(paths, settings).ConfigureAwait(false);
        var styles = new StyleRegistry(Path.Combine(AppContext.BaseDirectory, "styles"), settings);
        var token = new DpapiLanTokenStore(paths);
        var server = new ArtefactusServer(store, styles, settings, token);
        await server.StartAsync().ConfigureAwait(false);
        if (server.LastError is { } problem) AppLog.Warn("The servers started with a problem: " + problem);

        IAutostart autostart = OperatingSystem.IsWindows()
            ? new WindowsAutostart(new RegistryRunKey(),
                () => !customDataRoot && WindowsAutostart.IsInstalledCopy(AppContext.BaseDirectory), () => Environment.ProcessPath)
            : new NoAutostart();
        WindowsAutostart.Align(settings.Current.Autostart, autostart);

        var maintenance = new MaintenanceScheduler(store);
        maintenance.Start();
        var thumbnails = new ThumbnailService(paths,
            new EdgeThumbnailCapturer(EdgeThumbnailCapturer.FindEdge(), paths.EdgeProfile),
            new AvaloniaThumbnailImaging(), () => settings.Current.ContentPort);

        var bootstrap = new AppBootstrap(paths, settings, store, styles, token, server, autostart, maintenance, thumbnails)
        {
            _customDataRoot = customDataRoot,
        };
        bootstrap._channel.Start();
        AppLog.Info("Artefactus started; data folder " + paths.Root + ".");
        return bootstrap;
    }

    /// <summary>The desktop shell of this graph; built on the UI thread once Avalonia runs.</summary>
    public DesktopShell CreateShell()
    {
        _shell = new DesktopShell(new ShellServices
        {
            Store = _store,
            Settings = Settings,
            Styles = Styles,
            Token = Token,
            Server = new ArtefactusServerControl(_server),
            Autostart = Autostart,
            DataFolder = Paths.Root,
            Thumbnails = _thumbnails,
            RestartAfterCrash = true,
            Updater = OperatingSystem.IsWindows() ? new VelopackUpdater() : new NoUpdater(),
            StartArguments = _customDataRoot ? ["--data", Paths.Root] : [],
        });
        // Agents can bring the window forward on an artifact (MCP show_artifact).
        _server.Presenter = _shell.Presenter;
        return _shell;
    }

    async Task<InstanceResponse> HandleSecondStartAsync(InstanceRequest request)
    {
        switch (request.Command)
        {
            case InstanceRequest.Show:
                if (_shell is null) return new InstanceResponse(false, "The window is not ready yet.");
                _shell.ShowMain(null);
                return new InstanceResponse(true);
            case InstanceRequest.Import:
                return await CommandLineImport.RunAsync(_store, request.ToImportCommand()).ConfigureAwait(false);
            case InstanceRequest.Update:
                if (_shell is null) return new InstanceResponse(false, "The window is not ready yet.");
                var (ok, message, leaving) = await _shell.Updates.UpdateNowAsync().ConfigureAwait(false);
                // The program ends only after the answer has reached the second start.
                return new InstanceResponse(ok, message) { AfterSent = leaving ? _shell.Updates.Leave : null };
            default:
                return new InstanceResponse(false, "Unknown request '" + request.Command + "'.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_stopped) return;
        _stopped = true;
        await Quietly("the pipe for second starts", () => _channel.DisposeAsync().AsTask()).ConfigureAwait(false);
        await Quietly("the housekeeping", () => _maintenance.DisposeAsync().AsTask()).ConfigureAwait(false);
        await Quietly("the thumbnails", () => _thumbnails.DisposeAsync().AsTask()).ConfigureAwait(false);
        await Quietly("the servers", () => _server.DisposeAsync().AsTask()).ConfigureAwait(false);
        await Quietly("the store", () =>
        {
            _store.Dispose();
            return Task.CompletedTask;
        }).ConfigureAwait(false);
        AppLog.Info("Artefactus stopped.");
    }

    static async Task Quietly(string what, Func<Task> stop)
    {
        try
        {
            await stop().ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("Could not stop " + what + " cleanly.", e);
        }
    }

    sealed class NoAutostart : IAutostart
    {
        public bool IsEnabled => false;

        public bool CanRegister => false;

        public void Set(bool enabled)
        {
        }
    }
}
