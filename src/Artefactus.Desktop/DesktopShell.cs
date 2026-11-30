using Artefactus.Core;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace Artefactus.Desktop;

/// <summary>Everything the desktop needs from the composition root; the optional parts default to the real ones.</summary>
public sealed record ShellServices
{
    public required IArtifactStore Store { get; init; }
    public required ISettingsStore Settings { get; init; }
    public required IStyleRegistry Styles { get; init; }
    public required ILanTokenStore Token { get; init; }
    public required IServerControl Server { get; init; }
    public required IAutostart Autostart { get; init; }
    public required string DataFolder { get; init; }
    public IClock Clock { get; init; } = SystemClock.Instance;
    public IThumbnailSource? Thumbnails { get; init; }

    /// <summary>The real program asks Windows to start it again after a crash; tests do not.</summary>
    public bool RestartAfterCrash { get; init; }

    /// <summary>Looks for and installs new versions; without one the copy cannot update itself (tests, other systems).</summary>
    public IAppUpdater? Updater { get; init; }

    /// <summary>The arguments that start this copy again on the same data (--data when the data is not in the default folder).</summary>
    public IReadOnlyList<string> StartArguments { get; init; } = [];

    /// <summary>The viewer of the main window; the default is the WebView2 one with its profile under the data root.</summary>
    public Func<IArtifactViewer>? ViewerFactory { get; init; }

    public ITrayHost? Tray { get; init; }
    public IToastHost? Toasts { get; init; }
    public IUiDispatcher? Dispatcher { get; init; }
    public IBrowserLauncher? Browser { get; init; }
    public IShellService? ShellOpener { get; init; }
    public IClipboardService? Clipboard { get; init; }
    public IConfirmer? Confirmer { get; init; }
}

/// <summary>
/// Builds the desktop from the services of the composition root: the main window, the tray, the notices and the settings.
/// It owns no data and starts no network of its own.
/// </summary>
public sealed class DesktopShell : IDisposable
{
    readonly ShellServices _services;
    readonly IUiDispatcher _ui;
    WindowPresenter? _presenter;
    readonly IClipboardService _clipboard;
    readonly IConfirmer _confirmer;
    MainWindow? _window;
    IArtifactViewer? _viewer;
    SettingsWindow? _settingsWindow;
    TrayPresenter? _tray;
    ToastPresenter? _toasts;
    bool _started;
    bool _disposed;

