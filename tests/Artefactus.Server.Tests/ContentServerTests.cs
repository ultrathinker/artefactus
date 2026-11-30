using System.Net;
using Artefactus.Core;

namespace Artefactus.Server.Tests;

public class ContentServerTests
{
    static async Task<string> PublishAsync(ServerHarness h, string html, params ArtifactFile[] extra)
    {
        var created = await h.Store.CreateAsync(new CreateArtifactRequest("Page",
            Files: [new ArtifactFile("index.html", html, null), .. extra]));
        return created.Id;
    }

    [Fact]
    public async Task Each_artifact_is_served_on_its_own_origin()
    {
        await using var h = await ServerHarness.StartAsync();
        var a = await PublishAsync(h, "<title>A</title>alpha", new ArtifactFile("css/site.css", "body{}", null),
            new ArtifactFile("data.json", "{}", null), new ArtifactFile("pic.svg", "<svg/>", null));
        var b = await PublishAsync(h, "<title>B</title>bravo");

        using (var root = await h.GetContentAsync(h.HostOf(a), "/"))
        {
            Assert.Equal(HttpStatusCode.OK, root.StatusCode);
            Assert.Contains("alpha", await root.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Equal("text/html; charset=utf-8", root.Content.Headers.ContentType!.ToString());
            Assert.Equal("no-store", root.Headers.CacheControl!.ToString());
            Assert.Equal("nosniff", root.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("no-referrer", root.Headers.GetValues("Referrer-Policy").Single());
        }

        using (var css = await h.GetContentAsync(h.HostOf(a), "/css/site.css"))
            Assert.Equal("text/css; charset=utf-8", css.Content.Headers.ContentType!.ToString());
        using (var json = await h.GetContentAsync(h.HostOf(a), "/data.json"))
            Assert.Equal("application/json; charset=utf-8", json.Content.Headers.ContentType!.ToString());
        using (var svg = await h.GetContentAsync(h.HostOf(a), "/pic.svg"))
            Assert.Equal("image/svg+xml; charset=utf-8", svg.Content.Headers.ContentType!.ToString());

        using (var upper = await h.GetContentAsync(a + ".localhost:" + h.Server.ContentPort, "/index.html"))
            Assert.Equal(HttpStatusCode.OK, upper.StatusCode);

        using (var other = await h.GetContentAsync(h.HostOf(b), "/"))
            Assert.Contains("bravo", await other.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // B's host never serves A's files.
        using (var cross = await h.GetContentAsync(h.HostOf(b), "/css/site.css"))
            Assert.Equal(HttpStatusCode.NotFound, cross.StatusCode);
        using (var crossPath = await h.GetContentAsync(h.HostOf(b), $"/../{a}/current/index.html"))
            Assert.Equal(HttpStatusCode.NotFound, crossPath.StatusCode);
    }

    [Fact]
    public async Task Version_hosts_serve_stored_versions_as_immutable()
    {
        await using var h = await ServerHarness.StartAsync();
        var id = await PublishAsync(h, "<title>v1</title>first");
        await h.Store.UpdateAsync(new UpdateArtifactRequest(id, Files: [new ArtifactFile("index.html", "<title>v2</title>second", null)]));

        using (var v1 = await h.GetContentAsync(h.HostOf(id, 1), "/"))
        {
            Assert.Equal(HttpStatusCode.OK, v1.StatusCode);
            Assert.Contains("first", await v1.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Contains("immutable", v1.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
        }

        using (var v2 = await h.GetContentAsync(h.HostOf(id, 2), "/index.html"))
            Assert.Contains("second", await v2.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using (var v3 = await h.GetContentAsync(h.HostOf(id, 3), "/"))
            Assert.Equal(HttpStatusCode.NotFound, v3.StatusCode);
    }

    [Fact]
    public async Task Version_hosts_never_unpack_and_never_mark_seen()
    {
        await using var h = await ServerHarness.StartAsync();
        var id = await PublishAsync(h, "<title>cold</title>cold");
        h.Clock.UtcNow += TimeSpan.FromDays(30);
        await h.Store.RunOnceAsync();
        Assert.False((await h.Store.GetAsync(id))!.Summary.Hot);

        using (var version = await h.GetContentAsync(h.HostOf(id, 1), "/"))
            Assert.Equal(HttpStatusCode.OK, version.StatusCode);
        var summary = (await h.Store.GetAsync(id))!.Summary;
        Assert.False(summary.Hot);
        Assert.False(summary.Seen);
        Assert.Null(summary.OpenedAt);

        using (var working = await h.GetContentAsync(h.HostOf(id), "/"))
            Assert.Contains("cold", await working.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        summary = (await h.Store.GetAsync(id))!.Summary;
        Assert.True(summary.Hot);
        Assert.False(summary.Seen);
    }

    [Fact]
    public async Task Drafts_are_served_live_from_the_working_folder()
    {
        await using var h = await ServerHarness.StartAsync();
        var draft = await h.Store.CreateAsync(new CreateArtifactRequest("Draft"));
        using (var empty = await h.GetContentAsync(h.HostOf(draft.Id), "/"))
            Assert.Equal(HttpStatusCode.NotFound, empty.StatusCode);
        File.WriteAllText(Path.Combine(draft.WorkingPath, "index.html"), "<title>wip</title>live");
        using var live = await h.GetContentAsync(h.HostOf(draft.Id), "/");
        Assert.Contains("live", await live.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Kit_files_are_served_on_every_artifact_host()
    {
        await using var h = await ServerHarness.StartAsync();
        var id = await PublishAsync(h, "<title>k</title>");
        using (var kit = await h.GetContentAsync(h.HostOf(id), "/_kit/artefactus/artefactus.css"))
        {
            Assert.Equal(HttpStatusCode.OK, kit.StatusCode);
            Assert.Equal("body{color:red}", await kit.Content.ReadAsStringAsync());
            Assert.Equal("text/css; charset=utf-8", kit.Content.Headers.ContentType!.ToString());
            Assert.Contains("max-age", kit.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
        }

        using (var versionKit = await h.GetContentAsync(h.HostOf(id, 1), "/_kit/artefactus/artefactus.css"))
            Assert.Equal(HttpStatusCode.OK, versionKit.StatusCode);

        foreach (var path in new[]
                 {
                     "/_kit/artefactus/../pack.json", "/_kit/artefactus/..%2fpack.json", "/_kit/artefactus/..%5cpack.json",
                     "/_kit/nope/artefactus.css", "/_kit/artefactus/", "/_kit/", "/_kit/html-reports/x.css", "/_kit/artefactus/%2e%2e/GUIDE.md",
                 })
        {
            using var refused = await h.GetContentAsync(h.HostOf(id), path);
            Assert.True(refused.StatusCode == HttpStatusCode.NotFound, path + " -> " + refused.StatusCode);
        }
    }

    [Fact]
    public async Task Traversal_attempts_get_404()
    {
        await using var h = await ServerHarness.StartAsync();
        var id = await PublishAsync(h, "<title>t</title>");
        File.WriteAllText(Path.Combine(h.Paths.Root, "secret.txt"), "secret");
        foreach (var path in new[]
                 {
                     "/../../secret.txt", "/..%2f..%2fsecret.txt", "/%2e%2e/%2e%2e/secret.txt", "/..%5c..%5csecret.txt",
                     "/C:%5cWindows%5cwin.ini", "/%5c%5cserver%5cshare", "/con", "/index.html%00.txt", "/missing.html",
                 })
        {
            using var response = await h.GetContentAsync(h.HostOf(id), path);
            Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, path + " -> " + response.StatusCode);
            Assert.DoesNotContain("secret", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("evil.localhost")]
    [InlineData("01jabcdefghjkmnpqrstvwxyzu.localhost")]
    [InlineData("01jabcdefghjkmnpqrstvwxyz0-v0.localhost")]
    [InlineData("01jabcdefghjkmnpqrstvwxyz0.localhost.")]
    [InlineData("sub.01jabcdefghjkmnpqrstvwxyz0.localhost")]
    [InlineData("01jabcdefghjkmnpqrstvwxyz0.example.com")]
    public async Task Anything_but_an_artifact_host_gets_421(string host)
    {
        await using var h = await ServerHarness.StartAsync();
        using var response = await h.GetContentAsync(host + ":" + h.Server.ContentPort, "/");
        Assert.Equal(HttpStatusCode.MisdirectedRequest, response.StatusCode);
    }

    [Fact]
    public async Task Only_get_and_head_and_the_right_port()
    {
        await using var h = await ServerHarness.StartAsync();
        var id = await PublishAsync(h, "<title>m</title>body");
        using (var post = await h.GetContentAsync(h.HostOf(id), "/", HttpMethod.Post))
            Assert.Equal(HttpStatusCode.MethodNotAllowed, post.StatusCode);
        using (var head = await h.GetContentAsync(h.HostOf(id), "/", HttpMethod.Head))
        {
            Assert.Equal(HttpStatusCode.OK, head.StatusCode);
            Assert.True(head.Content.Headers.ContentLength > 0);
            Assert.Empty(await head.Content.ReadAsByteArrayAsync());
        }

        using (var wrongPort = await h.GetContentAsync(id.ToLowerInvariant() + ".localhost:1", "/"))
            Assert.Equal(HttpStatusCode.MisdirectedRequest, wrongPort.StatusCode);
        using (var noPort = await h.GetContentAsync(id.ToLowerInvariant() + ".localhost", "/"))
            Assert.Equal(HttpStatusCode.OK, noPort.StatusCode);
    }

    [Fact]
    public async Task A_fixed_content_port_answers_on_both_loopback_addresses()
    {
        if (!System.Net.Sockets.Socket.OSSupportsIPv6) return;
        await using var h = await ServerHarness.StartAsync(start: false);
        var probe = new System.Net.Sockets.TcpListener(IPAddress.IPv6Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        h.Settings.Update(s => s with { ContentPort = port });
        await h.Server.StartAsync();
        Assert.True(h.Server.IsRunning, h.Server.LastError);
        Assert.Equal(port, h.Server.ContentPort);

        var id = await PublishAsync(h, "<title>six</title>six");
        foreach (var address in new[] { "127.0.0.1", "[::1]" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://{address}:{port}/");
            request.Headers.Host = h.HostOf(id);
            using var response = await h.Http.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task Trashed_artifacts_are_not_served()
    {
        await using var h = await ServerHarness.StartAsync();
        var id = await PublishAsync(h, "<title>gone</title>");
        await h.Store.SoftDeleteAsync(id);
        using var response = await h.GetContentAsync(h.HostOf(id), "/");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
