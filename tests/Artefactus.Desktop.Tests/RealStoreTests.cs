using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;
using Artefactus.Server;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;

namespace Artefactus.Desktop.Tests;

/// <summary>
/// The desktop models over the real store, settings, style registry and servers on a temporary data root: what the fakes
/// promise is checked against the real classes. Network access stays on loopback (AllowLan off), so no firewall question
/// can appear; the thumbnail test runs Edge headless and hidden, and is skipped when Edge is missing.
/// </summary>
public sealed class RealStoreTests
{
    sealed class Rig : IAsyncDisposable
    {
        Rig(TempFolder folder, ArtefactusPaths paths, JsonSettingsStore settings, ArtifactStore store)
        {
            Folder = folder;
            Paths = paths;
            Settings = settings;
            Store = store;
            Model = new MainViewModel(store, settings, new FakeStyleRegistry(), SystemClock.Instance, new AvaloniaUiDispatcher(),
                Browser, Clipboard, Shell, Confirmer);
            Model.Feed.SearchDelay = TimeSpan.Zero;
            Model.Viewer.ReloadDelay = TimeSpan.Zero;
        }

        public TempFolder Folder { get; }
        public ArtefactusPaths Paths { get; }
        public JsonSettingsStore Settings { get; }
        public ArtifactStore Store { get; }
        public FakeBrowser Browser { get; } = new();
        public FakeClipboard Clipboard { get; } = new();
        public FakeShell Shell { get; } = new();
        public FakeConfirmer Confirmer { get; } = new();
        public MainViewModel Model { get; }

        public static async Task<Rig> OpenAsync()
        {
            var folder = new TempFolder();
            var paths = new ArtefactusPaths(Path.Combine(folder.Path, "data"));
            Directory.CreateDirectory(paths.Root);
            var settings = new JsonSettingsStore(paths);
            settings.Update(s => s with { AllowLan = false, McpPort = FreePort(), ContentPort = FreePort() });
            var store = await ArtifactStore.OpenAsync(paths, settings);
            return new Rig(folder, paths, settings, store);
        }

        public async Task<string> PublishAsync(string title, string? project = null, string body = "<p>Hello</p>")
        {
            var html = "<!doctype html><html><head><title>" + title + "</title></head><body>" + body + "</body></html>";
            var result = await Store.CreateAsync(new CreateArtifactRequest(title, Project: project, Author: "Codex",
                Files: [new ArtifactFile("index.html", html, null)]));
            return result.Id;
        }

        public async ValueTask DisposeAsync()
        {
            Model.Dispose();
            Store.Dispose();
            await Task.Delay(50);
            Folder.Dispose();
        }
    }

