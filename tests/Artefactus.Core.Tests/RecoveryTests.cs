using Artefactus.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Artefactus.Core.Tests;

public class RecoveryTests
{
    [Theory]
    [InlineData("snapshot")]
    [InlineData("zip")]
    [InlineData("move")]
    public async Task A_crash_before_the_commit_leaves_the_previous_version_current(string step)
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("v1"));
        h.Write(created.Id, "index.html", Html.Page("v2"));
        h.Store.Hooks.Step = s =>
        {
            if (s == step) throw new SimulatedCrashException(s);
        };
        await Assert.ThrowsAsync<SimulatedCrashException>(() => h.Store.PublishAsync(created.Id));

        await h.ReopenAsync();

        var details = (await h.Store.GetAsync(created.Id))!;
        Assert.Equal(1, details.Summary.CurrentVersion);
        Assert.Single(details.Versions);
        Assert.False(File.Exists(h.Paths.VersionZip(created.Id, 2)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(h.Paths.ArtifactFolder(created.Id), ".tmp-*"));
        Assert.Contains("v2", await h.ReadAsync(created.Id));

        var retry = await h.Store.PublishAsync(created.Id);
        Assert.Equal(2, retry.Version);
        Assert.Contains("v2", await h.ReadAsync(created.Id, 2));
    }

    [Fact]
    public async Task A_crash_after_the_commit_only_leaves_a_snapshot_to_remove()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("v1"));
        h.Write(created.Id, "index.html", Html.Page("v2"));
        h.Store.Hooks.Step = s =>
        {
            if (s == "commit") throw new SimulatedCrashException(s);
        };
        await Assert.ThrowsAsync<SimulatedCrashException>(() => h.Store.PublishAsync(created.Id));
        Assert.True(Directory.Exists(Path.Combine(h.Paths.ArtifactFolder(created.Id), ".tmp-v0002")));

        await h.ReopenAsync();
        Assert.Equal(2, (await h.Store.GetAsync(created.Id))!.Summary.CurrentVersion);
        Assert.Empty(Directory.EnumerateFileSystemEntries(h.Paths.ArtifactFolder(created.Id), ".tmp-*"));
    }

    [Fact]
    public async Task A_missing_current_zip_is_rebuilt_from_an_unchanged_working_folder()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("rebuild"));
        File.Delete(h.Paths.VersionZip(created.Id, 1));
        await h.ReopenAsync();
        Assert.True(File.Exists(h.Paths.VersionZip(created.Id, 1)));
        Assert.Contains("rebuild", await h.ReadAsync(created.Id, 1));
        Assert.Equal(1, (await h.Store.GetAsync(created.Id))!.Summary.CurrentVersion);
    }

    [Fact]
    public async Task A_missing_current_zip_with_changed_files_rolls_back_to_the_previous_version()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("v1"));
        await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Files: [new ArtifactFile("index.html", Html.Page("v2"), null)]));
        File.Delete(h.Paths.VersionZip(created.Id, 2));
        h.Write(created.Id, "index.html", Html.Page("v3 work"));

        await h.ReopenAsync();
        var details = (await h.Store.GetAsync(created.Id))!;
        Assert.Equal(1, details.Summary.CurrentVersion);
        Assert.Equal([1], details.Versions.Select(v => v.Version));
        Assert.Contains("v3 work", await h.ReadAsync(created.Id));
        Assert.Equal(2, (await h.Store.PublishAsync(created.Id)).Version);
    }

    [Fact]
    public async Task A_single_version_without_its_zip_becomes_a_draft_again()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("v1"));
        File.Delete(h.Paths.VersionZip(created.Id, 1));
        h.Write(created.Id, "index.html", Html.Page("changed"));
        await h.ReopenAsync();
        var summary = (await h.Store.GetAsync(created.Id))!.Summary;
        Assert.Equal(ArtifactState.Draft, summary.State);
        Assert.Equal(0, summary.CurrentVersion);
        Assert.Null(summary.PublishedAt);
        Assert.Equal(1, (await h.Store.PublishAsync(created.Id)).Version);
    }

    [Fact]
    public async Task The_hot_flag_follows_the_working_folder_after_a_restart()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("hot"));
        Directory.Delete(h.Working(created.Id), recursive: true);
        await h.ReopenAsync();
        Assert.False((await h.Store.GetAsync(created.Id))!.Summary.Hot);
        Assert.Contains("hot", await h.ReadAsync(created.Id));
        Assert.True((await h.Store.GetAsync(created.Id))!.Summary.Hot);

        h.Clock.Advance(TimeSpan.FromDays(30));
        await h.Store.RunOnceAsync();
        Directory.CreateDirectory(h.Working(created.Id));
        File.WriteAllText(Path.Combine(h.Working(created.Id), "index.html"), Html.Page("restored by hand"));
        await h.ReopenAsync();
        Assert.True((await h.Store.GetAsync(created.Id))!.Summary.Hot);
    }

    [Fact]
    public async Task Lost_old_zips_are_marked_and_stray_zips_removed()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("v1"));
        await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Files: [new ArtifactFile("index.html", Html.Page("v2"), null)]));
        File.Delete(h.Paths.VersionZip(created.Id, 1));
        File.Copy(h.Paths.VersionZip(created.Id, 2), h.Paths.VersionZip(created.Id, 9));
        await h.ReopenAsync();
        var versions = (await h.Store.GetAsync(created.Id))!.Versions;
        Assert.Equal([true, false], versions.Select(v => v.FileAvailable));
        Assert.False(File.Exists(h.Paths.VersionZip(created.Id, 9)));
    }

    [Fact]
    public async Task Folders_without_a_row_are_left_alone()
    {
        await using var h = await StoreHarness.OpenAsync();
        var orphan = Path.Combine(h.Paths.Store, Ulid.New().ToString(), "current");
        Directory.CreateDirectory(orphan);
        File.WriteAllText(Path.Combine(orphan, "index.html"), "keep");
        await h.ReopenAsync();
        Assert.True(File.Exists(Path.Combine(orphan, "index.html")));
    }

    [Fact]
    public async Task Concurrent_publications_of_one_artifact_are_serialized()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("v1"));
        var updates = Enumerable.Range(0, 8).Select(i => h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id,
            Files: [new ArtifactFile("index.html", Html.Page("parallel " + i), null), new ArtifactFile($"part{i}.txt", "x", null)])));
        var results = await Task.WhenAll(updates);
        Assert.Equal(Enumerable.Range(2, 8), results.Select(r => r.Version).Order());
        var details = (await h.Store.GetAsync(created.Id))!;
        Assert.Equal(9, details.Summary.CurrentVersion);
        Assert.Equal(9, details.Versions.Count);
        Assert.All(details.Versions, v => Assert.True(File.Exists(h.Paths.VersionZip(created.Id, v.Version))));
        Assert.Empty(Directory.EnumerateFileSystemEntries(h.Paths.ArtifactFolder(created.Id), ".tmp-*"));

        var draft = await h.DraftAsync();
        h.Write(draft, "index.html", Html.Page("same"));
        var same = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => h.Store.PublishAsync(draft)));
        Assert.All(same, r => Assert.Equal(1, r.Version));
    }

    [Fact]
    public async Task Reopening_an_existing_database_keeps_everything()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("persist"), project: "p", category: "c", tags: ["t"]);
        await h.ReopenAsync();
        var summary = (await h.Store.GetAsync(created.Id))!.Summary;
        Assert.Equal("p", summary.Project);
        Assert.Equal("c", summary.CategoryName);
        Assert.Equal(["t"], summary.Tags);
        using var connection = h.Store.Database.Connect();
        Assert.Equal(ArtifactDatabase.SchemaVersion, ArtifactDatabase.ReadUserVersion(connection));
        Assert.NotNull(Sql.Command(connection, null, "SELECT value FROM meta WHERE key = 'node_id'").Text());
    }

    [Fact]
    public async Task A_database_from_a_newer_build_is_refused()
    {
        using var root = new TestRoot();
        Directory.CreateDirectory(root.Paths.Root);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = root.Paths.Database, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99;";
            command.ExecuteNonQuery();
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => ArtifactStore.OpenAsync(root.Paths, new MemorySettings(), new ManualClock()));
    }

    [Fact]
    public async Task A_database_of_0_1_38_gets_the_headline_and_the_removed_versions_and_keeps_its_rows()
    {
        using var root = new TestRoot();
        Directory.CreateDirectory(root.Paths.Root);
        var id = Ulid.New().ToString();
        // The file as 0.1.38 left it: schema version 1, one draft.
        var old = ArtifactDatabase.Open(root.Paths.Database, [ArtifactDatabase.Migrations[0]]);
        using (var connection = old.Connect())
        {
            Assert.Equal(1, ArtifactDatabase.ReadUserVersion(connection));
            Sql.Command(connection, null, """
                    INSERT INTO artifacts(id, title, description, source, state, created_at, updated_at, sort_at)
                    VALUES(@id, 'Made before headlines', 'An old text.', 'mcp', 'draft', @now, @now, @now)
                    """).With("@id", id).With("@now", "2026-11-27T10:00:00.000Z").Execute();
        }

        using var store = await ArtifactStore.OpenAsync(root.Paths, new MemorySettings(), new ManualClock());

        var summary = (await store.GetAsync(id))!.Summary;
        Assert.Equal("Made before headlines", summary.Title);
        Assert.Equal("An old text.", summary.Description);
        Assert.Null(summary.Headline);
        using (var connection = store.Database.Connect())
            Assert.Equal(ArtifactDatabase.SchemaVersion, ArtifactDatabase.ReadUserVersion(connection));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(root.Paths.Root, "backups"), "artefactus-before-upgrade-from-v1-*.db"));

        await store.UpdateAsync(new UpdateArtifactRequest(id, Headline: "Old"));
        Assert.Equal("Old", (await store.GetAsync(id))!.Summary.Headline);
    }

    [Fact]
    public async Task A_new_schema_step_migrates_an_existing_database_and_keeps_a_copy()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("migrate"));
        h.Store.Dispose();

        var next = ArtifactDatabase.SchemaVersion + 1;
        var steps = ArtifactDatabase.Migrations.Concat([new Migration(next, "ALTER TABLE artifacts ADD COLUMN pinned INTEGER NOT NULL DEFAULT 0;")]).ToList();
        var database = ArtifactDatabase.Open(h.Paths.Database, steps);
        using (var connection = database.Connect())
        {
            Assert.Equal(next, ArtifactDatabase.ReadUserVersion(connection));
            Assert.Equal(0, Sql.Command(connection, null, "SELECT pinned FROM artifacts WHERE id = @id").With("@id", created.Id).Number());
            Assert.Equal("Page", Sql.Command(connection, null, "SELECT title FROM artifacts WHERE id = @id").With("@id", created.Id).Text());
        }

        Assert.Single(Directory.EnumerateFiles(Path.Combine(h.Paths.Root, "backups"),
            $"artefactus-before-upgrade-from-v{ArtifactDatabase.SchemaVersion}-*.db"));
        // This build does not know that version, so the upgraded file is refused rather than misread.
        await Assert.ThrowsAsync<InvalidOperationException>(() => h.ReopenAsync());
    }
}
