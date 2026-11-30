using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;

namespace Artefactus.Desktop.Tests;

public sealed class ViewerViewModelTests
{
    [Fact]
    public async Task The_viewer_shows_the_live_working_folder_on_the_artifact_origin()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Showcase(clock), settings: SampleData.Settings(41001), clock: clock);
        await harness.Model.InitializeAsync();

        harness.Feed.Selected = harness.Feed.Cards[0];
        await harness.Model.ViewerLoad;
        var viewer = harness.Model.Viewer;

        var id = SampleData.Id(1);
        Assert.Equal(new Uri(ContentUrls.For(id, null, "index.html", 41001)), viewer.Url);
        Assert.Equal(3, viewer.Versions.Count);
        Assert.Null(viewer.SelectedVersion!.Version);
        Assert.StartsWith("v3 · current", viewer.SelectedVersion.Label, StringComparison.Ordinal);
        Assert.Equal("Claude Code · 3 min ago", viewer.Byline);
        Assert.True(viewer.Policy.Allows(viewer.Url));
    }

    [Fact]
    public async Task Choosing_an_older_version_shows_its_own_version_host()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Showcase(clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Selected = harness.Feed.Cards[0];
        await harness.Model.ViewerLoad;
        var viewer = harness.Model.Viewer;

        viewer.SelectedVersion = viewer.Versions.Single(v => v.Version == 2);

        Assert.Equal(new Uri(ContentUrls.For(SampleData.Id(1), 2, "index.html", 39301)), viewer.Url);
        Assert.True(viewer.Policy.Allows(viewer.Url));
    }

    [Fact]
    public async Task Writing_into_the_working_folder_reloads_the_live_view_only()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Showcase(clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Selected = harness.Feed.Cards[0];
        await harness.Model.ViewerLoad;
        var reloads = 0;
        harness.Model.Viewer.ReloadRequested += (_, _) => reloads++;

        harness.Store.Raise(new ArtifactChange(ArtifactChangeKind.WorkingFilesChanged, SampleData.Id(1)));
        await Task.Delay(20);
        Assert.Equal(1, reloads);

        harness.Store.Raise(new ArtifactChange(ArtifactChangeKind.WorkingFilesChanged, SampleData.Id(2)));
        harness.Model.Viewer.SelectedVersion = harness.Model.Viewer.Versions.Single(v => v.Version == 2);
        harness.Store.Raise(new ArtifactChange(ArtifactChangeKind.WorkingFilesChanged, SampleData.Id(1)));
        await Task.Delay(20);
        Assert.Equal(1, reloads);
    }

    [Fact]
    public async Task Header_edits_go_to_the_store()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Showcase(clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Selected = harness.Feed.Cards[0];
        await harness.Model.ViewerLoad;
        var viewer = harness.Model.Viewer;
        var id = SampleData.Id(1);

        await viewer.RenameAsync("  New title ");
        await viewer.SetProjectAsync("");
        await viewer.SetCategoryAsync("Fresh");
        await viewer.AddTagAsync("#Urgent");
        await viewer.RemoveTagAsync("qa");
        await viewer.RenameAsync("New title");

        Assert.Equal(5, harness.Store.Updates.Count);
        Assert.Equal("New title", harness.Store.Updates[0].Title);
        Assert.Equal("", harness.Store.Updates[1].Project);
        Assert.Equal("Fresh", harness.Store.Updates[2].Category);
        Assert.Equal(["release", "qa", "urgent"], harness.Store.Updates[3].Tags);
        Assert.Equal(["release", "urgent"], harness.Store.Updates[4].Tags);
        await Task.Yield();
        Assert.Equal("New title", viewer.Title);
        Assert.Equal("Fresh", viewer.CategoryName);
        Assert.Null(viewer.Project);
        Assert.Equal(id, harness.Store.Updates.Select(u => u.Id).Distinct().Single());
    }

    [Fact]
    public async Task The_actions_open_the_browser_and_the_folder_and_copy_the_path()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Showcase(clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Selected = harness.Feed.Cards[0];
        await harness.Model.ViewerLoad;
        var viewer = harness.Model.Viewer;

        viewer.OpenInBrowser();
        await viewer.CopyPathAsync();
        await viewer.OpenFolderAsync();

        Assert.Equal([viewer.Url!.AbsoluteUri], harness.Browser.Opened);
        Assert.Equal(harness.Store.WorkingPath(SampleData.Id(1)), harness.Clipboard.Text);
        Assert.Equal(Strings.PathCopied, viewer.Status);
        // The working folder does not exist on disk here, so the store is asked to unpack it first.
        Assert.Equal([SampleData.Id(1)], harness.Store.OpenedForEdit);
        Assert.Equal([harness.Store.WorkingPath(SampleData.Id(1))], harness.Shell.Folders);
    }

    [Fact]
    public async Task The_trash_asks_first_and_the_selection_moves_on()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(3, clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Selected = harness.Feed.Cards[0];
        await harness.Model.ViewerLoad;

        harness.Confirmer.Answer = false;
        await harness.Model.TrashSelectedAsync();
        Assert.Empty(harness.Store.SoftDeleted);
        Assert.Contains("really want to delete the artifact \"Artifact 0\"", Assert.Single(harness.Confirmer.Questions), StringComparison.Ordinal);

        harness.Confirmer.Answer = true;
        await harness.Model.TrashSelectedAsync();
        Assert.Equal([SampleData.Id(0)], harness.Store.SoftDeleted);
        Assert.Equal(2, harness.Feed.Cards.Count);
        Assert.Equal(SampleData.Id(1), harness.Feed.Selected?.Id);
        await harness.Model.ViewerLoad;
        Assert.Equal(SampleData.Id(1), harness.Model.Viewer.CurrentId);
    }

    [Fact]
    public async Task The_shown_version_is_deleted_after_a_question()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Showcase(clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Selected = harness.Feed.Cards[0];
        await harness.Model.ViewerLoad;
        var viewer = harness.Model.Viewer;
        var id = SampleData.Id(1);
        var reloads = 0;
        viewer.ReloadRequested += (_, _) => reloads++;
        Assert.True(viewer.CanDeleteVersion);

        // An older version: asked first; once it is gone the picker shows the live one again.
        viewer.SelectedVersion = viewer.Versions.Single(v => v.Version == 1);
        harness.Confirmer.Answer = false;
        Assert.False(await viewer.DeleteVersionAsync());
        Assert.Empty(harness.Store.DeletedVersions);
        Assert.Contains("really want to delete version v1", Assert.Single(harness.Confirmer.Questions), StringComparison.Ordinal);
        Assert.DoesNotContain("goes back", harness.Confirmer.Questions[0], StringComparison.Ordinal);

        // Two old versions: the question offers to clear them all; left unticked, only the shown one goes.
        Assert.Equal("Delete all 2 old versions, keep only the current v3", Assert.Single(harness.Confirmer.Options));
        harness.Confirmer.Answer = true;
        Assert.True(await viewer.DeleteVersionAsync());
        Assert.Equal([(id, 1)], harness.Store.DeletedVersions);
        Assert.Equal(2, viewer.Versions.Count);
        Assert.Null(viewer.SelectedVersion!.Version);
        Assert.StartsWith("v3 · current", viewer.SelectedVersion.Label, StringComparison.Ordinal);
        Assert.Equal(Strings.VersionDeleted(1), viewer.Status);
        Assert.Equal(0, reloads);

        // The current version: the question says where the artifact goes back to, and the live page is loaded again.
        Assert.True(await viewer.DeleteVersionAsync());
        Assert.Contains("goes back to v2", harness.Confirmer.Questions[^1], StringComparison.Ordinal);
        Assert.Equal([(id, 1), (id, 3)], harness.Store.DeletedVersions);
        Assert.StartsWith("v2 · current", viewer.SelectedVersion!.Label, StringComparison.Ordinal);
        Assert.Single(viewer.Versions);
        Assert.Equal(1, reloads);
        Assert.Equal(2, harness.Feed.Find(id)!.Version);

        // The only version left goes with its artifact, not on its own: nothing is asked.
        Assert.False(viewer.CanDeleteVersion);
        Assert.False(await viewer.DeleteVersionAsync());
        Assert.Equal(3, harness.Confirmer.Questions.Count);
        // The tick box was offered for the old versions only (twice for v1: refused, then confirmed), not for the current one.
        Assert.Equal(2, harness.Confirmer.Options.Count);
    }

    [Fact]
    public async Task The_tick_box_of_the_question_deletes_all_old_versions_at_once()
    {
        var clock = new FakeClock();
        var store = new FakeArtifactStore(clock);
        var id = SampleData.Id(1);
        store.Add(SampleData.Summary(id, "Five versions", clock, minutesAgo: 1, version: 5));
        store.Add(SampleData.Summary(SampleData.Id(2), "Two versions", clock, minutesAgo: 5, version: 2));
        using var harness = new Harness(store, clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Selected = harness.Feed.Find(id);
        await harness.Model.ViewerLoad;
        var viewer = harness.Model.Viewer;
        var reloads = 0;
        viewer.ReloadRequested += (_, _) => reloads++;

        // Ticked, but the question is cancelled: nothing goes.
        viewer.SelectedVersion = viewer.Versions.Single(v => v.Version == 2);
        harness.Confirmer.Answer = false;
        harness.Confirmer.OptionAnswer = true;
        Assert.False(await viewer.DeleteVersionAsync());
        Assert.Empty(harness.Store.DeletedVersions);

        harness.Confirmer.Answer = true;
        Assert.True(await viewer.DeleteVersionAsync());
        Assert.Equal("Delete all 4 old versions, keep only the current v5", harness.Confirmer.Options[^1]);
        Assert.Equal([1, 2, 3, 4], harness.Store.DeletedVersions.Select(d => d.Version).Order());
        Assert.StartsWith("v5 · current", Assert.Single(viewer.Versions).Label, StringComparison.Ordinal);
        Assert.Null(viewer.SelectedVersion!.Version);
        Assert.Equal("4 old versions were deleted; v5 stays.", viewer.Status);
        // The current version is untouched: the live page is not loaded again, the card keeps its version.
        Assert.Equal(0, reloads);
        Assert.Equal(5, harness.Feed.Find(id)!.Version);

        // One old version only: deleting it is the whole of "all old versions", so no tick box is offered.
        harness.Feed.Selected = harness.Feed.Find(SampleData.Id(2));
        await harness.Model.ViewerLoad;
        viewer.SelectedVersion = viewer.Versions.Single(v => v.Version == 1);
        var offered = harness.Confirmer.Options.Count;
        Assert.True(await viewer.DeleteVersionAsync());
        Assert.Equal(offered, harness.Confirmer.Options.Count);
        Assert.Equal((SampleData.Id(2), 1), harness.Store.DeletedVersions[^1]);
    }

    [Fact]
    public async Task A_blocked_navigation_is_noted_and_can_go_to_the_browser()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Store(2, clock), clock: clock);
        await harness.Model.InitializeAsync();
        harness.Feed.Selected = harness.Feed.Cards[0];
        await harness.Model.ViewerLoad;
        var viewer = harness.Model.Viewer;

        viewer.NoteBlocked(new Uri("https://example.org/away"));
        Assert.Equal("https://example.org/away", viewer.BlockedUrl);
        viewer.OpenBlockedInBrowser();
        Assert.Equal(["https://example.org/away"], harness.Browser.Opened);
        Assert.Null(viewer.BlockedUrl);

        viewer.NoteBlocked(new Uri("https://example.org/again"));
        harness.Feed.Selected = harness.Feed.Cards[1];
        await harness.Model.ViewerLoad;
        Assert.Null(viewer.BlockedUrl);
    }

    [Fact]
    public async Task A_draft_shows_its_live_folder_with_a_draft_label()
    {
        var clock = new FakeClock();
        using var harness = new Harness(SampleData.Showcase(clock), clock: clock);
        await harness.Model.InitializeAsync();

        harness.Feed.Selected = harness.Feed.Cards.Single(c => c.IsDraft);
        await harness.Model.ViewerLoad;

        Assert.True(harness.Model.Viewer.IsDraft);
        Assert.Equal(Strings.DraftVersionLabel, Assert.Single(harness.Model.Viewer.Versions).Label);
        Assert.Equal(new Uri(ContentUrls.For(SampleData.Id(4), null, "index.html", 39301)), harness.Model.Viewer.Url);
    }
}
