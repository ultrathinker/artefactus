using System.IO.Compression;
using Artefactus.Core.Storage;

namespace Artefactus.Core.Tests;

public class SafetyTests
{
    [Theory]
    [InlineData("index.html", "index.html")]
    [InlineData("img\\a.png", "img/a.png")]
    [InlineData("a/b/c.css", "a/b/c.css")]
    [InlineData("con.txt.bak", null)]
    [InlineData("../evil.html", null)]
    [InlineData("a/../../evil.html", null)]
    [InlineData("./index.html", null)]
    [InlineData("/etc/passwd", null)]
    [InlineData("\\\\server\\share\\x", null)]
    [InlineData("C:\\Windows\\win.ini", null)]
    [InlineData("C:relative", null)]
    [InlineData("a//b", null)]
    [InlineData("dir/", null)]
    [InlineData("CON", null)]
    [InlineData("nul.txt", null)]
    [InlineData("sub/COM1.html", null)]
    [InlineData("LPT9", null)]
    [InlineData("name.", null)]
    [InlineData("name ", null)]
    [InlineData("a:b", null)]
    [InlineData("what?.html", null)]
    [InlineData("tab\there", null)]
    [InlineData("", null)]
    public void Path_rules_accept_only_safe_relative_paths(string input, string? expected)
    {
        var ok = PathRules.TryNormalize(input, out var normalized, out var error);
        Assert.Equal(expected is not null, ok);
        if (expected is not null) Assert.Equal(expected, normalized);
        else Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Long_paths_are_refused()
    {
        Assert.False(PathRules.TryNormalize(string.Join('/', Enumerable.Repeat("abcdefghij", 25)), out _, out _));
        Assert.False(PathRules.TryNormalize(new string('a', 256), out _, out _));
    }

    [Fact]
    public void Delete_inside_refuses_anything_outside_the_allowed_roots()
    {
        using var root = new TestRoot();
        var store = Path.Combine(root.Path, "store");
        var outside = root.Outside("keep");
        var file = Path.Combine(outside, "keep.txt");
        File.WriteAllText(file, "x");
        Directory.CreateDirectory(store);
        Assert.Throws<InvalidOperationException>(() => PathRules.DeleteInside([store], file));
        Assert.Throws<InvalidOperationException>(() => PathRules.DeleteInside([store], store));
        Assert.Throws<InvalidOperationException>(() => PathRules.DeleteInside([store], Path.Combine(store, "..", "outside")));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task Inline_paths_that_leave_the_folder_are_refused()
    {
        await using var h = await StoreHarness.OpenAsync();
        foreach (var path in new[] { "../x.html", "..\\x.html", "/abs.html", "C:\\x.html", "aux.html", "a/./b.html" })
        {
            var error = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.CreateAsync(new CreateArtifactRequest("bad", Files:
                [new ArtifactFile("index.html", Html.Page("x"), null), new ArtifactFile(path, "x", null)])));
            Assert.Equal(ArtefactusException.InvalidArgument, error.Code);
        }

        Assert.False(File.Exists(Path.Combine(h.Paths.Store, "x.html")));
        Assert.Empty((await h.Store.ListAsync(new ArtifactQuery())).Items);
    }

    [Fact]
    public async Task Content_requests_that_leave_the_artifact_return_nothing()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("Safe"));
        var other = await h.PublishedAsync(Html.Page("Other secret"));
        File.WriteAllText(Path.Combine(h.Paths.Root, "secret.txt"), "secret");

        foreach (var path in new[]
                 {
                     "../index.html", "..\\..\\secret.txt", "../../../secret.txt", "/index.html", "C:\\Windows\\win.ini",
                     $"../../{other.Id}/current/index.html", "con", "index.html/", "a//b",
                 })
        {
            Assert.Null(await h.ReadAsync(created.Id, null, path));
            Assert.Null(await h.ReadAsync(created.Id, 1, path));
        }

        Assert.Null(await h.ReadAsync("not-an-id"));
        Assert.Null(await h.ReadAsync(Ulid.New().ToString()));
        Assert.Null(await h.ReadAsync(created.Id, 0));
        Assert.Null(await h.ReadAsync(created.Id, 7));
    }

    [Fact]
    public async Task A_zip_with_hostile_entries_never_writes_outside_when_unpacked()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("Zip"));
        h.Clock.Advance(TimeSpan.FromDays(30));
        await h.Store.RunOnceAsync();
        Assert.False((await h.Store.GetAsync(created.Id))!.Summary.Hot);

        var zipPath = h.Paths.VersionZip(created.Id, 1);
        File.Delete(zipPath);
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            Write(zip, "index.html", Html.Page("Zip"));
            Write(zip, "../escaped.txt", "evil");
            Write(zip, "..\\..\\escaped2.txt", "evil");
            Write(zip, "/rooted.txt", "evil");
            Write(zip, "C:/drive.txt", "evil");
            Write(zip, "sub/../../escaped3.txt", "evil");
            Write(zip, "nul.txt", "evil");
        }

        Assert.Contains("Zip", await h.ReadAsync(created.Id));
        var folder = h.Paths.ArtifactFolder(created.Id);
        Assert.False(File.Exists(Path.Combine(folder, "escaped.txt")));
        Assert.False(File.Exists(Path.Combine(h.Paths.Store, "escaped2.txt")));
        Assert.False(File.Exists(Path.Combine(h.Paths.Store, "escaped3.txt")));
        Assert.Equal(["index.html"], Directory.EnumerateFiles(h.Working(created.Id), "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(h.Working(created.Id), f)));
        Assert.Null(await h.ReadAsync(created.Id, 1, "../escaped.txt"));
    }

    [Fact]
    public async Task Links_inside_the_working_folder_are_refused_and_not_followed()
    {
        await using var h = await StoreHarness.OpenAsync();
        var created = await h.PublishedAsync(Html.Page("Linked"));
        var target = h.Root.Outside("target");
        File.WriteAllText(Path.Combine(target, "secret.txt"), "secret");
        var link = Path.Combine(h.Working(created.Id), "linked");
        if (!Links.TryCreateDirectoryLink(link, target)) return;

        Assert.Null(await h.ReadAsync(created.Id, null, "linked/secret.txt"));
        var error = await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.PublishAsync(created.Id));
        Assert.Contains("link", error.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<ArtefactusException>(() => h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id,
            Files: [new ArtifactFile("linked/new.txt", "x", null)])));
        Assert.False(File.Exists(Path.Combine(target, "new.txt")));

        // replace_all removes the link itself and never what it points to.
        await h.Store.UpdateAsync(new UpdateArtifactRequest(created.Id, Files: [new ArtifactFile("index.html", Html.Page("Clean"), null)],
            ReplaceAll: true));
        Assert.False(Directory.Exists(link));
        Assert.True(File.Exists(Path.Combine(target, "secret.txt")));
    }

    static void Write(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(text);
    }
}
