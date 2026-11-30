using Artefactus.Core.Storage;

namespace Artefactus.Core.Tests;

/// <summary>The owner removes one version: an old one simply goes, the current one gives way to the one before it.</summary>
public class VersionDeleteTests
{
    /// <summary>Versions v1..vN an hour apart; the page of each says its number.</summary>
    static async Task<string> PublishVersionsAsync(StoreHarness h, int count)
    {
        var created = await h.PublishedAsync(Html.Page("v1"));
        for (var v = 2; v <= count; v++)
        {
            h.Clock.Advance(TimeSpan.FromHours(1));
            await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Files: [new ArtifactFile("index.html", Html.Page("v" + v), null)]));
        }

        return created.Id;
    }

    static Task<PublishResult> PublishAsync(StoreHarness h, string id, string page) =>
        h.Store.UpdateAsync(new UpdateArtifactRequest(id, Files: [new ArtifactFile("index.html", Html.Page(page), null)]));

    static IEnumerable<string> Leftovers(StoreHarness h, string id) =>
        Directory.EnumerateFileSystemEntries(h.Paths.ArtifactFolder(id), ".tmp-*");

    [Fact]
    public async Task An_older_version_goes_for_good_and_the_rest_stays()
    {
        await using var h = await StoreHarness.OpenAsync();
        var id = await PublishVersionsAsync(h, 3);
        File.WriteAllText(h.Paths.Thumbnail(id, 2), "thumb");
        File.WriteAllText(h.Paths.Thumbnail(id, 3), "thumb");
        var before = (await h.Store.GetAsync(id))!.Summary;

        await h.Store.DeleteVersionAsync(id, 2);

        var details = (await h.Store.GetAsync(id))!;
        Assert.Equal([3, 1], details.Versions.Select(v => v.Version));
        Assert.Equal(3, details.Summary.CurrentVersion);
        Assert.Equal(before.PublishedAt, details.Summary.PublishedAt);
        Assert.False(File.Exists(h.Paths.VersionZip(id, 2)));
        Assert.False(File.Exists(h.Paths.Thumbnail(id, 2)));
        Assert.True(File.Exists(h.Paths.Thumbnail(id, 3)));
        Assert.Null(await h.ReadAsync(id, 2));
        Assert.Contains("v1", await h.ReadAsync(id, 1));
        Assert.Contains("v3", await h.ReadAsync(id));
        var change = Assert.Single(h.EventsOf(ArtifactChangeKind.VersionDeleted));
        Assert.Equal((id, 2), (change.Id, change.Version));

        var again = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.DeleteVersionAsync(id, 2));
        Assert.Equal(ArtefactusException.NotFound, again.Code);
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.DeleteVersionAsync(id, 9));
    }

    [Fact]
    public async Task Deleting_the_current_version_takes_the_artifact_back_to_the_one_before()
    {
        await using var h = await StoreHarness.OpenAsync();
        var id = await PublishVersionsAsync(h, 2);
        h.Clock.Advance(TimeSpan.FromHours(1));
        var other = (await h.PublishedAsync(Html.Page("other"))).Id;
        h.Clock.Advance(TimeSpan.FromHours(1));
        await PublishAsync(h, id, "v3");
        File.WriteAllText(h.Paths.Thumbnail(id, 3), "thumb");
        var second = (await h.Store.GetAsync(id))!.Versions.Single(v => v.Version == 2);
        Assert.Equal([id, other], (await h.Store.ListAsync(new ArtifactQuery())).Items.Select(i => i.Id));

        await h.Store.DeleteVersionAsync(id, 3);

        var details = (await h.Store.GetAsync(id))!;
        Assert.Equal(2, details.Summary.CurrentVersion);
        Assert.Equal([2, 1], details.Versions.Select(v => v.Version));
        Assert.Equal(second.CreatedAt, details.Summary.PublishedAt);
        Assert.Equal(second.SizeBytes, details.Summary.SizeBytes);
        Assert.True(details.Summary.Hot);
        // The page shown live is the one of v2 again, and the artifact stands in the feed where v2 had put it.
        Assert.Contains("v2", File.ReadAllText(Path.Combine(h.Working(id), "index.html")));
        Assert.Contains("v2", await h.ReadAsync(id));
        Assert.Equal([other, id], (await h.Store.ListAsync(new ArtifactQuery())).Items.Select(i => i.Id));
        Assert.False(File.Exists(h.Paths.VersionZip(id, 3)));
        Assert.False(File.Exists(h.Paths.Thumbnail(id, 3)));
        Assert.Empty(Leftovers(h, id));
        Assert.Equal(3, Assert.Single(h.EventsOf(ArtifactChangeKind.VersionDeleted)).Version);

        // The number of the removed version is never given again, not after a restart either.
        Assert.Equal(4, (await PublishAsync(h, id, "v4")).Version);
        await h.Store.DeleteVersionAsync(id, 4);
        await h.ReopenAsync();
        Assert.Equal([2, 1], (await h.Store.GetAsync(id))!.Versions.Select(v => v.Version));
        Assert.Equal(5, (await PublishAsync(h, id, "v5")).Version);
        Assert.Equal([5, 2, 1], (await h.Store.GetAsync(id))!.Versions.Select(v => v.Version));
    }

    [Fact]
    public async Task The_only_stored_version_cannot_be_deleted()
    {
        await using var h = await StoreHarness.OpenAsync(new ArtefactusSettings { KeepVersions = 1 });
        var single = (await h.PublishedAsync(Html.Page("single"))).Id;
        var refused = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.DeleteVersionAsync(single, 1));
        Assert.Equal(ArtefactusException.InvalidArgument, refused.Code);
        Assert.Contains("trash", refused.Hint, StringComparison.Ordinal);
        Assert.Contains("single", await h.ReadAsync(single));

        // Two versions, but retention already took the zip of the older one: nothing is left to go back to.
        var id = await PublishVersionsAsync(h, 2);
        await h.Store.RunOnceAsync();
        Assert.Equal([true, false], (await h.Store.GetAsync(id))!.Versions.Select(v => v.FileAvailable));
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.DeleteVersionAsync(id, 2));
        Assert.Equal(2, (await h.Store.GetAsync(id))!.Summary.CurrentVersion);

        // The line of the removed one can go from the list.
        await h.Store.DeleteVersionAsync(id, 1);
        Assert.Equal([2], (await h.Store.GetAsync(id))!.Versions.Select(v => v.Version));
        Assert.Empty(h.EventsOf(ArtifactChangeKind.Deleted));
    }

    [Fact]
    public async Task Changes_nobody_published_stay_in_the_working_folder()
    {
        await using var h = await StoreHarness.OpenAsync();
        var id = await PublishVersionsAsync(h, 2);
        h.Write(id, "index.html", Html.Page("work in progress"));

        await h.Store.DeleteVersionAsync(id, 2);

        Assert.Equal(1, (await h.Store.GetAsync(id))!.Summary.CurrentVersion);
        Assert.Contains("work in progress", File.ReadAllText(Path.Combine(h.Working(id), "index.html")));
        Assert.Empty(Leftovers(h, id));
        Assert.Equal(3, (await h.Store.PublishAsync(id)).Version);
    }

    [Fact]
    public async Task An_archived_artifact_goes_back_without_being_unpacked()
    {
        await using var h = await StoreHarness.OpenAsync(new ArtefactusSettings { ArchiveAfterDays = 14 });
        var id = await PublishVersionsAsync(h, 2);
        h.Clock.Advance(TimeSpan.FromDays(20));
        await h.Store.RunOnceAsync();
        Assert.False((await h.Store.GetAsync(id))!.Summary.Hot);
        Assert.False(Directory.Exists(h.Working(id)));

        await h.Store.DeleteVersionAsync(id, 2);

        var summary = (await h.Store.GetAsync(id))!.Summary;
        Assert.Equal(1, summary.CurrentVersion);
        Assert.False(summary.Hot);
        Assert.False(Directory.Exists(h.Working(id)));
        // Opening it unpacks the version it went back to.
        Assert.Contains("v1", await h.ReadAsync(id));
    }

    [Fact]
    public async Task A_zip_that_outlived_its_removal_goes_at_the_next_start()
    {
        await using var h = await StoreHarness.OpenAsync();
        var id = await PublishVersionsAsync(h, 3);
        var zip = h.Paths.VersionZip(id, 2);
        var copy = zip + ".kept";
        File.Copy(zip, copy);
        await h.Store.DeleteVersionAsync(id, 2);
        // As if the file had been in use when the version was removed.
        File.Move(copy, zip);

        await h.ReopenAsync();

        Assert.False(File.Exists(zip));
        Assert.Equal([3, 1], (await h.Store.GetAsync(id))!.Versions.Select(v => v.Version));
        Assert.Null(await h.ReadAsync(id, 2));
        Assert.Contains("v3", await h.ReadAsync(id));
    }

    [Fact]
    public async Task All_old_versions_go_at_once_and_the_current_one_stays()
    {
        await using var h = await StoreHarness.OpenAsync(new ArtefactusSettings { KeepVersions = 3 });
        var id = await PublishVersionsAsync(h, 5);
        // Retention has emptied v1 and v2 already; their lines are still listed.
        await h.Store.RunOnceAsync();
        Assert.Equal([true, true, true, false, false], (await h.Store.GetAsync(id))!.Versions.Select(v => v.FileAvailable));
        File.WriteAllText(h.Paths.Thumbnail(id, 4), "thumb");
        File.WriteAllText(h.Paths.Thumbnail(id, 5), "thumb");
        var before = (await h.Store.GetAsync(id))!.Summary;

        Assert.Equal(4, await h.Store.DeleteOldVersionsAsync(id));

        var details = (await h.Store.GetAsync(id))!;
        Assert.Equal([5], details.Versions.Select(v => v.Version));
        Assert.Equal((5, before.PublishedAt, true), (details.Summary.CurrentVersion, details.Summary.PublishedAt, details.Summary.Hot));
        Assert.Equal(["v0005.zip"], Directory.EnumerateFiles(h.Paths.VersionsFolder(id)).Select(Path.GetFileName));
        Assert.False(File.Exists(h.Paths.Thumbnail(id, 4)));
        Assert.True(File.Exists(h.Paths.Thumbnail(id, 5)));
        Assert.Contains("v5", await h.ReadAsync(id));
        Assert.Contains("v5", File.ReadAllText(Path.Combine(h.Working(id), "index.html")));
        Assert.Equal([1, 2, 3, 4], h.EventsOf(ArtifactChangeKind.VersionDeleted).Select(e => e.Version).Order());

        // Nothing is left to remove; the numbers are not used again.
        Assert.Equal(0, await h.Store.DeleteOldVersionsAsync(id));
        Assert.Equal(6, (await PublishAsync(h, id, "v6")).Version);
        await h.ReopenAsync();
        Assert.Equal([6, 5], (await h.Store.GetAsync(id))!.Versions.Select(v => v.Version));

        await h.Store.SoftDeleteAsync(id);
        var refused = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.DeleteOldVersionsAsync(id));
        Assert.Equal(ArtefactusException.InTrash, refused.Code);
        Assert.True(File.Exists(h.Paths.VersionZip(id, 5)));
    }

    [Fact]
    public async Task An_artifact_in_the_trash_keeps_its_versions()
    {
        await using var h = await StoreHarness.OpenAsync();
        var id = await PublishVersionsAsync(h, 2);
        await h.Store.SoftDeleteAsync(id);
        var refused = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.DeleteVersionAsync(id, 1));
        Assert.Equal(ArtefactusException.InTrash, refused.Code);
        Assert.True(File.Exists(h.Paths.VersionZip(id, 1)));
    }
}
