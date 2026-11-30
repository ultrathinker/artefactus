using System.IO.Compression;

namespace Artefactus.Core.Tests;

public class LifecycleTests
{
    [Fact]
    public async Task Draft_write_publish_edit_publish_keeps_both_versions()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.Store.CreateAsync(new CreateArtifactRequest("Quarterly report", Project: "alpha", Author: "Codex"));
        Assert.Equal(ArtifactState.Draft, created.State);
        Assert.Equal(0, created.Version);
        Assert.True(Directory.Exists(created.WorkingPath));
        Assert.Equal(h.Working(created.Id), created.WorkingPath);

        h.Write(created.Id, "index.html", Html.Page("Q1", "<img src=\"img/a.png\">"));
        h.Write(created.Id, "img/a.png", "png");
        var first = await h.Store.PublishAsync(created.Id, "first");
        Assert.Equal(1, first.Version);
        Assert.Empty(first.Warnings);
        Assert.True(File.Exists(h.Paths.VersionZip(created.Id, 1)));

        var path = await h.Store.OpenForEditAsync(created.Id);
        Assert.Equal(created.WorkingPath, path);
        h.Write(created.Id, "index.html", Html.Page("Q1 v2"));
        var second = await h.Store.PublishAsync(created.Id, "second", "Claude Code");
        Assert.Equal(2, second.Version);

        var details = await h.Store.GetAsync(created.Id);
        Assert.NotNull(details);
        Assert.Equal(ArtifactState.Published, details.Summary.State);
        Assert.Equal(2, details.Summary.CurrentVersion);
        Assert.Equal("Codex", details.Summary.Author);
        Assert.False(details.Summary.Seen);
        Assert.Equal([2, 1], details.Versions.Select(v => v.Version));
        Assert.Equal("second", details.Versions[0].Note);
        Assert.Equal("Claude Code", details.Versions[0].Author);
        Assert.Equal("Codex", details.Versions[1].Author);
        Assert.All(details.Versions, v => Assert.True(v.FileAvailable));
        Assert.All(details.Versions, v => Assert.Equal("index.html", v.Entry));
        Assert.NotEqual(details.Versions[0].Sha256, details.Versions[1].Sha256);

        Assert.Contains("Q1 v2", await h.ReadAsync(created.Id));
        Assert.Contains("<title>Q1</title>", await h.ReadAsync(created.Id, 1));
        Assert.Equal("png", await h.ReadAsync(created.Id, 1, "img/a.png"));
        Assert.Null(await h.ReadAsync(created.Id, 2, "img/missing.png"));

