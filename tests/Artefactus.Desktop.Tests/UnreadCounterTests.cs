using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;

namespace Artefactus.Desktop.Tests;

public sealed class UnreadCounterTests
{
    [Fact]
    public async Task The_count_is_the_store_total_not_the_loaded_cards()
    {
        var clock = new FakeClock();
        var store = new FakeArtifactStore(clock);
        for (var i = 0; i < 120; i++) store.Add(SampleData.Summary(SampleData.Id(i), "Unread " + i, clock, i + 1, seen: false));
        store.Add(SampleData.Summary(SampleData.Id(500), "Draft", clock, 1, state: ArtifactState.Draft, seen: false));
        using var feed = new FeedViewModel(store, clock, new ImmediateDispatcher());
        await feed.InitializeAsync();
        using var counter = new UnreadCounter(store, new ImmediateDispatcher()) { Delay = TimeSpan.Zero };

        await counter.RefreshAsync();

        Assert.Equal(40, feed.UnreadCount);
        Assert.Equal(120, counter.Count);
    }

    [Fact]
    public async Task Changes_that_move_the_count_ask_the_store_again_once_per_burst()
    {
        var clock = new FakeClock();
        var store = SampleData.Store(3, clock);
        foreach (var item in store.Items) store.Add(item with { Seen = false });
        using var counter = new UnreadCounter(store, new ImmediateDispatcher()) { Delay = TimeSpan.FromMilliseconds(40) };
        await counter.RefreshAsync();
        Assert.Equal(3, counter.Count);
        var changes = 0;
        counter.PropertyChanged += (_, _) => changes++;

        await store.MarkSeenAsync(SampleData.Id(0));
        await store.MarkSeenAsync(SampleData.Id(1));
        await store.SoftDeleteAsync(SampleData.Id(2));
        await counter.Pending;
        Assert.Equal(0, counter.Count);
        Assert.Equal(1, changes);

        store.Publish(SampleData.Summary(SampleData.Id(9), "New", clock, 0, seen: false));
        await counter.Pending;
        Assert.Equal(1, counter.Count);

        // A change that cannot move the count asks nothing.
        var before = counter.Pending;
        store.Raise(new ArtifactChange(ArtifactChangeKind.MetadataChanged, SampleData.Id(9)));
        Assert.Same(before, counter.Pending);
    }
}
