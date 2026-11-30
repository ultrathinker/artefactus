using Artefactus.Core.Storage;

namespace Artefactus.Core.Tests;

public class SettingsTests
{
    [Fact]
    public void Missing_file_gives_defaults_and_updates_round_trip()
    {
        using var root = new TestRoot();
        var store = new JsonSettingsStore(root.Paths);
        Assert.Equal(new ArtefactusSettings(), store.Current);
        ArtefactusSettings? raised = null;
        store.Changed += (_, s) => raised = s;

        store.Update(s => s with { AllowLan = false, KeepVersions = 12, MainStyle = "html-reports", Window = new WindowPlacement(1, 2, 800, 600, true) });
        Assert.NotNull(raised);
        Assert.False(raised.AllowLan);
        Assert.True(File.Exists(root.Paths.Settings));
        Assert.False(File.Exists(root.Paths.Settings + ".tmp"));

        var reloaded = new JsonSettingsStore(root.Paths).Current;
        Assert.False(reloaded.AllowLan);
        Assert.Equal(12, reloaded.KeepVersions);
        Assert.Equal("html-reports", reloaded.MainStyle);
        Assert.Equal(new WindowPlacement(1, 2, 800, 600, true), reloaded.Window);
    }

    [Fact]
    public void A_broken_file_falls_back_to_defaults()
    {
        using var root = new TestRoot();
        Directory.CreateDirectory(root.Paths.Root);
        File.WriteAllText(root.Paths.Settings, "{ not json");
        Assert.Equal(new ArtefactusSettings(), new JsonSettingsStore(root.Paths).Current);
        File.WriteAllText(root.Paths.Settings, "null");
        Assert.Equal(new ArtefactusSettings(), new JsonSettingsStore(root.Paths).Current);
    }

    [Fact]
    public void Out_of_range_values_are_normalized()
    {
        using var root = new TestRoot();
        Directory.CreateDirectory(root.Paths.Root);
        File.WriteAllText(root.Paths.Settings,
            """{ "mcpPort": 0, "contentPort": 99999, "keepVersions": -3, "archiveAfterDays": 0, "mainStyle": " ", "unknown": 1 }""");
        var settings = new JsonSettingsStore(root.Paths).Current;
        Assert.Equal(ArtefactusSettings.DefaultMcpPort, settings.McpPort);
        Assert.Equal(ArtefactusSettings.DefaultContentPort, settings.ContentPort);
        Assert.Equal(40, settings.KeepVersions);
        Assert.Equal(14, settings.ArchiveAfterDays);
        Assert.Equal("artefactus", settings.MainStyle);

        var same = JsonSettingsStore.Normalize(new ArtefactusSettings { McpPort = 40000, ContentPort = 40000 });
        Assert.NotEqual(same.McpPort, same.ContentPort);
    }
}

public class LanTokenTests
{
    [Fact]
    public void The_token_is_random_stable_sealed_and_can_be_replaced()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = new TestRoot();
        var store = new DpapiLanTokenStore(root.Paths);
        var token = store.GetOrCreate();
        Assert.Equal(43, token.Length);
        Assert.Equal(32, Base64Url.TryDecode(token)!.Length);
        Assert.Equal(token, store.GetOrCreate());
        Assert.Equal(token, new DpapiLanTokenStore(root.Paths).GetOrCreate());

        var file = Path.Combine(root.Paths.Secrets, "lan-token.bin");
        var sealedText = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file));
        Assert.DoesNotContain(token, sealedText, StringComparison.Ordinal);

        var replaced = store.Regenerate();
        Assert.NotEqual(token, replaced);
        Assert.Equal(replaced, new DpapiLanTokenStore(root.Paths).GetOrCreate());

        File.WriteAllBytes(file, [1, 2, 3]);
        var fresh = new DpapiLanTokenStore(root.Paths).GetOrCreate();
        Assert.Equal(43, fresh.Length);
        Assert.NotEqual(replaced, fresh);
    }
}

public class StyleRegistryTests
{
    static string MakeStyles(TestRoot root)
    {
        var styles = root.Outside("styles");
        Pack(styles, "artefactus", """
            { "id": "artefactus", "name": "Artefactus", "description": "Own style", "license": "MIT",
              "templates": [ { "name": "report", "title": "Report", "file": "templates/report.html" },
                             { "name": "missing", "title": "Missing", "file": "nope.html" },
                             { "name": "escape", "title": "Escape", "file": "../pack.json" } ] }
            """, guide: "# Guide", templates: ["report.html"], kit: true);
        Pack(styles, "html-reports", """{ "name": "HTML reports", "source": "https://example.com", "attribution": "Someone" }""",
            templates: ["dark.html", "light.htm"]);
        Pack(styles, "broken", "{ this is not json", templates: []);
        Pack(styles, "Bad Name", """{ "name": "x" }""", templates: []);
        Directory.CreateDirectory(Path.Combine(styles, "no-manifest"));
        return styles;
    }