        var published = h.EventsOf(ArtifactChangeKind.Published);
        Assert.Equal([1, 2], published.Select(e => e.Version));
        Assert.Single(h.EventsOf(ArtifactChangeKind.DraftCreated));
    }

    [Fact]
    public async Task Publishing_without_changes_makes_no_new_version()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("Same"));
        var again = await h.Store.PublishAsync(created.Id);
        Assert.Equal(1, again.Version);
        Assert.Contains(again.Warnings, w => w.Contains("Nothing changed", StringComparison.Ordinal));
        Assert.Single((await h.Store.GetAsync(created.Id))!.Versions);
    }

    [Fact]
    public async Task Inline_files_publish_at_once_and_warn_about_problems()
    {
        await using var h = await StoreHarness.OpenAsync();
        var html = """
            <!doctype html><html><head>
            <script src="https://cdn.jsdelivr.net/npm/chart.js@4.4.0/dist/chart.umd.min.js"></script>
            <script src="https://evil.example.com/x.js"></script>
            <link rel="stylesheet" href="style.css">
            <link rel="stylesheet" href="/_kit/artefactus/artefactus.css">
            </head><body>
            <img src="file:///C:/Users/someone/pic.png"><img src="D:\pics\a.png"><a href="missing.html">x</a>
            <a href="#top">top</a><a href="https://example.com">ext</a><img src="data:image/png;base64,AAAA">
            </body></html>
            """;
        var result = await h.Store.CreateAsync(new CreateArtifactRequest("Inline", Files:
        [
            new ArtifactFile("index.html", html, null),
            new ArtifactFile("style.css", "body{background:url('img/bg.png')}", null),
            new ArtifactFile("data/bin.dat", null, [1, 2, 3]),
        ]));
        Assert.Equal(ArtifactState.Published, result.State);
        Assert.Equal(1, result.Version);
        var warnings = string.Join("\n", result.Warnings);
        Assert.Contains("no <title>", warnings, StringComparison.Ordinal);
        Assert.Contains("file://", warnings, StringComparison.Ordinal);
        Assert.Contains("Absolute drive paths", warnings, StringComparison.Ordinal);
        Assert.Contains("Scripts load from evil.example.com;", warnings, StringComparison.Ordinal);
        Assert.Contains("missing.html", warnings, StringComparison.Ordinal);
        Assert.Contains("img/bg.png", warnings, StringComparison.Ordinal);
        Assert.DoesNotContain("style.css (in", warnings, StringComparison.Ordinal);
        Assert.DoesNotContain("/_kit/artefactus/artefactus.css", warnings, StringComparison.Ordinal);

        var bytes = await h.Store.OpenContentAsync(result.Id, 1, "data/bin.dat");
        Assert.NotNull(bytes);
        using (bytes.Content)
        {
            Assert.Equal(3, bytes.Length);
            Assert.True(bytes.Immutable);
            Assert.Equal("application/octet-stream", bytes.ContentType);
        }
    }

    [Fact]
    public async Task Links_built_by_scripts_or_hidden_in_comments_are_not_checked()
    {
        await using var h = await StoreHarness.OpenAsync();
        var html = Html.Page("Scripted",
            "<!-- <img src=\"gone.png\"> --><script>a.href = 'missing.html'; s.replace(/x/, \"$2\"); el.innerHTML = '<img src=\"nope.png\">';</script>" +
            "<script src=\"lib/missing.js\"></script>");
        var result = await h.PublishedAsync(html);
        var warning = Assert.Single(result.Warnings);
        Assert.Contains("lib/missing.js", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("gone.png", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("missing.html", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("nope.png", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_clean_page_has_no_warnings_and_html_gets_utf8_type()
    {
        await using var h = await StoreHarness.OpenAsync();
        var result = await h.PublishedAsync(Html.Page("Clean"));
        Assert.Empty(result.Warnings);
        var file = await h.Store.OpenContentAsync(result.Id, null, "");
        Assert.NotNull(file);
        using (file.Content)
        {
            Assert.Equal("text/html; charset=utf-8", file.ContentType);
            Assert.False(file.Immutable);
        }
    }

    [Fact]
    public async Task Entry_falls_back_to_the_only_page_or_is_refused()
    {
        await using var h = await StoreHarness.OpenAsync();
        var single = await h.Store.CreateAsync(new CreateArtifactRequest("One page", Files: [new ArtifactFile("report.html", Html.Page("R"), null)]));
        Assert.Equal("report.html", (await h.Store.GetAsync(single.Id))!.Summary.Entry);

        var error = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(new CreateArtifactRequest("Two pages", Files:
        [
            new ArtifactFile("a.html", Html.Page("A"), null),
            new ArtifactFile("b.html", Html.Page("B"), null),
        ])));
        Assert.Equal(ArtefactusException.InvalidArgument, error.Code);

        var explicitEntry = await h.Store.CreateAsync(new CreateArtifactRequest("Explicit", Entry: "b.html", Files:
        [
            new ArtifactFile("a.html", Html.Page("A"), null),
            new ArtifactFile("b.html", Html.Page("B"), null),
        ]));
        Assert.Contains("<title>B</title>", await h.ReadAsync(explicitEntry.Id));

        var draft = await h.DraftAsync();
        h.Write(draft, "page.html", Html.Page("P"));
        var published = await h.Store.PublishAsync(draft);
        Assert.Contains(published.Warnings, w => w.Contains("page.html is the start page", StringComparison.Ordinal));

        var empty = await h.DraftAsync();
        var refused = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.PublishAsync(empty));
        Assert.Contains("empty", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_changes_metadata_and_files_with_or_without_replace_all()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.Store.CreateAsync(new CreateArtifactRequest("Old", Project: "p1", Tags: ["a"], Files:
        [
            new ArtifactFile("index.html", Html.Page("v1"), null),
            new ArtifactFile("extra.txt", "keep", null),
        ]));

        var meta = await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Title: "New", Description: "about", Project: "",
            Category: "Reports", Tags: ["B", "c"]));
        Assert.Equal(1, meta.Version);
        var summary = (await h.Store.GetAsync(created.Id))!.Summary;
        Assert.Equal("New", summary.Title);
        Assert.Equal("about", summary.Description);
        Assert.Null(summary.Project);
        Assert.Equal("Reports", summary.CategoryName);
        Assert.Equal(["b", "c"], summary.Tags);
        Assert.Single(h.EventsOf(ArtifactChangeKind.MetadataChanged));
        Assert.Single(h.EventsOf(ArtifactChangeKind.CategoriesChanged));

        var partial = await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Files: [new ArtifactFile("index.html", Html.Page("v2"), null)],
            Note: "partial"));
        Assert.Equal(2, partial.Version);
        Assert.Equal("keep", await h.ReadAsync(created.Id, 2, "extra.txt"));

        var replaced = await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id,
            Files: [new ArtifactFile("index.html", Html.Page("v3"), null)], ReplaceAll: true));
        Assert.Equal(3, replaced.Version);
        Assert.Null(await h.ReadAsync(created.Id, 3, "extra.txt"));
        Assert.False(File.Exists(Path.Combine(h.Working(created.Id), "extra.txt")));
        Assert.Equal("keep", await h.ReadAsync(created.Id, 1, "extra.txt"));

        var entry = await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id,
            Files: [new ArtifactFile("main.html", Html.Page("main"), null)], Entry: "main.html"));
        Assert.Equal(4, entry.Version);
        var details = (await h.Store.GetAsync(created.Id))!;
        Assert.Equal("main.html", details.Summary.Entry);
        Assert.Equal("main.html", details.Versions[0].Entry);
        Assert.Equal("index.html", details.Versions[1].Entry);
        Assert.Contains("<title>v3</title>", await h.ReadAsync(created.Id, 3));
        Assert.Contains("<title>main</title>", await h.ReadAsync(created.Id, 4));

        await Assert.ThrowsAsync<ArtefactusException>(() =>
            h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Files: [], ReplaceAll: true)));
    }

    [Fact]
    public async Task Client_id_makes_create_idempotent_and_refuses_other_content()
    {
        await using var h = await StoreHarness.OpenAsync();
        var id = Ulid.New().ToString();
        var request = new CreateArtifactRequest("Retry", Id: id.ToLowerInvariant(), Files: [new ArtifactFile("index.html", Html.Page("R"), null)]);
        var first = await h.Store.CreateAsync(request);
        var second = await h.Store.CreateAsync(request);
        Assert.Equal(id, first.Id);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, second.Version);
        Assert.Single((await h.Store.ListAsync(new ArtifactQuery())).Items);

        var other = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(request with { Title = "Other" }));
        Assert.Equal(ArtefactusException.Conflict, other.Code);

        var invalid = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(request with { Id = "not-a-ulid" }));
        Assert.Equal(ArtefactusException.InvalidArgument, invalid.Code);
        var alias = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(request with { Id = "0" + new string('I', 25) }));
        Assert.Equal(ArtefactusException.InvalidArgument, alias.Code);
    }

    [Fact]
    public async Task A_retry_of_a_create_whose_artifact_is_in_the_trash_is_refused()
    {
        await using var h = await StoreHarness.OpenAsync();
        var request = new CreateArtifactRequest("Retry", Id: Ulid.New().ToString(), Files: [new ArtifactFile("index.html", Html.Page("R"), null)]);
        var created = await h.Store.CreateAsync(request);
        await h.Store.SoftDeleteAsync(created.Id);

        var retry = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(request));
        Assert.Equal(ArtefactusException.InTrash, retry.Code);
        Assert.Contains("different id", retry.Hint, StringComparison.Ordinal);
        Assert.NotNull((await h.Store.GetAsync(created.Id))!.Summary.DeletedAt);
        Assert.Empty((await h.Store.ListAsync(new ArtifactQuery())).Items);
    }

    [Fact]
    public async Task A_failed_entry_change_leaves_the_artifact_viewable()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.Store.CreateAsync(new CreateArtifactRequest("Two pages", Files:
        [
            new ArtifactFile("index.html", Html.Page("main"), null),
            new ArtifactFile("other.html", Html.Page("other"), null),
        ]));

        var refused = await Assert.ThrowsAsync<ArtefactusException>(() =>
            h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Entry: "new.html")));
        Assert.Equal(ArtefactusException.InvalidArgument, refused.Code);
        Assert.Contains("new.html", refused.Message, StringComparison.Ordinal);

        var details = (await h.Store.GetAsync(created.Id))!;
        Assert.Equal("index.html", details.Summary.Entry);
        Assert.Equal(1, details.Summary.CurrentVersion);
        Assert.Contains("<title>main</title>", await h.ReadAsync(created.Id));
        Assert.Equal(1, (await h.Store.PublishAsync(created.Id)).Version);

        // Even with a single other page the explicit request is not swapped for a guess.
        var draft = await h.DraftAsync();
        h.Write(draft, "only.html", Html.Page("only"));
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.UpdateAsync(new UpdateArtifactRequest(draft, Entry: "missing.html")));
        Assert.Equal("index.html", (await h.Store.GetAsync(draft))!.Summary.Entry);

        var moved = await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Entry: "other.html", Note: "other page first"));
        Assert.Equal(2, moved.Version);
        Assert.Equal("other.html", (await h.Store.GetAsync(created.Id))!.Summary.Entry);
        Assert.Contains("<title>other</title>", await h.ReadAsync(created.Id));
    }

    [Fact]
    public async Task Tags_and_limits_are_enforced()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.Store.CreateAsync(new CreateArtifactRequest("  Tags  ", Tags: [" Foo ", "foo", "BAR", " "]));
        var summary = (await h.Store.GetAsync(created.Id))!.Summary;
        Assert.Equal("Tags", summary.Title);
        Assert.Equal(["bar", "foo"], summary.Tags);

        await Assert.ThrowsAsync<ArtefactusException>(() =>
            h.Store.CreateAsync(new CreateArtifactRequest("t", Tags: Enumerable.Range(0, 21).Select(i => "t" + i).ToList())));
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(new CreateArtifactRequest("t", Tags: [new string('x', 41)])));
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(new CreateArtifactRequest(new string('x', 201))));
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(new CreateArtifactRequest("   ")));
        await Assert.ThrowsAsync<ArtefactusException>(() =>
            h.Store.CreateAsync(new CreateArtifactRequest("t", Description: new string('x', 2001))));
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.PublishAsync(created.Id, new string('n', 501)));

        var tooMany = Enumerable.Range(0, 2001).Select(i => new ArtifactFile($"f{i}.txt", "x", null)).ToList();
        var count = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(new CreateArtifactRequest("many", Files: tooMany)));
        Assert.Equal(ArtefactusException.TooLarge, count.Code);

        var big = new byte[StoreLimits.MaxArtifactBytes + 1];
        var size = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(new CreateArtifactRequest("big", Files:
            [new ArtifactFile("index.html", Html.Page("b"), null), new ArtifactFile("big.bin", null, big)])));
        Assert.Equal(ArtefactusException.TooLarge, size.Code);

        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(new CreateArtifactRequest("both", Files:
            [new ArtifactFile("index.html", "x", [1])])));
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(new CreateArtifactRequest("dup", Files:
            [new ArtifactFile("index.html", "x", null), new ArtifactFile("INDEX.html", "y", null)])));
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(new CreateArtifactRequest("file and folder", Files:
            [new ArtifactFile("index.html", "x", null), new ArtifactFile("a", "y", null), new ArtifactFile("a/b.txt", "z", null)])));
    }

    [Fact]
    public async Task Too_many_files_in_the_working_folder_are_refused_at_publish()
    {
        await using var h = await StoreHarness.OpenAsync();
        var id = await h.DraftAsync();
        h.Write(id, "index.html", Html.Page("x"));
        for (var i = 0; i < StoreLimits.MaxFiles; i++) h.Write(id, $"d/{i}.txt", "x");
        var error = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.PublishAsync(id));
        Assert.Equal(ArtefactusException.TooLarge, error.Code);
        Assert.Empty(Directory.EnumerateFileSystemEntries(h.Paths.ArtifactFolder(id), ".tmp-*"));
        Assert.Equal(0, (await h.Store.GetAsync(id))!.Summary.CurrentVersion);
    }

    [Fact]
    public async Task Mark_seen_sets_opened_and_publish_resets_seen()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("Seen"));
        h.Clock.Advance(TimeSpan.FromMinutes(5));
        await h.Store.MarkSeenAsync(created.Id);
        var seen = (await h.Store.GetAsync(created.Id))!.Summary;
        Assert.True(seen.Seen);
        Assert.Equal(h.Clock.UtcNow, seen.OpenedAt);
        Assert.Single(h.EventsOf(ArtifactChangeKind.Seen));

        await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Files: [new ArtifactFile("index.html", Html.Page("Seen 2"), null)]));
        Assert.False((await h.Store.GetAsync(created.Id))!.Summary.Seen);
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.MarkSeenAsync(Ulid.New().ToString()));
    }

    [Fact]
    public async Task Published_event_is_raised_after_the_commit()
    {
        await using var h = await StoreHarness.OpenAsync();
        var observed = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Store.Changed += (_, change) =>
        {
            if (change.Kind != ArtifactChangeKind.Published) return;
            _ = Task.Run(async () =>
            {
                var details = await h.Store.GetAsync(change.Id!);
                observed.TrySetResult(details!.Summary.CurrentVersion);
            });
        };
        var created = await h.PublishedAsync(Html.Page("E"));
        Assert.Equal(created.Version, await observed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Version_zip_holds_exactly_the_files_with_forward_slashes()
    {
        await using var h = await StoreHarness.OpenAsync();
        var id = await h.DraftAsync();
        h.Write(id, "index.html", Html.Page("Z"));
        h.Write(id, "a/b/c.txt", "c");
        h.Write(id, "Thumbs.db", "shell");
        await h.Store.PublishAsync(id);
        using var zip = ZipFile.OpenRead(h.Paths.VersionZip(id, 1));
        Assert.Equal(["a/b/c.txt", "index.html"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        var files = await h.Store.ListFilesAsync(id, 1);
        Assert.NotNull(files);
        Assert.Equal(2, files.Count);
    }
}
