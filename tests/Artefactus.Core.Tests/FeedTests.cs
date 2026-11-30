namespace Artefactus.Core.Tests;

public class FeedTests
{
    [Fact]
    public async Task The_feed_pages_newest_first_with_a_cursor()
    {
        await using var h = await StoreHarness.OpenAsync();
        var ids = new List<string>();
        for (var i = 0; i < 7; i++)
        {
            ids.Add((await h.PublishedAsync(Html.Page("p" + i), "Page " + i)).Id);
            h.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        var seen = new List<string>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await h.Store.ListAsync(new ArtifactQuery(Limit: 3, Cursor: cursor));
            seen.AddRange(page.Items.Select(i => i.Id));
            cursor = page.NextCursor;
            pages++;
        } while (cursor is not null);

        Assert.Equal(3, pages);
        ids.Reverse();
        Assert.Equal(ids, seen);

        // Republishing an old artifact brings it to the top.
        await h.Store.UpdateAsync(new UpdateArtifactRequest(ids[^1], Files: [new ArtifactFile("index.html", Html.Page("again"), null)]));
        Assert.Equal(ids[^1], (await h.Store.ListAsync(new ArtifactQuery(Limit: 1))).Items[0].Id);
    }

    [Fact]
    public async Task Unread_counts_published_unseen_artifacts_outside_the_trash()
    {
        await using var h = await StoreHarness.OpenAsync();
        var a = (await h.PublishedAsync(Html.Page("a"), "A")).Id;
        var b = (await h.PublishedAsync(Html.Page("b"), "B")).Id;
        var c = (await h.PublishedAsync(Html.Page("c"), "C")).Id;
        await h.DraftAsync("Draft");
        Assert.Equal(3, await h.Store.CountUnreadAsync());

        await h.Store.MarkSeenAsync(a);
        await h.Store.SoftDeleteAsync(b);
        Assert.Equal(1, await h.Store.CountUnreadAsync());

        // A new version is news again; the default implementation of the interface agrees with the SQL one.
        await h.Store.UpdateAsync(new UpdateArtifactRequest(a, Files: [new ArtifactFile("index.html", Html.Page("a2"), null)]));
        Assert.Equal(2, await h.Store.CountUnreadAsync());
        Assert.Equal(2, await DefaultCount(h.Store));
        await h.Store.RestoreAsync(b);
        Assert.Equal(3, await h.Store.CountUnreadAsync());
        Assert.Equal(3, await DefaultCount(h.Store));
        Assert.Contains(c, (await h.Store.ListAsync(new ArtifactQuery())).Items.Where(i => !i.Seen).Select(i => i.Id));
    }

    /// <summary>The interface's own implementation, as a store without the SQL query would run it.</summary>
    static Task<int> DefaultCount(IArtifactStore store) => ((IArtifactStore)new ListOnly(store)).CountUnreadAsync();

    sealed class ListOnly(IArtifactStore inner) : IArtifactStore
    {
        public event EventHandler<ArtifactChange>? Changed
        {
            add => inner.Changed += value;
            remove => inner.Changed -= value;
        }

        public Task<CreateResult> CreateAsync(CreateArtifactRequest request, CancellationToken ct = default) => inner.CreateAsync(request, ct);
        public Task<PublishResult> PublishAsync(string id, string? note = null, string? author = null, CancellationToken ct = default) => inner.PublishAsync(id, note, author, ct);
        public Task<string> OpenForEditAsync(string id, CancellationToken ct = default) => inner.OpenForEditAsync(id, ct);
        public Task<PublishResult> UpdateAsync(UpdateArtifactRequest request, CancellationToken ct = default) => inner.UpdateAsync(request, ct);
        public Task<PublishResult> ImportAsync(string sourcePath, CreateArtifactRequest metadata, CancellationToken ct = default) => inner.ImportAsync(sourcePath, metadata, ct);
        public Task<ArtifactDetails?> GetAsync(string id, CancellationToken ct = default) => inner.GetAsync(id, ct);
        public Task<ArtifactPage> ListAsync(ArtifactQuery query, CancellationToken ct = default) => inner.ListAsync(query with { Limit = 1 }, ct);
        public Task<Facets> GetFacetsAsync(CancellationToken ct = default) => inner.GetFacetsAsync(ct);
        public Task MarkSeenAsync(string id, CancellationToken ct = default) => inner.MarkSeenAsync(id, ct);
        public Task<ContentFile?> OpenContentAsync(string id, int? version, string relativePath, CancellationToken ct = default) => inner.OpenContentAsync(id, version, relativePath, ct);
        public Task DeleteVersionAsync(string id, int version, CancellationToken ct = default) => inner.DeleteVersionAsync(id, version, ct);
        public Task<int> DeleteOldVersionsAsync(string id, CancellationToken ct = default) => inner.DeleteOldVersionsAsync(id, ct);
        public Task SoftDeleteAsync(string id, CancellationToken ct = default) => inner.SoftDeleteAsync(id, ct);
        public Task RestoreAsync(string id, CancellationToken ct = default) => inner.RestoreAsync(id, ct);
        public Task PurgeAsync(string id, CancellationToken ct = default) => inner.PurgeAsync(id, ct);
        public Task<IReadOnlyList<CategoryInfo>> GetCategoriesAsync(CancellationToken ct = default) => inner.GetCategoriesAsync(ct);
        public Task<CategoryInfo> CreateCategoryAsync(string name, CancellationToken ct = default) => inner.CreateCategoryAsync(name, ct);
        public Task RenameCategoryAsync(string id, string name, CancellationToken ct = default) => inner.RenameCategoryAsync(id, name, ct);
        public Task DeleteCategoryAsync(string id, CancellationToken ct = default) => inner.DeleteCategoryAsync(id, ct);
        public Task MergeCategoriesAsync(string fromId, string intoId, CancellationToken ct = default) => inner.MergeCategoriesAsync(fromId, intoId, ct);
    }

