using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Artefactus.Desktop.Tests;

/// <summary>The update of the program: asked for by the owner, never on its own.</summary>
public sealed class UpdateTests
{
    /// <summary>An updater that answers what the test sets and records what was asked of it.</summary>
    sealed class FakeUpdater : IAppUpdater
    {
        public bool IsInstalledCopy { get; set; } = true;
        public AvailableUpdate? Newer { get; set; }
        public Exception? CheckFailure { get; set; }
        public Exception? DownloadFailure { get; set; }
        public int[] Progress { get; set; } = [3, 50, 52, 100];
        public int Checks { get; private set; }
        public List<string> Downloads { get; } = [];
        public List<(string Version, bool Restart, string[] Arguments)> Applied { get; } = [];

        public Task<AvailableUpdate?> CheckAsync(CancellationToken ct = default)
        {
            Checks++;
            return CheckFailure is null ? Task.FromResult(Newer) : Task.FromException<AvailableUpdate?>(CheckFailure);
        }

        public Task DownloadAsync(AvailableUpdate update, Action<int> progress, CancellationToken ct = default)
        {
            Downloads.Add(update.Version);
            foreach (var percent in Progress) progress(percent);
            return DownloadFailure is null ? Task.CompletedTask : Task.FromException(DownloadFailure);
        }

        public void ApplyAfterExit(AvailableUpdate update, bool restart, IReadOnlyList<string> restartArguments) =>
            Applied.Add((update.Version, restart, [.. restartArguments]));
    }

