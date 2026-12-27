using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;

namespace Artefactus.Desktop.Tests;

public sealed class FeedViewModelTests
{
    [Fact]
    public async Task Deleting_the_current_version_shows_on_the_card_and_moves_it_back_in_the_feed()
    {
        var clock = new FakeClock();
        var store = new FakeArtifactStore(clock);
        store.Add(SampleData.Summary(SampleData.Id(1), "Newest, three versions", clock, minutesAgo: 1, version: 3));
        store.Add(SampleData.Summary(SampleData.Id(2), "In between", clock, minutesAgo: 30));
        using var harness = new Harness(store, clock: clock);
        await harness.Model.InitializeAsync();
        Assert.Equal([SampleData.Id(1), SampleData.Id(2)], harness.Feed.Cards.Select(c => c.Id));
        var card = harness.Feed.Cards[0];
        var shown = card.Summary;

        // An answer read before the change and delivered after it (a lower version, not changed later) is not news...
        Assert.True(FeedViewModel.IsStale(shown with { CurrentVersion = 2 }, shown));
        // ...the artifact going back a version is.
        Assert.False(FeedViewModel.IsStale(shown with { CurrentVersion = 2, UpdatedAt = shown.UpdatedAt.AddSeconds(1) }, shown));

        // The store takes the artifact back to v2, published an hour before v3: it now stands under the other one.
        await store.DeleteVersionAsync(SampleData.Id(1), 3);
        await Task.Delay(10);

        Assert.Equal(2, card.Version);
        Assert.Equal("v2", card.VersionBadge);
        Assert.Equal([SampleData.Id(2), SampleData.Id(1)], harness.Feed.Cards.Select(c => c.Id));
    }

