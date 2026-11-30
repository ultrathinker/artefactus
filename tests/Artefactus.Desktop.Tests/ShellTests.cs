using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace Artefactus.Desktop.Tests;

public sealed class ShellTests
{
    sealed class Rig : IDisposable
    {
        public Rig()
        {
            Store = SampleData.Showcase(Clock);
            Shell = new DesktopShell(new ShellServices
            {
                Store = Store,
                Settings = Settings,
                Styles = new FakeStyleRegistry(),
                Token = new FakeTokenStore(),
                Server = new FakeServerControl(),
                Autostart = new FakeAutostart(),
                DataFolder = @"X:\data\Artefactus",
                Clock = Clock,
                ViewerFactory = () => Viewer,
                Tray = Tray,
                Toasts = Toasts,
                Dispatcher = new AvaloniaUiDispatcher(),
                Browser = new FakeBrowser(),
                ShellOpener = new FakeShell(),
                Clipboard = new FakeClipboard(),
                Confirmer = new FakeConfirmer(),
            });
        }

        public FakeClock Clock { get; } = new();
        public FakeArtifactStore Store { get; }
        public FakeSettingsStore Settings { get; } = new();
        public FakeViewer Viewer { get; } = new();
        public FakeTrayHost Tray { get; } = new();
        public FakeToastHost Toasts { get; } = new();
        public DesktopShell Shell { get; }

        public void Dispose()
        {
            Shell.SettingsWindow?.Close();
            Shell.MainWindow.AllowClose = true;
            Shell.MainWindow.Close();
            Shell.Dispose();
        }
    }

    static async Task Settle()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5);
        }
    }

    static async Task Until(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Timed out waiting for: " + what);
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
    }

    [AvaloniaFact]
    public async Task The_tray_opens_the_window_and_the_settings_and_shows_the_unread_dot()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        await Until(() => rig.Tray.State?.HasBadge == true, "the unread dot");
        Assert.Equal("Artefactus · 2 new artefacts", rig.Tray.State!.Tooltip);
        Assert.False(rig.Shell.MainWindow.IsVisible);

        rig.Tray.ClickIcon();
        await Settle();
        Assert.True(rig.Shell.MainWindow.IsVisible);

        rig.Shell.Model.Feed.Selected = rig.Shell.Model.Feed.Cards[0];
        rig.Shell.Model.Feed.Selected = rig.Shell.Model.Feed.Cards[1];
        await Until(() => !rig.Tray.State.HasBadge, "the dot to go");
        Assert.Equal(0, rig.Shell.Unread.Count);

        rig.Tray.ClickSettings();
        await Settle();
        Assert.NotNull(rig.Shell.SettingsWindow);
        Assert.True(rig.Shell.SettingsWindow!.IsVisible);

        rig.Tray.ClickPause();
        Assert.True(rig.Tray.State.NotificationsPaused);
    }

    [AvaloniaFact]
    public async Task A_notice_click_brings_the_window_to_the_new_artifact()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        await Settle();

        rig.Store.Publish(SampleData.Summary(SampleData.Id(77), "Agent report", rig.Clock, 0, author: "Codex", seen: false));
        await rig.Shell.Toasts!.LastOffer;
        await Settle();

        var (content, activate) = Assert.Single(rig.Toasts.Shown);
        Assert.Equal("Agent report", content.Title);
        activate();
        await Settle();

        Assert.True(rig.Shell.MainWindow.IsVisible);
        Assert.Equal(SampleData.Id(77), rig.Shell.Model.Feed.Selected?.Id);
        Assert.Equal(new Uri(ContentUrls.For(SampleData.Id(77), null, "index.html", 39301)), rig.Viewer.Navigations[^1]);
    }

    [AvaloniaFact]
    public async Task The_styles_tab_opens_the_gallery_in_the_main_window()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        rig.Shell.ShowSettings(3);
        await Settle();

        rig.Shell.SettingsWindow!.Model.OpenGallery();
        await Settle();

        Assert.True(rig.Shell.MainWindow.IsVisible);
        Assert.Equal(MainMode.Styles, rig.Shell.Model.Mode);
        Assert.NotEmpty(rig.Viewer.Documents);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("with space", "\"with space\"")]
    [InlineData(@"--user-data-dir=C:\Some Folder\", "\"--user-data-dir=C:\\Some Folder\\\\\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("", "\"\"")]
    public void Edge_arguments_are_quoted_for_the_windows_command_line(string argument, string expected) =>
        Assert.Equal(expected, CommandLine.Quote(argument));
}