    public DesktopShell(ShellServices services)
    {
        _services = services;
        _ui = services.Dispatcher ?? new AvaloniaUiDispatcher();
        _clipboard = services.Clipboard ?? new WindowClipboardService(ActiveWindow);
        _confirmer = services.Confirmer ?? new WindowConfirmer(ActiveWindow);
        Model = new MainViewModel(services.Store, services.Settings, services.Styles, services.Clock, _ui,
            services.Browser ?? new SystemBrowserLauncher(), _clipboard, services.ShellOpener ?? new ExplorerShellService(), _confirmer,
            services.Thumbnails);
        // The tray shows the store's own count of unread artifacts, not the number among the loaded cards.
        Updates = new UpdateFlow(services.Updater ?? new NoUpdater(), _ui, StartArgumentsNow, Quit);
        Unread = new UnreadCounter(services.Store, _ui);
        Unread.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UnreadCounter.Count)) _tray?.SetUnread(Unread.Count);
        };
    }

    public UnreadCounter Unread { get; }

    /// <summary>The update of the program: the button in the settings and the --update switch of a second start.</summary>
    public UpdateFlow Updates { get; }

    /// <summary>How the program is started again as it is now: with its window when that is open, in the tray otherwise.</summary>
    IReadOnlyList<string> StartArgumentsNow() =>
        _window is { IsVisible: true } ? _services.StartArguments : [.. _services.StartArguments, "--background"];

    public MainViewModel Model { get; }

    public MainWindow MainWindow => _window ??= CreateMainWindow();

    MainWindow CreateMainWindow()
    {
        var window = new MainWindow(Model, Viewer, _services.Settings, () => ShowSettings());
        // After a crash Windows starts the program as it was: with the window when it was open, in the tray otherwise.
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Visual.IsVisibleProperty) RegisterRestart(window.IsVisible);
        };
        return window;
    }

    void RegisterRestart(bool windowOpen)
    {
        if (!_services.RestartAfterCrash) return;
        CrashGuard.RestartByWindows(windowOpen ? App.RestartArguments : App.RestartArguments + " --background");
    }

    /// <summary>Shows an artifact for an agent: the window in front, the artifact selected, its page at a place.</summary>
    public WindowPresenter Presenter => _presenter ??= new WindowPresenter(() => MainWindow, Model, Viewer, _ui);

    public IArtifactViewer Viewer => _viewer ??= _services.ViewerFactory?.Invoke()
                                                 ?? new WebArtifactViewer(Path.Combine(_services.DataFolder, "webview2"));

    public SettingsWindow? SettingsWindow => _settingsWindow;

    public TrayPresenter? Tray => _tray;

    public ToastPresenter? Toasts => _toasts;

    /// <summary>Starts the tray, the notices and the first load of the feed.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        // A click on the icon always brings the window forward; closing it is what hides it again.
        _tray = new TrayPresenter(_services.Tray ?? new AvaloniaTrayHost(), () => ShowMain(null), () => ShowMain(null), () => ShowSettings(), Quit);
        _toasts = new ToastPresenter(_services.Store, _services.Settings, _services.Toasts ?? new WindowToastHost(), _ui,
            () => _window is { IsVisible: true, IsActive: true }, () => _tray?.Paused == true, id => ShowMain(id));
        _ = Model.InitializeAsync();
        _ = Unread.RefreshAsync();
        RegisterRestart(windowOpen: false);
        if (App.Recovered && _services.RestartAfterCrash) Model.Notice = Strings.RecoveredNotice;
    }

    /// <summary>Brings the window forward, optionally on one artifact (tray, notices, a second start).</summary>
    public void ShowMain(string? artifactId) => _ui.Post(() =>
    {
        // Restored as it was before it was minimized (maximized stays maximized).
        MainWindow.BringToFront();
        if (!string.IsNullOrEmpty(artifactId)) _ = Model.ShowArtifactAsync(artifactId);
    });

    /// <summary>A left click on the tray icon: hide the window when it is in front, show it otherwise.</summary>
    public void ToggleMain() => _ui.Post(() =>
    {
        if (_window is { IsVisible: true } window && window.WindowState != WindowState.Minimized) window.HideToTray();
        else ShowMain(null);
    });

    public void ShowSettings(int tab = 0) => _ui.Post(() =>
    {
        if (_settingsWindow is null)
        {
            var model = new SettingsViewModel(_services.Settings, _services.Store, _services.Styles, _services.Token, _services.Server,
                _services.Autostart, _clipboard, _services.ShellOpener ?? new ExplorerShellService(), _confirmer,
                _ui, _services.DataFolder, ShowStyles, Updates);
            _settingsWindow = new SettingsWindow(model);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.SelectTab(tab);
            _settingsWindow.Show();
        }
        else
        {
            _settingsWindow.SelectTab(tab);
        }

        _settingsWindow.Activate();
    });

    /// <summary>The styles gallery of the main window (also from the Styles tab of the settings).</summary>
    public void ShowStyles() => _ui.Post(() =>
    {
        ShowMain(null);
        Model.Mode = MainMode.Styles;
    });

    /// <summary>Ends the application from the tray: the windows close instead of hiding, and the lifetime shuts down.</summary>
    public void Quit() => _ui.Post(() =>
    {
        // Ending on purpose: Windows must not start the program again.
        if (_services.RestartAfterCrash) CrashGuard.RestartByWindows(null);
        _toasts?.Dispose();
        _settingsWindow?.Close();
        if (_window is not null)
        {
            _window.AllowClose = true;
            _window.Close();
        }

        if (Avalonia.Application.Current?.ApplicationLifetime is IControlledApplicationLifetime lifetime) lifetime.Shutdown();
    });

    Window? ActiveWindow()
    {
        if (_settingsWindow is { IsActive: true }) return _settingsWindow;
        if (_window is { IsVisible: true }) return _window;
        return _settingsWindow;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tray?.Dispose();
        _toasts?.Dispose();
        Unread.Dispose();
        Model.Dispose();
        (_viewer as IDisposable)?.Dispose();
        if (_window is not null) _window.AllowClose = true;
    }
}
