using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;

namespace Artefactus.Desktop.Tests;

public sealed class ToastAndTrayTests
{
    static readonly FakeClock Clock = new();

    static ArtifactSummary Published(int version = 1, ArtifactSource source = ArtifactSource.Mcp) =>
        SampleData.Summary(SampleData.Id(7), "Quarterly numbers", Clock, 0, author: "Codex", version: version, seen: false, source: source);

    static ArtifactChange Change(ArtifactChangeKind kind = ArtifactChangeKind.Published) => new(kind, SampleData.Id(7), 1);

    [Fact]
    public void A_first_publication_by_an_agent_makes_a_new_artefact_notice()
    {
        var toast = ToastPolicy.Decide(Change(), Published(), new ArtefactusSettings(), paused: false, windowActive: false);

        Assert.NotNull(toast);
        Assert.Equal(Strings.ToastNew, toast!.Heading);
        Assert.Equal("Quarterly numbers", toast.Title);
        Assert.Equal("Codex", toast.Author);
        Assert.Equal(SampleData.Id(7), toast.ArtifactId);
    }

    [Fact]
    public void A_later_version_says_which_version()
    {
        var toast = ToastPolicy.Decide(Change(), Published(4), new ArtefactusSettings(), false, false);
        Assert.Equal("New version v4", toast!.Heading);
    }

    [Fact]
    public void No_notice_when_off_paused_looking_at_the_window_imported_drafted_or_trashed()
    {
        var settings = new ArtefactusSettings();
        Assert.Null(ToastPolicy.Decide(Change(), Published(), settings with { Notifications = false }, false, false));
        Assert.Null(ToastPolicy.Decide(Change(), Published(), settings, paused: true, windowActive: false));
        Assert.Null(ToastPolicy.Decide(Change(), Published(), settings, paused: false, windowActive: true));
        Assert.Null(ToastPolicy.Decide(Change(), Published(source: ArtifactSource.Import), settings, false, false));
        Assert.Null(ToastPolicy.Decide(Change(), Published(source: ArtifactSource.Drop), settings, false, false));
        Assert.Null(ToastPolicy.Decide(Change(ArtifactChangeKind.MetadataChanged), Published(), settings, false, false));
        Assert.Null(ToastPolicy.Decide(Change(), Published() with { State = ArtifactState.Draft }, settings, false, false));
        Assert.Null(ToastPolicy.Decide(Change(), Published() with { DeletedAt = Clock.UtcNow }, settings, false, false));
        Assert.Null(ToastPolicy.Decide(Change(), null, settings, false, false));
    }

    [Fact]
    public async Task The_presenter_shows_a_notice_and_a_click_opens_the_artifact()
    {
        var store = new FakeArtifactStore(Clock);
        var host = new FakeToastHost();
        var opened = new List<string>();
        var active = false;
        var paused = false;
        using var presenter = new ToastPresenter(store, new FakeSettingsStore(), host, new ImmediateDispatcher(), () => active,
            () => paused, opened.Add);

        store.Publish(Published());
        await presenter.LastOffer;
        var (content, activate) = Assert.Single(host.Shown);
        activate();
        Assert.Equal([SampleData.Id(7)], opened);
        Assert.Equal("Quarterly numbers", content.Title);

        active = true;
        store.Publish(Published(2));
        await presenter.LastOffer;
        paused = true;
        active = false;
        store.Publish(Published(3));
        await presenter.LastOffer;
        Assert.Single(host.Shown);
    }

    [Fact]
    public void The_tray_shows_an_unread_dot_and_its_menu_works()
    {
        var host = new FakeTrayHost();
        var calls = new List<string>();
        using var tray = new TrayPresenter(host, () => calls.Add("open"), () => calls.Add("toggle"), () => calls.Add("settings"),
            () => calls.Add("quit"));

        Assert.False(host.State!.HasBadge);
        Assert.Equal("Artefactus", host.State.Tooltip);
        tray.SetUnread(3);
        Assert.True(host.State.HasBadge);
        Assert.Equal("Artefactus · 3 new artefacts", host.State.Tooltip);

        host.ClickOpen();
        host.ClickIcon();
        host.ClickSettings();
        host.ClickQuit();
        Assert.Equal(["open", "toggle", "settings", "quit"], calls);

        host.ClickPause();
        Assert.True(tray.Paused);
        Assert.True(host.State.NotificationsPaused);
        host.ClickPause();
        Assert.False(tray.Paused);

        tray.SetUnread(0);
        Assert.False(host.State.HasBadge);
    }
}
