using Artefactus.Core.Storage;

namespace Artefactus.Core.Tests;

public class MaintenanceTests
{
    static async Task<string> PublishVersionsAsync(StoreHarness h, int count, TimeSpan? between = null)
    {
        var created = await h.PublishedAsync(Html.Page("v1"));
        for (var v = 2; v <= count; v++)
        {
            if (between is { } step) h.Clock.Advance(step);
            await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Files: [new ArtifactFile("index.html", Html.Page("v" + v), null)]));
        }

        return created.Id;
    }

    [Fact]
    public async Task Retention_by_count_keeps_the_newest_and_marks_the_rest()
    {
        await using var h = await StoreHarness.OpenAsync(new ArtefactusSettings { KeepVersions = 3 });
        var id = await PublishVersionsAsync(h, 5);
        File.WriteAllText(h.Paths.Thumbnail(id, 1), "thumb");
        File.WriteAllText(h.Paths.Thumbnail(id, 5), "thumb");

        await h.Store.RunOnceAsync();

        var versions = (await h.Store.GetAsync(id))!.Versions;
        Assert.Equal([5, 4, 3, 2, 1], versions.Select(v => v.Version));
        Assert.Equal([true, true, true, false, false], versions.Select(v => v.FileAvailable));
        Assert.Equal(-1, versions.Single(v => v.Version == 1).SizeBytes);
        Assert.False(File.Exists(h.Paths.VersionZip(id, 1)));
        Assert.False(File.Exists(h.Paths.VersionZip(id, 2)));
        Assert.True(File.Exists(h.Paths.VersionZip(id, 3)));
        Assert.False(File.Exists(h.Paths.Thumbnail(id, 1)));
        Assert.True(File.Exists(h.Paths.Thumbnail(id, 5)));
        Assert.Null(await h.ReadAsync(id, 1));
        Assert.Contains("v3", await h.ReadAsync(id, 3));
    }

    [Fact]
    public async Task Retention_by_age_never_removes_the_current_version()
    {
        await using var h = await StoreHarness.OpenAsync(new ArtefactusSettings { KeepVersionDays = 30 });
        var id = await PublishVersionsAsync(h, 3, TimeSpan.FromDays(10));
        h.Clock.Advance(TimeSpan.FromDays(15));

        await h.Store.RunOnceAsync();

        var versions = (await h.Store.GetAsync(id))!.Versions;
        Assert.Equal([true, true, false], versions.Select(v => v.FileAvailable));

        h.Clock.Advance(TimeSpan.FromDays(100));
        await h.Store.RunOnceAsync();
        versions = (await h.Store.GetAsync(id))!.Versions;
        Assert.Equal([true, false, false], versions.Select(v => v.FileAvailable));
        Assert.True(File.Exists(h.Paths.VersionZip(id, 3)));
    }

    [Fact]
    public async Task Retention_runs_in_the_background_after_a_publication()
    {
        await using var h = await StoreHarness.OpenAsync(new ArtefactusSettings { KeepVersions = 2 },
            new StoreOptions { WatchWorkingFolders = false, BackgroundRetention = true });
        var id = await PublishVersionsAsync(h, 4);
        await h.Store.WaitForBackgroundAsync();
        var versions = (await h.Store.GetAsync(id))!.Versions;
        Assert.Equal([true, true, false, false], versions.Select(v => v.FileAvailable));
    }

    [Fact]
    public async Task Cold_artifacts_are_archived_and_unpacked_on_open()
    {
        await using var h = await StoreHarness.OpenAsync(new ArtefactusSettings { ArchiveAfterDays = 14 });
        var created = await h.PublishedAsync(Html.Page("Cold"));
        h.Clock.Advance(TimeSpan.FromDays(10));
        await h.Store.RunOnceAsync();
        Assert.True((await h.Store.GetAsync(created.Id))!.Summary.Hot);

        h.Clock.Advance(TimeSpan.FromDays(5));
        await h.Store.RunOnceAsync();
        var cold = (await h.Store.GetAsync(created.Id))!.Summary;
        Assert.False(cold.Hot);
        Assert.False(Directory.Exists(h.Working(created.Id)));
        Assert.Single(h.EventsOf(ArtifactChangeKind.Archived));
        Assert.Empty(Directory.EnumerateFileSystemEntries(h.Paths.ArtifactFolder(created.Id), ".tmp-*"));

        // A version host and the agents' reads never unpack.
        Assert.Contains("Cold", await h.ReadAsync(created.Id, 1));
        var read = await h.Store.ReadFileAsync(created.Id, null, "");
        Assert.NotNull(read);
        read.Content.Dispose();
        Assert.Equal(["index.html"], (await h.Store.ListFilesAsync(created.Id))!.Select(f => f.Path));
        Assert.False((await h.Store.GetAsync(created.Id))!.Summary.Hot);

        // The viewer opens the working copy: it is unpacked.
        Assert.Contains("Cold", await h.ReadAsync(created.Id));
        Assert.True((await h.Store.GetAsync(created.Id))!.Summary.Hot);
        Assert.True(File.Exists(Path.Combine(h.Working(created.Id), "index.html")));
        Assert.Single(h.EventsOf(ArtifactChangeKind.Unarchived));

        // Freshly unpacked: not archived again at once.
        await h.Store.RunOnceAsync();
        Assert.True((await h.Store.GetAsync(created.Id))!.Summary.Hot);
    }

    [Fact]
    public async Task Edit_unpacks_an_archived_artifact()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("Edit me"));
        h.Clock.Advance(TimeSpan.FromDays(30));
        await h.Store.RunOnceAsync();
        Assert.False((await h.Store.GetAsync(created.Id))!.Summary.Hot);

        var path = await h.Store.OpenForEditAsync(created.Id);
        Assert.True(File.Exists(Path.Combine(path, "index.html")));
        h.Write(created.Id, "index.html", Html.Page("Edited"));
        var result = await h.Store.PublishAsync(created.Id);
        Assert.Equal(2, result.Version);
    }

    [Fact]
    public async Task Unpublished_edits_block_archiving()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("Busy"));
        h.Write(created.Id, "index.html", Html.Page("Changed but not published"));
        h.Clock.Advance(TimeSpan.FromDays(60));
        await h.Store.RunOnceAsync();
        Assert.True((await h.Store.GetAsync(created.Id))!.Summary.Hot);
        Assert.Contains("Changed", await h.ReadAsync(created.Id));
    }

    [Fact]
    public async Task Publishing_an_archived_artifact_without_changes_is_a_no_op()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("Quiet"));
        h.Clock.Advance(TimeSpan.FromDays(30));
        await h.Store.RunOnceAsync();
        var result = await h.Store.PublishAsync(created.Id);
        Assert.Equal(1, result.Version);
        Assert.NotEmpty(result.Warnings);
    }

    [Fact]
    public async Task Empty_old_drafts_go_to_the_trash_and_drafts_with_files_stay()
    {
        await using var h = await StoreHarness.OpenAsync();
        var empty = await h.DraftAsync("empty");
        var busy = await h.DraftAsync("busy");
        h.Write(busy, "index.html", Html.Page("wip"));
        h.Clock.Advance(TimeSpan.FromHours(23));
        await h.Store.RunOnceAsync();
        Assert.Null((await h.Store.GetAsync(empty))!.Summary.DeletedAt);

        h.Clock.Advance(TimeSpan.FromHours(2));
        await h.Store.RunOnceAsync();
        Assert.NotNull((await h.Store.GetAsync(empty))!.Summary.DeletedAt);
        var draft = (await h.Store.GetAsync(busy))!.Summary;
        Assert.Null(draft.DeletedAt);
        Assert.Equal(ArtifactState.Draft, draft.State);
        Assert.Equal(0, draft.CurrentVersion);
    }

    [Fact]
    public async Task Old_trash_is_purged()
    {
        await using var h = await StoreHarness.OpenAsync(new ArtefactusSettings { TrashDays = 30 });
        var created = await h.PublishedAsync(Html.Page("Trash"));
        File.WriteAllText(h.Paths.Thumbnail(created.Id, 1), "thumb");
        await h.Store.SoftDeleteAsync(created.Id);
        h.Clock.Advance(TimeSpan.FromDays(29));
        await h.Store.RunOnceAsync();
        Assert.NotNull(await h.Store.GetAsync(created.Id));

        h.Clock.Advance(TimeSpan.FromDays(2));
        await h.Store.RunOnceAsync();
        Assert.Null(await h.Store.GetAsync(created.Id));
        Assert.False(Directory.Exists(h.Paths.ArtifactFolder(created.Id)));
        Assert.False(File.Exists(h.Paths.Thumbnail(created.Id, 1)));
        Assert.Single(h.EventsOf(ArtifactChangeKind.Purged));
    }
}