    static void Pack(string styles, string id, string json, string? guide = null, string[]? templates = null, bool kit = false)
    {
        var folder = Path.Combine(styles, id);
        Directory.CreateDirectory(Path.Combine(folder, "templates"));
        File.WriteAllText(Path.Combine(folder, "pack.json"), json);
        if (guide is not null) File.WriteAllText(Path.Combine(folder, "GUIDE.md"), guide);
        foreach (var name in templates ?? []) File.WriteAllText(Path.Combine(folder, "templates", name), Html.Page(name));
        if (kit)
        {
            Directory.CreateDirectory(Path.Combine(folder, "kit", "fonts"));
            File.WriteAllText(Path.Combine(folder, "kit", "artefactus.css"), "body{}");
            File.WriteAllText(Path.Combine(folder, "kit", "fonts", "a.woff2"), "font");
        }
    }

    [Fact]
    public void Packs_are_read_and_broken_ones_skipped()
    {
        using var root = new TestRoot();
        var registry = new StyleRegistry(MakeStyles(root), new MemorySettings());
        Assert.Equal(["artefactus", "html-reports"], registry.Packs.Select(p => p.Id));

        var own = registry.Get("ARTEFACTUS")!;
        Assert.Equal("Artefactus", own.Name);
        Assert.Equal("MIT", own.License);
        Assert.True(own.HasKit);
        var template = Assert.Single(own.Templates);
        Assert.Equal(new StyleTemplate("report", "Report", "report.html"), template);
        Assert.Equal("# Guide", registry.ReadGuide("artefactus"));
        Assert.Contains("report.html", registry.ReadTemplate("artefactus", "REPORT"));
        Assert.True(File.Exists(registry.TemplatePath("artefactus", "report")));
        Assert.Null(registry.ReadTemplate("artefactus", "escape"));
        Assert.Null(registry.ReadTemplate("nope", "report"));

        var reports = registry.Get("html-reports")!;
        Assert.Equal("HTML reports", reports.Name);
        Assert.Equal("Someone", reports.Attribution);
        Assert.False(reports.HasKit);
        Assert.Equal(["dark", "light"], reports.Templates.Select(t => t.Name));
        Assert.Null(registry.ReadGuide("html-reports"));
    }

    [Fact]
    public void Kit_files_resolve_only_inside_the_kit()
    {
        using var root = new TestRoot();
        var registry = new StyleRegistry(MakeStyles(root), new MemorySettings());
        Assert.True(File.Exists(registry.KitFilePath("artefactus", "artefactus.css")));
        Assert.True(File.Exists(registry.KitFilePath("artefactus", "fonts/a.woff2")));
        Assert.Null(registry.KitFilePath("artefactus", "../pack.json"));
        Assert.Null(registry.KitFilePath("artefactus", "..\\GUIDE.md"));
        Assert.Null(registry.KitFilePath("artefactus", "/artefactus.css"));
        Assert.Null(registry.KitFilePath("artefactus", "missing.css"));
        Assert.Null(registry.KitFilePath("artefactus", "fonts"));
        Assert.Null(registry.KitFilePath("html-reports", "x.css"));
    }

    [Fact]
    public void The_main_style_follows_the_settings_with_fallbacks()
    {
        using var root = new TestRoot();
        var settings = new MemorySettings(new ArtefactusSettings { MainStyle = "html-reports" });
        var registry = new StyleRegistry(MakeStyles(root), settings);
        Assert.Equal("html-reports", registry.MainStyleId);

        settings.Update(s => s with { MainStyle = "gone" });
        Assert.Equal("artefactus", registry.MainStyleId);

        registry.SetMainStyle("HTML-REPORTS");
        Assert.Equal("html-reports", settings.Current.MainStyle);
        Assert.Throws<ArgumentException>(() => registry.SetMainStyle("gone"));

        var only = root.Outside("only");
        Pack(only, "solo", """{ "name": "Solo" }""", templates: ["a.html"]);
        Assert.Equal("solo", new StyleRegistry(only, new MemorySettings()).MainStyleId);
        Assert.Equal(string.Empty, new StyleRegistry(Path.Combine(root.Path, "none"), new MemorySettings()).MainStyleId);
    }
}

public class WatcherTests
{
    [Fact]
    public async Task Writes_by_an_agent_raise_working_files_changed()
    {
        await using var h = await StoreHarness.OpenAsync(options: new StoreOptions
        {
            WatchWorkingFolders = true,
            WatchDebounce = TimeSpan.FromMilliseconds(100),
            BackgroundRetention = false,
        });
        var id = await h.DraftAsync();
        var raised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Store.Changed += (_, change) =>
        {
            if (change.Kind == ArtifactChangeKind.WorkingFilesChanged && change.Id == id) raised.TrySetResult();
        };

        await Task.Delay(1700);
        h.Write(id, "index.html", Html.Page("live"));
        await raised.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
