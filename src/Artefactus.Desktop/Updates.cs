using Velopack;
using Velopack.Sources;

namespace Artefactus.Desktop;

/// <summary>A newer version found in the releases: its number and the size of its package in bytes.</summary>
public sealed record AvailableUpdate(string Version, long SizeBytes);

/// <summary>
/// Looks for a newer version, downloads it and has it put in place once the program has ended. The program never asks
/// on its own: every call here follows a press of the button in the settings or the --update switch.
/// </summary>
public interface IAppUpdater
{
    /// <summary>False for a copy that was not set up by the installer (a portable or a development copy): it cannot update itself.</summary>
    bool IsInstalledCopy { get; }

    /// <summary>The newest version in the releases when it is newer than this one, else null.</summary>
    Task<AvailableUpdate?> CheckAsync(CancellationToken ct = default);

    /// <summary>Downloads the package of the update found by the last <see cref="CheckAsync"/>; <paramref name="progress"/> gets 0-100.</summary>
    Task DownloadAsync(AvailableUpdate update, Action<int> progress, CancellationToken ct = default);

    /// <summary>
    /// Starts the updater, which waits for this program to end, puts the downloaded version in place and, when
    /// <paramref name="restart"/> is set, starts the program again with <paramref name="restartArguments"/>.
    /// The caller ends the program right after.
    /// </summary>
    void ApplyAfterExit(AvailableUpdate update, bool restart, IReadOnlyList<string> restartArguments);
}

/// <summary>A copy that cannot update itself (tests, other systems).</summary>
public sealed class NoUpdater : IAppUpdater
{
    public bool IsInstalledCopy => false;

    public Task<AvailableUpdate?> CheckAsync(CancellationToken ct = default) => Task.FromResult<AvailableUpdate?>(null);

    public Task DownloadAsync(AvailableUpdate update, Action<int> progress, CancellationToken ct = default) => Task.CompletedTask;

    public void ApplyAfterExit(AvailableUpdate update, bool restart, IReadOnlyList<string> restartArguments)
    {
    }
}

/// <summary>
/// Updates from the releases of the project on GitHub with Velopack, the same tool that made the installer: the newest
/// release carries the package of the version and the list of versions (releases.win.json); the package is checked
/// against the checksum in that list before it is used.
/// </summary>
public sealed class VelopackUpdater : IAppUpdater
{
    public const string Repository = "https://github.com/ultrathinker/artefactus";

    readonly Lazy<UpdateManager?> _manager = new(Create);
    UpdateInfo? _found;

    static UpdateManager? Create()
    {
        try
        {
            return new UpdateManager(new GithubSource(Repository, null, false));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Warn("The updater is not available: " + e.Message);
            return null;
        }
    }

    public bool IsInstalledCopy => _manager.Value is { IsInstalled: true };

    public async Task<AvailableUpdate?> CheckAsync(CancellationToken ct = default)
    {
        var manager = Manager();
        var found = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
        _found = found;
        return found is null ? null : new AvailableUpdate(found.TargetFullRelease.Version.ToString(), found.TargetFullRelease.Size);
    }

    public Task DownloadAsync(AvailableUpdate update, Action<int> progress, CancellationToken ct = default) =>
        Manager().DownloadUpdatesAsync(Found(update), progress, ct);

    public void ApplyAfterExit(AvailableUpdate update, bool restart, IReadOnlyList<string> restartArguments) =>
        Manager().WaitExitThenApplyUpdates(Found(update).TargetFullRelease, false, restart, [.. restartArguments]);

    UpdateManager Manager() =>
        _manager.Value is { IsInstalled: true } manager
            ? manager
            : throw new InvalidOperationException("This copy was not set up by the installer.");

    UpdateInfo Found(AvailableUpdate update) =>
        _found is { } found && found.TargetFullRelease.Version.ToString() == update.Version
            ? found
            : throw new InvalidOperationException("Look for updates again first.");
}

/// <summary>
/// The update as the settings show it: look, then download and install, with one line that says where it stands. The
/// program ends itself (<c>quit</c>) once the updater waits for it; the updater starts it again.
/// </summary>
public sealed class UpdateFlow : ObservableObject
{
    readonly IAppUpdater _updater;
    readonly IUiDispatcher _ui;
    readonly Func<IReadOnlyList<string>> _restartArguments;
    readonly Action _quit;
    string _status = Strings.UpdateIdle;
    AvailableUpdate? _available;
    bool _busy;
    bool _leaving;

    public UpdateFlow(IAppUpdater updater, IUiDispatcher ui, Func<IReadOnlyList<string>> restartArguments, Action quit)
    {
        _updater = updater;
        _ui = ui;
        _restartArguments = restartArguments;
        _quit = quit;
        if (!updater.IsInstalledCopy) _status = Strings.UpdateNotInstalled;
    }