    sealed class Rig
    {
        public Rig(bool installed = true)
        {
            Updater.IsInstalledCopy = installed;
            Flow = new UpdateFlow(Updater, new ImmediateDispatcher(), () => ["--data", @"X:\data"], () => Quits++);
            Flow.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(UpdateFlow.Status)) Statuses.Add(Flow.Status);
            };
        }

        public FakeUpdater Updater { get; } = new();
        public UpdateFlow Flow { get; }
        public List<string> Statuses { get; } = [];
        public int Quits { get; private set; }
    }

    static readonly AvailableUpdate Newer = new("0.2.0", 75_497_472);

    [Fact]
    public void Nothing_is_asked_of_the_network_until_the_owner_asks()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Updater.Checks);
        Assert.Equal(Strings.UpdateIdle, rig.Flow.Status);
        Assert.True(rig.Flow.CanCheck);
        Assert.False(rig.Flow.CanInstall);
        Assert.Null(rig.Flow.Available);
    }

    [Fact]
    public async Task A_look_that_finds_nothing_says_that_this_is_the_latest_version()
    {
        var rig = new Rig();
        Assert.Null(await rig.Flow.CheckAsync());
        Assert.Equal(1, rig.Updater.Checks);
        Assert.Equal([Strings.UpdateChecking, Strings.UpdateLatest(SettingsViewModel.AppVersion)], rig.Statuses);
        Assert.StartsWith("Artefactus " + SettingsViewModel.AppVersion + " is the latest", rig.Flow.Status, StringComparison.Ordinal);
        Assert.True(rig.Flow.CanCheck);
        Assert.False(rig.Flow.CanInstall);
        // Nothing to install: the button does nothing.
        Assert.False(await rig.Flow.InstallAsync());
        Assert.Empty(rig.Updater.Downloads);
    }

    [Fact]
    public async Task A_newer_version_is_downloaded_handed_to_the_updater_and_the_program_ends()
    {
        var rig = new Rig();
        rig.Updater.Newer = Newer;

        Assert.Equal(Newer, await rig.Flow.CheckAsync());
        Assert.Equal("Version 0.2.0 is available (72 MB).", rig.Flow.Status);
        Assert.True(rig.Flow.CanInstall);
        Assert.Empty(rig.Updater.Downloads);
        Assert.Equal(0, rig.Quits);

        Assert.True(await rig.Flow.InstallAsync());

        Assert.Equal(["0.2.0"], rig.Updater.Downloads);
        // The updater waits for the program to end and starts it again as it was started.
        var applied = Assert.Single(rig.Updater.Applied);
        Assert.Equal(("0.2.0", true), (applied.Version, applied.Restart));
        Assert.Equal(["--data", @"X:\data"], applied.Arguments);
        Assert.Equal(1, rig.Quits);
        // A line per step of five per cent, the last word is that the program closes.
        Assert.Equal(["Downloading: 0 %", "Downloading: 50 %", "Downloading: 100 %", Strings.UpdateInstalling("0.2.0")], rig.Statuses.Skip(2));
        // On the way out the buttons stay off.
        Assert.True(rig.Flow.Busy);
        Assert.False(rig.Flow.CanCheck);
        Assert.False(rig.Flow.CanInstall);
    }

    [Fact]
    public async Task A_look_that_fails_says_why_and_can_be_repeated()
    {
        var rig = new Rig();
        rig.Updater.CheckFailure = new HttpRequestException("No such host is known.");

        Assert.Null(await rig.Flow.CheckAsync());
        Assert.Equal("The update did not work: No such host is known.", rig.Flow.Status);
        Assert.True(rig.Flow.CanCheck);

        rig.Updater.CheckFailure = null;
        rig.Updater.Newer = Newer;
        Assert.Equal(Newer, await rig.Flow.CheckAsync());
        Assert.Equal(2, rig.Updater.Checks);
    }

    [Fact]
    public async Task A_download_that_fails_leaves_the_program_running_and_can_be_repeated()
    {
        var rig = new Rig();
        rig.Updater.Newer = Newer;
        await rig.Flow.CheckAsync();
        rig.Updater.DownloadFailure = new IOException("The connection was closed.");

        Assert.False(await rig.Flow.InstallAsync());

        Assert.Empty(rig.Updater.Applied);
        Assert.Equal(0, rig.Quits);
        Assert.Equal("The update did not work: The connection was closed.", rig.Flow.Status);
        Assert.False(rig.Flow.Busy);
        Assert.True(rig.Flow.CanInstall);

        rig.Updater.DownloadFailure = null;
        Assert.True(await rig.Flow.InstallAsync());
        Assert.Equal(1, rig.Quits);
    }

    [Fact]
    public async Task A_copy_not_set_up_by_the_installer_says_so_and_asks_nothing()
    {
        var rig = new Rig(installed: false);
        Assert.Equal(Strings.UpdateNotInstalled, rig.Flow.Status);
        Assert.False(rig.Flow.CanUpdate);
        Assert.False(rig.Flow.CanCheck);

        Assert.Null(await rig.Flow.CheckAsync());
        Assert.Equal((false, Strings.UpdateNotInstalled, false), await rig.Flow.UpdateNowAsync());
        Assert.Equal(0, rig.Updater.Checks);
    }

    [Fact]
    public async Task The_update_switch_looks_and_installs_and_the_program_ends_only_when_told()
    {
        var latest = new Rig();
        Assert.Equal((true, Strings.UpdateLatest(SettingsViewModel.AppVersion), false), await latest.Flow.UpdateNowAsync());
        latest.Flow.Leave();
        Assert.Equal(0, latest.Quits);

        var rig = new Rig();
        rig.Updater.Newer = Newer;
        var (ok, message, leaving) = await rig.Flow.UpdateNowAsync();
        Assert.True(ok);
        Assert.True(leaving);
        Assert.Equal(Strings.UpdateInstalling("0.2.0"), message);
        Assert.Single(rig.Updater.Applied);
        // The answer goes to the second start first; the program ends when the caller says so.
        Assert.Equal(0, rig.Quits);
        rig.Flow.Leave();
        Assert.Equal(1, rig.Quits);

        var failing = new Rig();
        failing.Updater.CheckFailure = new HttpRequestException("timeout");
        var failed = await failing.Flow.UpdateNowAsync();
        Assert.Equal((false, "The update did not work: timeout", false), failed);
    }

    [Fact]
    public void The_update_switch_parses()
    {
        Assert.True(StartupOptions.TryParse(["--update"], out var plain, out var error), error);
        Assert.True(plain.Update);
        Assert.Null(plain.DataRoot);
        Assert.True(StartupOptions.TryParse(["--update", "--data", @"D:\alt"], out var other, out error), error);
        Assert.True(other.Update);
        Assert.Equal(@"D:\alt", other.DataRoot);
        Assert.False(StartupOptions.TryParse([], out var none, out _) && none.Update);
        Assert.Contains("--update", StartupOptions.Usage, StringComparison.Ordinal);
    }

    [Fact]
    public void The_update_switch_goes_alone()
    {
        Assert.False(StartupOptions.TryParse(["--update", "--background"], out _, out var error));
        Assert.Contains("--update goes alone", error, StringComparison.Ordinal);
        Assert.False(StartupOptions.TryParse(["--update", "--import", "a.html"], out _, out error));
        Assert.Contains("--update goes alone", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_follows_an_answer_to_a_second_start_runs_after_the_answer_has_arrived()
    {
        var name = "Artefactus-test-" + Guid.NewGuid().ToString("N")[..10];
        var after = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        InstanceResponse? answer = null;
        await using var server = new InstanceChannelServer(name, request =>
            Task.FromResult(new InstanceResponse(true, "Version 0.2.0 is downloaded.")
            {
                // Seen from the running copy: has the other side got its answer by now?
                AfterSent = () => after.TrySetResult(request.Command == InstanceRequest.Update),
            }));
        server.Start();

        answer = await InstanceChannelClient.SendAsync(name, new InstanceRequest(InstanceRequest.Update), TimeSpan.FromSeconds(10));

        Assert.Equal((true, "Version 0.2.0 is downloaded."), (answer!.Ok, answer.Message));
        Assert.True(await after.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [AvaloniaFact]
    public async Task The_shell_starts_the_program_again_as_it_was_shown()
    {
        var clock = new FakeClock();
        var updater = new FakeUpdater { Newer = Newer };
        var shell = new DesktopShell(new ShellServices
        {
            Store = SampleData.Showcase(clock),
            Settings = new FakeSettingsStore(),
            Styles = new FakeStyleRegistry(),
            Token = new FakeTokenStore(),
            Server = new FakeServerControl(),
            Autostart = new FakeAutostart(),
            DataFolder = @"X:\data\Artefactus",
            Clock = clock,
            ViewerFactory = () => new FakeViewer(),
            Tray = new FakeTrayHost(),
            Toasts = new FakeToastHost(),
            Dispatcher = new ImmediateDispatcher(),
            Browser = new FakeBrowser(),
            ShellOpener = new FakeShell(),
            Clipboard = new FakeClipboard(),
            Confirmer = new FakeConfirmer(),
            Updater = updater,
            StartArguments = ["--data", @"X:\data\Artefactus"],
        });
        try
        {
            // The window is not open: the program comes back in the tray.
            var (ok, _, leaving) = await shell.Updates.UpdateNowAsync();
            Assert.True(ok && leaving);
            Assert.Equal(["--data", @"X:\data\Artefactus", "--background"], Assert.Single(updater.Applied).Arguments);
        }
        finally
        {
            shell.MainWindow.AllowClose = true;
            shell.MainWindow.Close();
            shell.Dispose();
        }
    }

    [AvaloniaFact]
    public void The_about_tab_has_the_update_line_and_buttons()
    {
        var updater = new FakeUpdater { Newer = Newer };
        var quits = 0;
        var flow = new UpdateFlow(updater, new ImmediateDispatcher(), () => [], () => quits++);
        var clock = new FakeClock();
        var model = new SettingsViewModel(new FakeSettingsStore(), SampleData.Showcase(clock), new FakeStyleRegistry(), new FakeTokenStore(),
            new FakeServerControl(), new FakeAutostart(), new FakeClipboard(), new FakeShell(), new FakeConfirmer(), new ImmediateDispatcher(),
            @"X:\data\Artefactus", () => { }, flow);
        var window = new SettingsWindow(model);
        window.Show();
        window.SelectTab(5);
        Dispatcher.UIThread.RunJobs();

        T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        var status = Find<TextBlock>("UpdateStatus");
        var check = Find<Button>("CheckUpdatesButton");
        var install = window.GetVisualDescendants().OfType<Button>().SingleOrDefault(c => c.Name == "InstallUpdateButton")
            ?? window.GetLogicalDescendants().OfType<Button>().Single(c => c.Name == "InstallUpdateButton");
        // Opening the settings asks nothing of the network.
        Assert.Equal(0, updater.Checks);
        Assert.Equal(Strings.UpdateIdle, status.Text);
        Assert.True(check.IsEnabled);
        Assert.False(install.IsVisible);

        check.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, updater.Checks);
        Assert.Equal("Version 0.2.0 is available (72 MB).", status.Text);
        Assert.True(install.IsVisible);
        Assert.True(install.IsEnabled);
        Shots.Save(window, "settings-about-update");

        install.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Strings.UpdateInstalling("0.2.0"), status.Text);
        Assert.False(check.IsEnabled);
        Assert.False(install.IsEnabled);
        Assert.Single(updater.Applied);
        Assert.Equal(1, quits);
        window.Close();
    }
}
