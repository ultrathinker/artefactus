using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;

namespace Artefactus.Desktop;

/// <summary>What the tray shows right now; the presenter computes it, the host only draws it.</summary>
public sealed record TrayState(string Tooltip, bool HasBadge, bool NotificationsPaused);

/// <summary>The tray as the shell uses it. A test substitutes a host that records the state and raises the menu clicks.</summary>
public interface ITrayHost : IDisposable
{
    event EventHandler? OpenRequested;

    /// <summary>A left click on the icon.</summary>
    event EventHandler? ToggleRequested;

    event EventHandler? SettingsRequested;

    event EventHandler? PauseToggled;

    event EventHandler? QuitRequested;

    void Update(TrayState state);
}

/// <summary>Connects the tray menu to the window and keeps the tooltip, the unread dot and the pause mark true.</summary>
public sealed class TrayPresenter : IDisposable
{
    readonly ITrayHost _host;
    int _unread;
    bool _paused;
    bool _disposed;

    public TrayPresenter(ITrayHost host, Action open, Action toggle, Action openSettings, Action quit)
    {
        _host = host;
        _host.OpenRequested += (_, _) => open();
        _host.ToggleRequested += (_, _) => toggle();
        _host.SettingsRequested += (_, _) => openSettings();
        _host.QuitRequested += (_, _) => quit();
        _host.PauseToggled += (_, _) => Paused = !Paused;
        Push();
    }

    /// <summary>Notices are paused from the tray until the application ends or the item is clicked again.</summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            Push();
            PausedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? PausedChanged;

    public TrayState? LastState { get; private set; }

    public void SetUnread(int unread)
    {
        if (_unread == unread && LastState is not null) return;
        _unread = unread;
        Push();
    }

    void Push()
    {
        LastState = new TrayState(Strings.TrayTooltip(_unread), _unread > 0, _paused);
        _host.Update(LastState);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _host.Dispose();
    }
}

/// <summary>The real tray icon and its menu: Open, Settings, Pause notifications, Quit. The unread variant adds a dot.</summary>
public sealed class AvaloniaTrayHost : ITrayHost
{
    readonly TrayIcon _tray;
    readonly NativeMenuItem _pause;
    readonly int _pixelSize;
    Bitmap? _plainBitmap;
    Bitmap? _badgeBitmap;
    WindowIcon? _plainIcon;
    WindowIcon? _badgeIcon;
    bool? _badgeShown;

    public AvaloniaTrayHost()
    {
        var open = new NativeMenuItem(Strings.TrayOpen);
        open.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
        var settings = new NativeMenuItem(Strings.TraySettings);
        settings.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
        _pause = new NativeMenuItem(Strings.TrayPause) { ToggleType = NativeMenuItemToggleType.CheckBox };
        _pause.Click += (_, _) => PauseToggled?.Invoke(this, EventArgs.Empty);
        var quit = new NativeMenuItem(Strings.TrayQuit);
        quit.Click += (_, _) => QuitRequested?.Invoke(this, EventArgs.Empty);

        var menu = new NativeMenu();
        menu.Items.Add(open);
        menu.Items.Add(settings);
        menu.Items.Add(_pause);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(quit);

        _pixelSize = IconAssets.TraySize(DisplayScaling());
        _tray = new TrayIcon { Menu = menu, IsVisible = true, ToolTipText = Strings.AppName };
        _tray.Clicked += (_, _) => ToggleRequested?.Invoke(this, EventArgs.Empty);
        if (Application.Current is { } app) TrayIcon.SetIcons(app, [_tray]);
        Update(new TrayState(Strings.AppName, false, false));
    }

    public event EventHandler? OpenRequested;
    public event EventHandler? ToggleRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? PauseToggled;
    public event EventHandler? QuitRequested;

    public void Update(TrayState state)
    {
        _tray.ToolTipText = state.Tooltip;
        _pause.IsChecked = state.NotificationsPaused;
        if (_badgeShown == state.HasBadge) return;
        _badgeShown = state.HasBadge;
        _tray.Icon = state.HasBadge ? BadgeIcon() : PlainIcon();
    }

    static double? DisplayScaling()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return null;
        try
        {
            return desktop.MainWindow?.Screens.Primary?.Scaling;
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    WindowIcon PlainIcon()
    {
        if (_plainIcon is null)
        {
            _plainBitmap = IconAssets.LoadTray(_pixelSize);
            _plainIcon = new WindowIcon(_plainBitmap);
        }

        return _plainIcon;
    }

    WindowIcon BadgeIcon()
    {
        if (_badgeIcon is null)
        {
            if (_plainBitmap is null) _ = PlainIcon();
            _badgeBitmap = IconAssets.WithUnreadBadge(_plainBitmap!);
            _badgeIcon = new WindowIcon(_badgeBitmap);
        }

        return _badgeIcon;
    }

    public void Dispose()
    {
        _tray.IsVisible = false;
        if (Application.Current is { } app) TrayIcon.SetIcons(app, []);
        _tray.Dispose();
        _plainBitmap?.Dispose();
        _badgeBitmap?.Dispose();
    }
}