    /// <summary>The copy can update itself (it was set up by the installer).</summary>
    public bool CanUpdate => _updater.IsInstalledCopy;

    /// <summary>One line for the owner: what was found or what is going on.</summary>
    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    /// <summary>The newer version found by the last look, until it is installed.</summary>
    public AvailableUpdate? Available
    {
        get => _available;
        private set
        {
            if (Set(ref _available, value)) Raise(nameof(CanInstall));
        }
    }

    /// <summary>Looking, downloading or about to end: the buttons wait.</summary>
    public bool Busy
    {
        get => _busy;
        private set
        {
            if (!Set(ref _busy, value)) return;
            Raise(nameof(CanCheck));
            Raise(nameof(CanInstall));
        }
    }

    public bool CanCheck => CanUpdate && !Busy;

    public bool CanInstall => CanUpdate && !Busy && Available is not null;

    /// <summary>
    /// Looks at the releases. Returns the newer version, or null when there is none or the look failed (the status says
    /// which). Called on the window thread.
    /// </summary>
    public async Task<AvailableUpdate?> CheckAsync()
    {
        if (!CanCheck) return null;
        Busy = true;
        Status = Strings.UpdateChecking;
        try
        {
            var found = await _updater.CheckAsync();
            Available = found;
            Status = found is null
                ? Strings.UpdateLatest(SettingsViewModel.AppVersion)
                : Strings.UpdateAvailable(found.Version, found.SizeBytes);
            AppLog.Info(found is null ? "No newer version in the releases." : "Version " + found.Version + " is in the releases.");
            return found;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("Looking for a new version failed.", e);
            Available = null;
            Status = Strings.UpdateFailed(e.Message);
            return null;
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>
    /// The button "Download and install": downloads the version found, hands it to the updater and ends the program.
    /// True when the program is on its way out.
    /// </summary>
    public async Task<bool> InstallAsync()
    {
        if (!await PrepareAsync()) return false;
        Leave();
        return true;
    }

    /// <summary>
    /// The --update switch: looks and, when there is a newer version, downloads it and hands it to the updater. The
    /// answer is one line; when <c>Leaving</c> is set the caller calls <see cref="Leave"/> once it has passed the
    /// answer on. May be called from any thread.
    /// </summary>
    public Task<(bool Ok, string Message, bool Leaving)> UpdateNowAsync()
    {
        var done = new TaskCompletionSource<(bool, string, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async () =>
        {
            try
            {
                done.TrySetResult(await RunAsync());
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                done.TrySetResult((false, Strings.UpdateFailed(e.Message), false));
            }
        });
        return done.Task;
    }

    /// <summary>Ends the program so that the updater, which waits for that, can put the new version in place.</summary>
    public void Leave()
    {
        if (_leaving) _quit();
    }

    async Task<(bool Ok, string Message, bool Leaving)> RunAsync()
    {
        if (!CanUpdate) return (false, Strings.UpdateNotInstalled, false);
        if (Busy) return (false, Strings.UpdateBusy, false);
        var found = await CheckAsync();
        if (found is null) return (Status == Strings.UpdateLatest(SettingsViewModel.AppVersion), Status, false);
        var prepared = await PrepareAsync();
        return (prepared, Status, prepared);
    }

    /// <summary>Downloads the version found and starts the updater, which waits for the program to end.</summary>
    async Task<bool> PrepareAsync()
    {
        if (!CanInstall || Available is not { } update) return false;
        Busy = true;
        Status = Strings.UpdateDownloading(0);
        try
        {
            var shown = 0;
            await _updater.DownloadAsync(update, percent =>
            {
                // A line per step of five, not per packet of the network; the download reports from its own thread.
                var step = Math.Clamp(percent, 0, 100) / 5 * 5;
                if (Interlocked.Exchange(ref shown, step) != step) Post(() => Status = Strings.UpdateDownloading(step));
            });
            _updater.ApplyAfterExit(update, restart: true, _restartArguments());
            _leaving = true;
            AppLog.Info("Version " + update.Version + " is downloaded; the program ends and the updater puts it in place.");
            // Posted like the progress lines, so that it is the last word.
            Post(() => Status = Strings.UpdateInstalling(update.Version));
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("The update could not be installed.", e);
            Post(() => Status = Strings.UpdateFailed(e.Message));
            return false;
        }
        finally
        {
            // Once the updater waits for the end of the program, the buttons stay off.
            if (!_leaving) Busy = false;
        }
    }

    void Post(Action action)
    {
        if (_ui.IsOnUiThread) action();
        else _ui.Post(action);
    }
}
