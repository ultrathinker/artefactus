using System.Security.Cryptography;

namespace Artefactus.Core.Tests;

public class ImportTests
{
    [Fact]
    public async Task Importing_a_file_copies_it_and_takes_the_title_from_the_page()
    {
        await using var h = await StoreHarness.OpenAsync();
        var folder = h.Root.Outside("reports");
        var source = Path.Combine(folder, "weekly-report.html");
        File.WriteAllText(source, Html.Page("Weekly &amp; summary"));
        var before = Fingerprint(folder);

        var result = await h.Store.ImportAsync(source, new CreateArtifactRequest("", Project: "ops"));
        Assert.Equal(1, result.Version);
        var details = (await h.Store.GetAsync(result.Id))!;
        Assert.Equal("Weekly & summary", details.Summary.Title);
        Assert.Equal(ArtifactSource.Import, details.Summary.Source);
        Assert.Equal("weekly-report.html", details.Summary.Entry);
        Assert.Equal("ops", details.Summary.Project);
        Assert.Equal("Imported from weekly-report.html", details.Versions[0].Note);
        Assert.Contains("Weekly", await h.ReadAsync(result.Id));
        Assert.Equal(before, Fingerprint(folder));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task Importing_a_folder_copies_the_tree_and_leaves_the_source_alone()
    {
        await using var h = await StoreHarness.OpenAsync();
        var folder = h.Root.Outside("site");
        File.WriteAllText(Path.Combine(folder, "index.html"), Html.Page("Site", "<img src=\"img/logo.svg\"><a href=\"sub/page.html\">p</a>"));
        Directory.CreateDirectory(Path.Combine(folder, "img"));
        File.WriteAllText(Path.Combine(folder, "img", "logo.svg"), "<svg/>");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.WriteAllText(Path.Combine(folder, "sub", "page.html"), Html.Page("Sub"));
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        File.WriteAllText(Path.Combine(folder, ".git", "HEAD"), "ref");
        var before = Fingerprint(folder);

        var result = await h.Store.ImportAsync(folder, new CreateArtifactRequest("Given title", Source: ArtifactSource.Drop, Tags: ["Imported"]));
        Assert.Empty(result.Warnings);
        var details = (await h.Store.GetAsync(result.Id))!;
        Assert.Equal("Given title", details.Summary.Title);
        Assert.Equal(ArtifactSource.Drop, details.Summary.Source);
        Assert.Equal(["imported"], details.Summary.Tags);
        var files = (await h.Store.ListFilesAsync(result.Id))!.Select(f => f.Path).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["img/logo.svg", "index.html", "sub/page.html"], files);
        Assert.Equal("<svg/>", await h.ReadAsync(result.Id, 1, "img/logo.svg"));
        Assert.Equal(before, Fingerprint(folder));
    }

    [Fact]
    public async Task A_folder_without_index_uses_its_only_top_page()
    {
        await using var h = await StoreHarness.OpenAsync();
        var folder = h.Root.Outside("noindex");
        File.WriteAllText(Path.Combine(folder, "report.html"), "<html><body>no title</body></html>");
        File.WriteAllText(Path.Combine(folder, "data.json"), "{}");
        var result = await h.Store.ImportAsync(folder, new CreateArtifactRequest(""));
        var details = (await h.Store.GetAsync(result.Id))!;
        Assert.Equal("report.html", details.Summary.Entry);
        Assert.Equal("noindex", details.Summary.Title);
        Assert.Contains(result.Warnings, w => w.Contains("no <title>", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_long_folder_name_becomes_a_title_within_the_limit()
    {
        await using var h = await StoreHarness.OpenAsync();
        var name = string.Concat(Enumerable.Repeat("long folder name ", 15)).Trim();
        Assert.True(name.Length > StoreLimits.MaxTitle);
        var folder = h.Root.Outside(name);
        File.WriteAllText(Path.Combine(folder, "index.html"), "<html><body>no title here</body></html>");

        var result = await h.Store.ImportAsync(folder, new CreateArtifactRequest(""));
        var title = (await h.Store.GetAsync(result.Id))!.Summary.Title;
        Assert.True(title.Length <= StoreLimits.MaxTitle, title.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.StartsWith("long folder name long folder name", title, StringComparison.Ordinal);
        Assert.Equal(title.TrimEnd(), title);
    }

    [Fact]
    public async Task A_failed_import_leaves_nothing_behind()
    {
        await using var h = await StoreHarness.OpenAsync();
        var folder = h.Root.Outside("fails");
        File.WriteAllText(Path.Combine(folder, "index.html"), Html.Page("Fails"));
        h.Store.Hooks.Step = step =>
        {
            if (step == "zip") throw new IOException("disk full");
        };
        await Assert.ThrowsAsync<IOException>(() => h.Store.ImportAsync(folder, new CreateArtifactRequest("")));
        h.Store.Hooks.Step = null;

        Assert.Empty((await h.Store.ListAsync(new ArtifactQuery())).Items);
        Assert.Empty(Directory.EnumerateDirectories(h.Paths.Store));
        Assert.DoesNotContain(h.Events, e => e.Kind == ArtifactChangeKind.DraftCreated);
        Assert.True(File.Exists(Path.Combine(folder, "index.html")));

        var retry = await h.Store.ImportAsync(folder, new CreateArtifactRequest(""));
        Assert.Equal(1, retry.Version);
    }

    [Fact]
    public async Task Bad_sources_are_refused()
    {
        await using var h = await StoreHarness.OpenAsync();
        var folder = h.Root.Outside("bad");
        var text = Path.Combine(folder, "notes.txt");
        File.WriteAllText(text, "x");
        Assert.Equal(ArtefactusException.InvalidArgument,
            (await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.ImportAsync(text, new CreateArtifactRequest("")))).Code);
        Assert.Equal(ArtefactusException.NotFound,
            (await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.ImportAsync(Path.Combine(folder, "missing.html"), new CreateArtifactRequest("")))).Code);
        Assert.Equal(ArtefactusException.InvalidArgument,
            (await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.ImportAsync(folder, new CreateArtifactRequest("")))).Code);
        Assert.Equal(ArtefactusException.InvalidArgument,
            (await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.ImportAsync("relative\\page.html", new CreateArtifactRequest("")))).Code);

        var created = await h.PublishedAsync(Html.Page("Inside"));
        var inside = Path.Combine(h.Working(created.Id), "index.html");
        Assert.Equal(ArtefactusException.InvalidArgument,
            (await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.ImportAsync(inside, new CreateArtifactRequest("")))).Code);
    }

    static string Fingerprint(string folder) =>
        string.Join("|", Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f =>
            Path.GetRelativePath(folder, f) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))) + ":" +
            File.GetLastWriteTimeUtc(f).Ticks));
}