    [Fact]
    public async Task Same_time_items_page_stably_by_id()
    {
        await using var h = await StoreHarness.OpenAsync();
        for (var i = 0; i < 5; i++) await h.PublishedAsync(Html.Page("p" + i));
        var all = (await h.Store.ListAsync(new ArtifactQuery(Limit: 100))).Items.Select(i => i.Id).ToList();
        var first = await h.Store.ListAsync(new ArtifactQuery(Limit: 2));
        var second = await h.Store.ListAsync(new ArtifactQuery(Limit: 2, Cursor: first.NextCursor));
        var third = await h.Store.ListAsync(new ArtifactQuery(Limit: 2, Cursor: second.NextCursor));
        Assert.Equal(all, first.Items.Concat(second.Items).Concat(third.Items).Select(i => i.Id));
        Assert.Null(third.NextCursor);
    }

    [Fact]
    public async Task A_bad_cursor_is_refused()
    {
        await using var h = await StoreHarness.OpenAsync();
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.ListAsync(new ArtifactQuery(Cursor: "garbage")));
        var trash = await h.Store.ListAsync(new ArtifactQuery());
        Assert.Null(trash.NextCursor);
    }

    [Fact]
    public async Task Filters_drafts_and_text_search_work_together()
    {
        await using var h = await StoreHarness.OpenAsync();
        var a = await h.PublishedAsync(Html.Page("a"), "Sales report", project: "Alpha", category: "Reports", tags: ["q1", "Sales"]);
        var b = await h.PublishedAsync(Html.Page("b"), "100% done_today", project: "alpha", tags: ["q1"]);
        var c = await h.PublishedAsync(Html.Page("c"), "École notes", project: "Beta", category: "reports");
        var draft = await h.DraftAsync("Draft in progress", project: "Alpha");

        var feed = await h.Store.ListAsync(new ArtifactQuery());
        Assert.Equal(4, feed.Items.Count);
        Assert.Contains(feed.Items, i => i.Id == draft && i.State == ArtifactState.Draft);
        Assert.Equal(3, (await h.Store.ListAsync(new ArtifactQuery(IncludeDrafts: false))).Items.Count);

        Assert.Equal(3, (await h.Store.ListAsync(new ArtifactQuery(Project: "ALPHA"))).Items.Count);
        var categoryId = (await h.Store.GetAsync(a.Id))!.Summary.CategoryId;
        Assert.Equal(categoryId, (await h.Store.GetAsync(c.Id))!.Summary.CategoryId);
        Assert.Equal([c.Id, a.Id], (await h.Store.ListAsync(new ArtifactQuery(CategoryId: categoryId))).Items.Select(i => i.Id));
        Assert.Equal([b.Id, a.Id], (await h.Store.ListAsync(new ArtifactQuery(Tag: " Q1 "))).Items.Select(i => i.Id));
        Assert.Equal([a.Id], (await h.Store.ListAsync(new ArtifactQuery(Tag: "sales"))).Items.Select(i => i.Id));

        Assert.Equal([b.Id], (await h.Store.ListAsync(new ArtifactQuery(Text: "100%"))).Items.Select(i => i.Id));
        Assert.DoesNotContain((await h.Store.ListAsync(new ArtifactQuery(Text: "%"))).Items, i => i.Id != b.Id);
        Assert.Equal([b.Id], (await h.Store.ListAsync(new ArtifactQuery(Text: "_"))).Items.Select(i => i.Id));
        Assert.Equal([c.Id], (await h.Store.ListAsync(new ArtifactQuery(Text: "éCOLE"))).Items.Select(i => i.Id));
        Assert.Equal([c.Id], (await h.Store.ListAsync(new ArtifactQuery(Text: "beta"))).Items.Select(i => i.Id));
        Assert.Equal([a.Id], (await h.Store.ListAsync(new ArtifactQuery(Text: "REPORT"))).Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Facets_count_live_artifacts_and_list_every_category()
    {
        await using var h = await StoreHarness.OpenAsync();
        await h.PublishedAsync(Html.Page("a"), project: "Alpha", category: "Reports", tags: ["x", "y"]);
        await h.PublishedAsync(Html.Page("b"), project: "alpha", category: "reports", tags: ["x"]);
        var gone = await h.PublishedAsync(Html.Page("c"), project: "Gone", tags: ["z"]);
        await h.Store.SoftDeleteAsync(gone.Id);
        await h.Store.CreateCategoryAsync("Empty");

        var facets = await h.Store.GetFacetsAsync();
        var project = Assert.Single(facets.Projects);
        Assert.Equal(2, project.Count);
        Assert.Equal(["x", "y"], facets.Tags.Select(t => t.Value));
        Assert.Equal([2, 1], facets.Tags.Select(t => t.Count));
        Assert.Equal(["Reports", "Empty"], facets.Categories.Select(c => c.Name));
        Assert.Equal([2, 0], facets.Categories.Select(c => c.Count));
    }

    [Fact]
    public async Task Categories_are_created_renamed_deleted_and_merged()
    {
        await using var h = await StoreHarness.OpenAsync();
        var a = await h.PublishedAsync(Html.Page("a"), category: "Reports");
        var b = await h.PublishedAsync(Html.Page("b"), category: "Dashboards");
        var reports = (await h.Store.GetCategoriesAsync()).Single(c => c.Name == "Reports");
        var dashboards = (await h.Store.GetCategoriesAsync()).Single(c => c.Name == "Dashboards");

        Assert.Equal(reports.Id, (await h.Store.CreateCategoryAsync(" reports ")).Id);
        await h.Store.RenameCategoryAsync(reports.Id, "Weekly reports");
        Assert.Equal("Weekly reports", (await h.Store.GetAsync(a.Id))!.Summary.CategoryName);
        await h.Store.RenameCategoryAsync(reports.Id, "WEEKLY reports");
        var conflict = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.RenameCategoryAsync(reports.Id, "dashboards"));
        Assert.Equal(ArtefactusException.Conflict, conflict.Code);

        await h.Store.MergeCategoriesAsync(dashboards.Id, reports.Id);
        Assert.Equal(reports.Id, (await h.Store.GetAsync(b.Id))!.Summary.CategoryId);
        Assert.Equal(["WEEKLY reports"], (await h.Store.GetCategoriesAsync()).Select(c => c.Name));
        Assert.Equal(2, (await h.Store.GetCategoriesAsync())[0].Count);
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.MergeCategoriesAsync(reports.Id, reports.Id));
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.MergeCategoriesAsync(dashboards.Id, reports.Id));

        // A removed name can be used again; it makes a new category.
        var again = await h.Store.CreateCategoryAsync("Dashboards");
        Assert.NotEqual(dashboards.Id, again.Id);

        await h.Store.DeleteCategoryAsync(reports.Id);
        Assert.Null((await h.Store.GetAsync(a.Id))!.Summary.CategoryId);
        Assert.NotNull(await h.Store.GetAsync(b.Id));
        Assert.Equal(["Dashboards"], (await h.Store.GetCategoriesAsync()).Select(c => c.Name));
        Assert.True(h.EventsOf(ArtifactChangeKind.CategoriesChanged).Count >= 5);
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateCategoryAsync(" "));
    }

    [Fact]
    public async Task Soft_delete_restore_and_purge()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("Bin"));
        await h.Store.SoftDeleteAsync(created.Id);
        await h.Store.SoftDeleteAsync(created.Id);
        Assert.Empty((await h.Store.ListAsync(new ArtifactQuery())).Items);
        Assert.Equal([created.Id], (await h.Store.ListAsync(new ArtifactQuery(Deleted: true))).Items.Select(i => i.Id));
        Assert.Null(await h.ReadAsync(created.Id));
        var read = await h.Store.ReadFileAsync(created.Id, null, "");
        Assert.NotNull(read);
        read.Content.Dispose();

        var refused = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.PublishAsync(created.Id));
        Assert.Equal(ArtefactusException.InTrash, refused.Code);
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.OpenForEditAsync(created.Id));
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Title: "x")));

        await h.Store.RestoreAsync(created.Id);
        Assert.Single((await h.Store.ListAsync(new ArtifactQuery())).Items);
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.PurgeAsync(created.Id));

        await h.Store.SoftDeleteAsync(created.Id);
        await h.Store.PurgeAsync(created.Id);
        Assert.Null(await h.Store.GetAsync(created.Id));
        Assert.False(Directory.Exists(h.Paths.ArtifactFolder(created.Id)));
        Assert.Equal([ArtifactChangeKind.Deleted, ArtifactChangeKind.Restored, ArtifactChangeKind.Deleted, ArtifactChangeKind.Purged],
            h.Events.Where(e => e.Kind is ArtifactChangeKind.Deleted or ArtifactChangeKind.Restored or ArtifactChangeKind.Purged)
                .Select(e => e.Kind));
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.SoftDeleteAsync(created.Id));
    }
}