    static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>Lets the UI thread run posted work until <paramref name="condition"/> holds.</summary>
    static async Task Until(Func<bool> condition, string what, int seconds = 10)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Timed out waiting for: " + what);
            await Task.Delay(15);
        }
    }

    static async Task UntilAsync(Func<Task<bool>> condition, string what, int seconds = 10)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Timed out waiting for: " + what);
            await Task.Delay(15);
        }
    }

    [AvaloniaFact]
    public async Task The_feed_pages_and_follows_the_real_store()
    {
        await using var rig = await Rig.OpenAsync();
        for (var i = 0; i < 45; i++) await rig.PublishAsync("Item " + i.ToString("D2", CultureInfo.InvariantCulture), i % 2 == 0 ? "even" : null);
        var feed = rig.Model.Feed;

        await rig.Model.InitializeAsync();
        Assert.Equal(40, feed.Cards.Count);
        Assert.Equal("Item 44", feed.Cards[0].Title);
        Assert.True(feed.HasMore);
        await feed.LoadMoreAsync();
        Assert.Equal(45, feed.Cards.Count);
        Assert.Equal("Item 00", feed.Cards[^1].Title);
        Assert.Equal(45, feed.UnreadCount);

        feed.Selected = feed.Cards[3];
        var selected = feed.Selected;
        await UntilAsync(async () => (await rig.Store.GetAsync(selected.Id))!.Summary.Seen, "the selected artifact marked seen");
        await Until(() => feed.UnreadCount == 44, "the unread count");

        await rig.PublishAsync("Fresh one");
        await Until(() => feed.Cards[0].Title == "Fresh one", "the live insert");
        Assert.Same(selected, feed.Selected);

        var draft = await rig.Store.CreateAsync(new CreateArtifactRequest("Work in progress", Author: "Qwen"));
        Assert.Equal(ArtifactState.Draft, draft.State);
        await Until(() => feed.Find(draft.Id) is { IsDraft: true }, "the draft card");

        feed.Filters.SetProject("even");
        await feed.PendingRefresh;
        Assert.Equal(23, feed.Cards.Count);
        Assert.All(feed.Cards, c => Assert.Equal("even", c.Summary.Project));
        feed.Filters.SetText("Item 1");
        await feed.PendingRefresh;
        Assert.Equal(["Item 10", "Item 12", "Item 14", "Item 16", "Item 18"], feed.Cards.Select(c => c.Title).OrderBy(t => t));
    }

    [AvaloniaFact]
    public async Task The_viewer_offers_every_version_on_its_own_host_with_its_own_entry()
    {
        await using var rig = await Rig.OpenAsync();
        var id = await rig.PublishAsync("Versioned");
        await rig.Store.UpdateAsync(new UpdateArtifactRequest(id, Files: [new ArtifactFile("page.html", "<title>v2</title><p>2</p>", null)],
            ReplaceAll: true, Note: "moved to page.html", Entry: "page.html"));
        await rig.Model.InitializeAsync();
        var port = rig.Settings.Current.ContentPort;

        rig.Model.Feed.Selected = rig.Model.Feed.Find(id);
        await rig.Model.ViewerLoad;
        var viewer = rig.Model.Viewer;

        Assert.Equal(2, viewer.Versions.Count);
        Assert.Contains("moved to page.html", viewer.Versions[0].Label, StringComparison.Ordinal);
        Assert.Equal(new Uri(ContentUrls.For(id, null, "page.html", port)), viewer.Url);
        viewer.SelectedVersion = viewer.Versions.Single(v => v.Version == 1);
        Assert.Equal(new Uri(ContentUrls.For(id, 1, "index.html", port)), viewer.Url);
        Assert.True(viewer.Policy.Allows(viewer.Url));

        await viewer.RenameAsync("Renamed in the header");
        await viewer.AddTagAsync("Q3");
        await Until(() => viewer.Title == "Renamed in the header" && viewer.Tags.Contains("q3"), "the header to follow the store");
        await Until(() => rig.Model.Feed.Find(id)!.Title == "Renamed in the header", "the card to follow the store");

        await viewer.OpenFolderAsync();
        Assert.Equal([rig.Paths.WorkingFolder(id)], rig.Shell.Folders);
    }

    [AvaloniaFact]
    public async Task A_drop_imports_into_the_real_store_and_the_trash_round_trips()
    {
        await using var rig = await Rig.OpenAsync();
        await rig.PublishAsync("Older");
        await rig.Model.InitializeAsync();
        var page = rig.Folder.File(Path.Combine("source", "report.html"), "<html><head><title>Dropped report</title></head><body>x</body></html>");

        var imported = await rig.Model.ImportAsync([page]);

        var id = Assert.Single(imported);
        var details = await rig.Store.GetAsync(id);
        Assert.Equal(ArtifactSource.Drop, details!.Summary.Source);
        Assert.Equal("Dropped report", details.Summary.Title);
        Assert.True(File.Exists(page));
        await Until(() => rig.Model.Feed.Selected?.Id == id && rig.Model.Viewer.CurrentId == id, "the dropped artifact selected");

        await rig.Model.TrashSelectedAsync();
        await Until(() => rig.Model.Feed.Find(id) is null, "the trashed card gone");
        var settings = new SettingsViewModel(rig.Settings, rig.Store, new FakeStyleRegistry(), new FakeTokenStore(), new FakeServerControl(),
            new FakeAutostart(), rig.Clipboard, rig.Shell, rig.Confirmer, new AvaloniaUiDispatcher(), rig.Paths.Root, () => { });
        await settings.LoadTrashAsync();
        Assert.Equal(id, Assert.Single(settings.Trash).Id);

        await settings.RestoreAsync(settings.Trash[0]);
        await Until(() => rig.Model.Feed.Find(id) is not null, "the restored card back");
        Assert.Empty(settings.Trash);
        settings.Dispose();
    }

    [AvaloniaFact]
    public async Task Categories_are_managed_on_the_real_store()
    {
        await using var rig = await Rig.OpenAsync();
        var id = await rig.PublishAsync("Categorised");
        await rig.Model.InitializeAsync();
        var settings = new SettingsViewModel(rig.Settings, rig.Store, new FakeStyleRegistry(), new FakeTokenStore(), new FakeServerControl(),
            new FakeAutostart(), rig.Clipboard, rig.Shell, rig.Confirmer, new AvaloniaUiDispatcher(), rig.Paths.Root, () => { });

        settings.NewCategoryName = "Research";
        await settings.AddCategoryAsync();
        settings.NewCategoryName = "Reports";
        await settings.AddCategoryAsync();
        rig.Model.Feed.Selected = rig.Model.Feed.Find(id);
        await rig.Model.ViewerLoad;
        await rig.Model.Viewer.SetCategoryAsync("Research");
        await settings.LoadCategoriesAsync();
        Assert.Equal(1, settings.Categories.Single(c => c.Name == "Research").Count);

        settings.SelectedCategory = settings.Categories.Single(c => c.Name == "Research");
        settings.MergeTarget = settings.MergeTargets.Single(c => c.Name == "Reports");
        await settings.MergeCategoryAsync();
        Assert.Equal(["Reports"], settings.Categories.Select(c => c.Name));
        Assert.Equal("Reports", (await rig.Store.GetAsync(id))!.Summary.CategoryName);
        await Until(() => rig.Model.Viewer.CategoryName == "Reports", "the header category after the merge");

        settings.SelectedCategory = settings.Categories.Single();
        settings.RenameText = "Write-ups";
        await settings.RenameCategoryAsync();
        Assert.Equal("Write-ups", (await rig.Store.GetAsync(id))!.Summary.CategoryName);
        await settings.DeleteCategoryAsync();
        Assert.Empty(settings.Categories);
        Assert.Null((await rig.Store.GetAsync(id))!.Summary.CategoryName);
        settings.Dispose();
    }

    [AvaloniaFact]
    public async Task The_command_line_import_publishes_into_the_real_store()
    {
        await using var rig = await Rig.OpenAsync();
        var folder = Path.Combine(rig.Folder.Path, "site");
        rig.Folder.File(Path.Combine("site", "index.html"), "<html><head><title>Site title</title></head><body><img src=\"a.svg\"></body></html>");
        rig.Folder.File(Path.Combine("site", "a.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");

        var response = await CommandLineImport.RunAsync(rig.Store, new ImportCommand(folder, null, "seed", "Imported", ["old", "report"]));

        Assert.True(response.Ok, response.Message);
        var details = await rig.Store.GetAsync(response.Id!);
        Assert.Equal(("Site title", "seed", "Imported", ArtifactSource.Import), (details!.Summary.Title, details.Summary.Project,
            details.Summary.CategoryName, details.Summary.Source));
        Assert.Equal(["old", "report"], details.Summary.Tags.OrderBy(t => t));
        Assert.Equal(1, response.Version);
    }

    [AvaloniaFact]
    public async Task The_gallery_reads_the_real_style_packs_shipped_with_the_program()
    {
        using var folder = new TempFolder();
        var settings = new JsonSettingsStore(new ArtefactusPaths(folder.Path));
        var registry = new StyleRegistry(Path.Combine(AppContext.BaseDirectory, "styles"), settings);
        var gallery = new StylesGalleryViewModel(registry, settings);

        gallery.Reload();

        Assert.True(registry.Packs.Count >= 5, "packs: " + registry.Packs.Count);
        Assert.Equal(registry.MainStyleId, gallery.Items[0].Pack.Id);
        foreach (var item in gallery.Items.Where(i => i.Template is not null))
        {
            gallery.Selected = item;
            Assert.NotNull(gallery.Preview);
            Assert.Contains("<base href=\"http://00000000000000000000000000.localhost:", gallery.Preview!.Html, StringComparison.Ordinal);
        }

        var other = gallery.Items.First(i => i.Template is not null && i.Pack.Id != registry.MainStyleId);
        gallery.Selected = other;
        gallery.MakeMain();
        Assert.Equal(other.Pack.Id, registry.MainStyleId);
        Assert.Equal(other.Pack.Id, new JsonSettingsStore(new ArtefactusPaths(folder.Path)).Current.MainStyle);
        await Task.CompletedTask;
    }

    [AvaloniaFact]
    public async Task A_thumbnail_is_taken_by_headless_edge_from_the_real_content_server()
    {
        var edge = EdgeThumbnailCapturer.FindEdge();
        if (edge is null) return;
        await using var rig = await Rig.OpenAsync();
        await using var server = new ArtefactusServer(rig.Store, new FakeStyleRegistry(), rig.Settings, new FakeTokenStore());
        await server.StartAsync();
        Assert.True(server.IsRunning, server.LastError);
        var id = await rig.PublishAsync("Colourful", body:
            "<div style=\"height:260px;background:#2a4d8f;color:#fff;font:64px sans-serif;padding:40px\">Thumbnail</div>" +
            "<div style=\"height:400px;background:linear-gradient(90deg,#f59e0b,#10b981)\"></div>");

        await using var thumbnails = new ThumbnailService(rig.Paths, new EdgeThumbnailCapturer(edge, rig.Paths.EdgeProfile),
            new AvaloniaThumbnailImaging(), () => server.ContentPort);
        ThumbnailResult? result = null;
        thumbnails.Completed += (_, r) => result = r;
        thumbnails.Request(id, 1, "index.html", urgent: true);
        await Until(() => result is not null, "the Edge thumbnail", seconds: 90);

        Assert.NotNull(result!.Path);
        Assert.Equal(rig.Paths.Thumbnail(id, 1), result.Path);
        using (var bitmap = new Bitmap(result.Path!)) Assert.Equal(new PixelSize(ThumbnailService.Width, ThumbnailService.Height), bitmap.PixelSize);
        Assert.False(new AvaloniaThumbnailImaging().IsMostlyBlank(result.Path!));
        var shots = Environment.GetEnvironmentVariable("ARTEFACTUS_SHOTS");
        if (!string.IsNullOrWhiteSpace(shots)) File.Copy(result.Path!, Path.Combine(shots, "edge-thumbnail.png"), overwrite: true);
        await server.StopAsync();
    }

    [AvaloniaFact]
    public async Task A_thumbnail_shows_the_page_light_as_the_window_does_even_when_windows_is_dark()
    {
        var edge = EdgeThumbnailCapturer.FindEdge();
        if (edge is null) return;
        await using var rig = await Rig.OpenAsync();
        await using var server = new ArtefactusServer(rig.Store, new FakeStyleRegistry(), rig.Settings, new FakeTokenStore());
        await server.StartAsync();
        // White in the light theme, black in the dark one (like the house style kit).
        var id = await rig.PublishAsync("Themed", body:
            "<style>html,body{margin:0;height:100%;background:#ffffff}" +
            "@media (prefers-color-scheme: dark){html,body{background:#000000}}</style>" +
            "<div style=\"height:300px;background:#2a4d8f;color:#fff;font:64px sans-serif;padding:40px\">Themed</div>" +
            "<div style=\"height:700px\"></div>");

        await using var thumbnails = new ThumbnailService(rig.Paths, new EdgeThumbnailCapturer(edge, rig.Paths.EdgeProfile),
            new AvaloniaThumbnailImaging(), () => server.ContentPort);
        ThumbnailResult? result = null;
        thumbnails.Completed += (_, r) => result = r;
        thumbnails.Request(id, 1, "index.html", urgent: true);
        await Until(() => result is not null, "the Edge thumbnail", seconds: 90);

        Assert.NotNull(result!.Path);
        using var bitmap = new Bitmap(result.Path!);
        // One pixel low in the empty part of the page.
        var pixel = new byte[4];
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixel, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(bitmap.PixelSize.Width / 2, bitmap.PixelSize.Height * 7 / 8, 1, 1), pin.AddrOfPinnedObject(), 4, 4);
        }
        finally
        {
            pin.Free();
        }

        Assert.True(pixel[0] > 200 && pixel[1] > 200 && pixel[2] > 200, $"the thumbnail is dark: {pixel[0]},{pixel[1]},{pixel[2]}");
        await server.StopAsync();
    }
}