    [Fact]
    public async Task The_feed_is_newest_first_and_loads_pages_of_forty()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(95, clock), clock: clock);
        await harness.Model.InitializeAsync();

        Assert.Equal(40, harness.Feed.Cards.Count);
        Assert.Equal(SampleData.Id(0), harness.Feed.Cards[0].Id);
        Assert.Equal(SampleData.Id(39), harness.Feed.Cards[39].Id);
        Assert.True(harness.Feed.HasMore);
        Assert.Equal(40, harness.Store.Queries[^1].Limit);

        await harness.Feed.LoadMoreAsync();
        Assert.Equal(80, harness.Feed.Cards.Count);
        await harness.Feed.LoadMoreAsync();
        Assert.Equal(95, harness.Feed.Cards.Count);
        Assert.False(harness.Feed.HasMore);
        Assert.Equal(harness.Feed.Cards.Select(c => c.SortTime).OrderByDescending(t => t), harness.Feed.Cards.Select(c => c.SortTime));

        var queries = harness.Store.Queries.Count;
        await harness.Feed.LoadMoreAsync();
        Assert.Equal(queries, harness.Store.Queries.Count);
    }

    [Fact]
    public async Task A_new_artifact_appears_on_top_and_the_selection_stays()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(5, clock), clock: clock);
        await harness.Model.InitializeAsync();
        var selected = harness.Feed.Cards[2];
        harness.Feed.Selected = selected;
        var selections = 0;
        harness.Feed.SelectionChanged += (_, _) => selections++;

        harness.Store.Publish(SampleData.Summary(SampleData.Id(500), "Fresh report", clock, minutesAgo: 0, seen: false));

        Assert.Equal(6, harness.Feed.Cards.Count);
        Assert.Equal("Fresh report", harness.Feed.Cards[0].Title);
        Assert.True(harness.Feed.Cards[0].IsUnread);
        Assert.Same(selected, harness.Feed.Selected);
        Assert.Equal(0, selections);
        Assert.Equal(1, harness.Feed.UnreadCount);
    }

    [Fact]
    public async Task A_new_version_moves_its_card_to_the_top_without_moving_the_selection()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(5, clock), clock: clock);
        await harness.Model.InitializeAsync();
        var selected = harness.Feed.Cards[0];
        harness.Feed.Selected = selected;
        var old = harness.Feed.Cards[3];

        harness.Store.Publish(old.Summary with { CurrentVersion = 2, PublishedAt = clock.UtcNow, Seen = false });

        Assert.Same(old, harness.Feed.Cards[0]);
        Assert.Equal("v2", old.VersionBadge);
        Assert.True(old.IsUnread);
        Assert.Same(selected, harness.Feed.Selected);
        Assert.Equal(5, harness.Feed.Cards.Count);
    }

    [Fact]
    public async Task A_new_artifact_hidden_by_the_filters_stays_out_of_the_feed()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(6, clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Filters.SetProject("notes");
        await harness.Feed.PendingRefresh;
        var count = harness.Feed.Cards.Count;

        harness.Store.Publish(SampleData.Summary(SampleData.Id(600), "Other project", clock, 0, project: "voice"));
        Assert.Equal(count, harness.Feed.Cards.Count);

        harness.Store.Publish(SampleData.Summary(SampleData.Id(601), "Same project", clock, 0, project: "notes"));
        Assert.Equal(count + 1, harness.Feed.Cards.Count);
        Assert.Equal("Same project", harness.Feed.Cards[0].Title);
    }

    [Fact]
    public async Task Selecting_a_card_marks_it_seen_in_the_store_and_lowers_the_unread_count()
    {
        var clock = new FakeClock();
        var store = new FakeArtifactStore(clock);
        for (var i = 0; i < 3; i++) store.Add(SampleData.Summary(SampleData.Id(i), "Unread " + i, clock, i + 1, seen: false));
        store.Add(SampleData.Summary(SampleData.Id(9), "Read", clock, 10, seen: true));
        using var harness = new Harness(store, clock: clock);
        await harness.Model.InitializeAsync();
        Assert.Equal(3, harness.Feed.UnreadCount);

        harness.Feed.Selected = harness.Feed.Cards[1];
        await harness.Model.ViewerLoad;

        Assert.Equal([SampleData.Id(1)], harness.Store.SeenCalls);
        Assert.False(harness.Feed.Cards[1].IsUnread);
        Assert.Equal(2, harness.Feed.UnreadCount);

        harness.Feed.Selected = harness.Feed.Cards[3];
        Assert.Single(harness.Store.SeenCalls);
    }

    [Fact]
    public async Task The_pickers_filter_the_feed_and_show_removable_chips()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(12, clock), clock: clock);
        await harness.Model.InitializeAsync();
        var filters = harness.Feed.Filters;

        filters.SetProject("artefactus");
        await harness.Feed.PendingRefresh;
        Assert.All(harness.Feed.Cards, c => Assert.Equal("artefactus", c.Summary.Project));
        Assert.Equal("artefactus", harness.Store.Queries[^1].Project);

        filters.SetTag("Report");
        await harness.Feed.PendingRefresh;
        Assert.Equal("report", harness.Store.Queries[^1].Tag);
        Assert.All(harness.Feed.Cards, c => Assert.Contains("report", c.Summary.Tags));
        Assert.Equal(["artefactus", "#report"], filters.Chips.Select(c => c.Label));

        filters.Remove(filters.Chips[0]);
        await harness.Feed.PendingRefresh;
        Assert.Null(harness.Store.Queries[^1].Project);
        Assert.Equal(["#report"], filters.Chips.Select(c => c.Label));

        Assert.True(harness.Model.ClearFilters());
        await harness.Feed.PendingRefresh;
        Assert.Empty(filters.Chips);
        Assert.Equal(12, harness.Feed.Cards.Count);
        Assert.False(harness.Model.ClearFilters());
    }

    [Fact]
    public async Task The_search_text_goes_to_the_store_and_nothing_matching_is_reported()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(12, clock), clock: clock);
        await harness.Model.InitializeAsync();

        harness.Feed.Filters.SetText("  Artifact 1 ");
        await harness.Feed.PendingRefresh;
        Assert.Equal("Artifact 1", harness.Store.Queries[^1].Text);
        Assert.Equal(["Artifact 1", "Artifact 10", "Artifact 11"], harness.Feed.Cards.Select(c => c.Title).OrderBy(t => t));

        harness.Feed.Filters.SetText("no such thing");
        await harness.Feed.PendingRefresh;
        Assert.Empty(harness.Feed.Cards);
        Assert.True(harness.Feed.NothingMatches);
        Assert.False(harness.Feed.IsEmpty);
    }

    [Fact]
    public async Task Fast_typing_reloads_once_after_the_pause()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(5, clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.SearchDelay = TimeSpan.FromMilliseconds(80);
        var before = harness.Store.Queries.Count;

        harness.Feed.Filters.SetText("a");
        harness.Feed.Filters.SetText("ar");
        harness.Feed.Filters.SetText("art");
        await harness.Feed.PendingRefresh;

        Assert.Equal(before + 1, harness.Store.Queries.Count);
        Assert.Equal("art", harness.Store.Queries[^1].Text);
    }

    [Fact]
    public async Task Up_down_and_home_move_through_the_feed_and_load_the_next_page_at_the_end()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(6, clock), pageSize: 3, clock: clock);
        await harness.Model.InitializeAsync();

        await harness.Model.SelectNextAsync();
        Assert.Same(harness.Feed.Cards[0], harness.Feed.Selected);
        await harness.Model.SelectNextAsync();
        await harness.Model.SelectNextAsync();
        Assert.Same(harness.Feed.Cards[2], harness.Feed.Selected);

        await harness.Model.SelectNextAsync();
        Assert.Equal(6, harness.Feed.Cards.Count);
        Assert.Same(harness.Feed.Cards[3], harness.Feed.Selected);

        harness.Model.SelectPrevious();
        Assert.Same(harness.Feed.Cards[2], harness.Feed.Selected);
        harness.Model.SelectNewest();
        Assert.Same(harness.Feed.Cards[0], harness.Feed.Selected);
        harness.Model.SelectPrevious();
        Assert.Same(harness.Feed.Cards[0], harness.Feed.Selected);
    }

    [Fact]
    public async Task A_deleted_selected_artifact_hands_the_selection_to_its_neighbour()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(4, clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Selected = harness.Feed.Cards[1];
        var next = harness.Feed.Cards[2];

        await harness.Store.SoftDeleteAsync(harness.Feed.Selected.Id);

        Assert.Equal(3, harness.Feed.Cards.Count);
        Assert.Same(next, harness.Feed.Selected);
    }

    [Fact]
    public async Task Drafts_are_in_the_feed_with_a_draft_badge_and_archived_cards_are_marked()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Showcase(clock), clock: clock);
        await harness.Model.InitializeAsync();

        var draft = harness.Feed.Cards.Single(c => c.IsDraft);
        Assert.Null(draft.VersionBadge);
        Assert.Equal("v3", harness.Feed.Cards[0].VersionBadge);
        Assert.True(harness.Feed.Cards.Single(c => c.Title.StartsWith("Weekly", StringComparison.Ordinal)).IsArchived);
        Assert.Equal("3 min ago \u00b7 Claude Code \u00b7 notes", harness.Feed.Cards[0].MetaLine);
    }

    [Fact]
    public async Task Showing_an_artifact_from_a_notice_clears_filters_that_hide_it()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(6, clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Filters.SetProject("notes");
        await harness.Feed.PendingRefresh;
        var hidden = harness.Store.Items.First(i => i.Project != "notes");

        await harness.Model.ShowArtifactAsync(hidden.Id);

        Assert.False(harness.Feed.Filters.IsActive);
        Assert.Equal(hidden.Id, harness.Feed.Selected?.Id);
        Assert.Equal(hidden.Id, harness.Model.Viewer.CurrentId);
    }

    [Fact]
    public async Task Metadata_changes_update_the_card_in_place()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(3, clock), clock: clock);
        await harness.Model.InitializeAsync();
        var card = harness.Feed.Cards[1];

        await harness.Store.UpdateAsync(new UpdateArtifactRequest(card.Id, Title: "Renamed"));

        Assert.Same(card, harness.Feed.Cards[1]);
        Assert.Equal("Renamed", card.Title);
    }

    [Fact]
    public async Task Thumbnails_are_requested_for_visible_cards_and_for_new_versions_first()
    {
        var clock = new FakeClock();
        var store = SampleData.Store(3, clock);
        var thumbnails = new RecordingThumbnails();
        using var feed = new FeedViewModel(store, clock, new ImmediateDispatcher(), thumbnails);
        await feed.InitializeAsync();

        var first = store.Items[0];
        feed.Cards[1].RequestThumbnail();
        store.Publish(first with { CurrentVersion = 2, PublishedAt = clock.UtcNow });
        thumbnails.Complete(first.Id, 2, @"X:\thumbs\a-v0002.png");

        Assert.Equal([(SampleData.Id(1), 1, false), (SampleData.Id(0), 2, true)], thumbnails.Requests);
        Assert.Equal(@"X:\thumbs\a-v0002.png", feed.Find(first.Id)!.ThumbnailPath);

        // The owner deletes the current version: the card needs the picture of the version it went back to.
        await store.DeleteVersionAsync(first.Id, 2);
        await Task.Delay(10);
        Assert.Equal(1, feed.Find(first.Id)!.Version);
        Assert.Null(feed.Find(first.Id)!.ThumbnailPath);
        Assert.Equal((SampleData.Id(0), 1, true), thumbnails.Requests[^1]);
        Assert.Equal(3, thumbnails.Requests.Count);
    }

    [Fact]
    public async Task An_older_snapshot_finishing_last_cannot_turn_a_published_card_back_into_a_draft()
    {
        var clock = new FakeClock();
        var store = SampleData.Store(3, clock);
        using var feed = new FeedViewModel(store, clock, new ImmediateDispatcher());
        await feed.InitializeAsync();
        var id = SampleData.Id(700);
        var draft = SampleData.Summary(id, "Agent page", clock, 0, state: ArtifactState.Draft, seen: false);
        var release = new TaskCompletionSource();

        // create_artifact: the handler reads the draft, and its read is held back.
        store.Add(draft);
        store.HoldRead = _ => release.Task;
        store.Raise(new ArtifactChange(ArtifactChangeKind.DraftCreated, id));
        store.HoldRead = null;

        // publish_artifact right after: its handler would read the published state at once.
        store.Add(draft with
        {
            State = ArtifactState.Published, CurrentVersion = 1, PublishedAt = clock.UtcNow, UpdatedAt = clock.UtcNow.AddSeconds(1),
        });
        store.Raise(new ArtifactChange(ArtifactChangeKind.Published, id, 1));

        // The draft snapshot arrives last.
        release.SetResult();
        await feed.PendingChanges;

        var card = feed.Find(id)!;
        Assert.False(card.IsDraft);
        Assert.Equal(1, card.Version);
        Assert.Same(card, feed.Cards[0]);
        Assert.Equal(4, feed.Cards.Count);
    }

    [Fact]
    public async Task Showing_an_artifact_while_its_publication_arrives_leaves_one_card()
    {
        var clock = new FakeClock();
        var store = SampleData.Store(3, clock);
        using var feed = new FeedViewModel(store, clock, new ImmediateDispatcher());
        await feed.InitializeAsync();
        var id = SampleData.Id(700);
        var release = new TaskCompletionSource();

        // create_artifact stored the artifact; show_artifact reads it for the feed, and that read is held back.
        store.Add(SampleData.Summary(id, "Agent page", clock, 0, seen: false));
        store.HoldRead = _ => release.Task;
        var reveal = feed.RevealAsync(id);
        store.HoldRead = null;

        // The change of the store is applied meanwhile: the card comes into the feed.
        store.Raise(new ArtifactChange(ArtifactChangeKind.Published, id, 1));
        await feed.PendingChanges;
        var arrived = feed.Find(id);
        Assert.NotNull(arrived);
        Assert.Equal(4, feed.Cards.Count);

        // The held read finishes: the card that is there is the one to select, a second one must not appear.
        release.SetResult();
        var shown = await reveal;

        Assert.Single(feed.Cards, c => c.Id == id);
        Assert.Equal(4, feed.Cards.Count);
        Assert.Same(arrived, shown);
        Assert.Same(arrived, feed.Find(id));
        Assert.Same(arrived, feed.Selected);
        Assert.Same(arrived, feed.Cards[0]);
    }

    [Fact]
    public async Task A_publication_arriving_after_the_artifact_was_shown_keeps_the_one_card()
    {
        var clock = new FakeClock();
        var store = SampleData.Store(3, clock);
        using var feed = new FeedViewModel(store, clock, new ImmediateDispatcher());
        await feed.InitializeAsync();
        var id = SampleData.Id(700);

        // The other order: show_artifact brings the card in first, the change of the store is applied after it.
        store.Add(SampleData.Summary(id, "Agent page", clock, 0, seen: false));
        var shown = await feed.RevealAsync(id);
        store.Raise(new ArtifactChange(ArtifactChangeKind.Published, id, 1));
        await feed.PendingChanges;

        Assert.NotNull(shown);
        Assert.Single(feed.Cards, c => c.Id == id);
        Assert.Same(shown, feed.Find(id));
        Assert.Same(shown, feed.Selected);
        Assert.Equal(4, feed.Cards.Count);
    }

    [Fact]
    public async Task A_snapshot_older_than_the_card_is_ignored()
    {
        var clock = new FakeClock();
        var store = SampleData.Store(2, clock);
        using var feed = new FeedViewModel(store, clock, new ImmediateDispatcher());
        await feed.InitializeAsync();
        var card = feed.Cards[0];
        var newer = card.Summary with { CurrentVersion = 3, Title = "v3", UpdatedAt = clock.UtcNow };
        store.Publish(newer);
        await feed.PendingChanges;
        Assert.Equal("v3", card.Title);

        // A late event whose read returns an older state (version 2) does not win.
        store.Add(newer with { CurrentVersion = 2, Title = "v2", UpdatedAt = clock.UtcNow.AddMinutes(-5) });
        store.Raise(new ArtifactChange(ArtifactChangeKind.MetadataChanged, card.Id));
        store.Raise(new ArtifactChange(ArtifactChangeKind.Published, card.Id, 2));
        await feed.PendingChanges;
        Assert.Equal("v3", card.Title);
        Assert.Equal(3, card.Version);
    }

    [Fact]
    public async Task New_cards_take_their_place_by_time_whatever_order_the_events_come_in()
    {
        var clock = new FakeClock();
        var store = SampleData.Store(3, clock);
        using var feed = new FeedViewModel(store, clock, new ImmediateDispatcher());
        await feed.InitializeAsync();
        var newer = SampleData.Summary(SampleData.Id(801), "Newer", clock, minutesAgo: 0.1);
        var older = SampleData.Summary(SampleData.Id(802), "Older", clock, minutesAgo: 0.5);

        store.Publish(newer);
        store.Publish(older);
        await feed.PendingChanges;

        Assert.Equal(["Newer", "Older", "Artifact 0"], feed.Cards.Take(3).Select(c => c.Title));
    }

    [Fact]
    public async Task A_new_version_that_leaves_the_filter_takes_its_card_out_unless_it_is_selected()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(9, clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Filters.SetProject("notes");
        await harness.Feed.PendingRefresh;
        Assert.Equal(3, harness.Feed.Cards.Count);
        var moving = harness.Feed.Cards[1];
        var selected = harness.Feed.Cards[2];
        harness.Feed.Selected = selected;

        harness.Store.Publish(moving.Summary with { Project = "voice", CurrentVersion = 2, PublishedAt = harness.Clock.UtcNow });
        await harness.Feed.PendingChanges;
        Assert.Null(harness.Feed.Find(moving.Id));
        Assert.Equal(2, harness.Feed.Cards.Count);

        harness.Store.Publish(selected.Summary with { Project = "voice", CurrentVersion = 2, PublishedAt = harness.Clock.UtcNow });
        await harness.Feed.PendingChanges;
        Assert.Same(selected, harness.Feed.Find(selected.Id));
        Assert.Same(selected, harness.Feed.Selected);
        Assert.Equal("voice", selected.Summary.Project);
    }

    sealed class RecordingThumbnails : IThumbnailSource
    {
        public List<(string Id, int Version, bool Urgent)> Requests { get; } = [];

        public event EventHandler<ThumbnailResult>? Completed;

        public string? Existing(string id, int version) => null;

        public void Request(string id, int version, string entry, bool urgent) => Requests.Add((id, version, urgent));

        public void Complete(string id, int version, string path) => Completed?.Invoke(this, new ThumbnailResult(id, version, path));
    }
}
