using System.Text;
using System.Text.Json.Nodes;
using Artefactus.Core;

namespace Artefactus.Server.Tests;

public class McpToolTests
{
    const string Page = "<!doctype html><html><head><title>Agent page</title></head><body><p>hello</p></body></html>";

    [Fact]
    public async Task Style_guide_and_templates()
    {
        await using var h = await ServerHarness.StartAsync();
        var result = await h.CallAsync("get_style_guide");
        Assert.False(result["isError"]!.GetValue<bool>());
        var text = ServerHarness.TextOf(result);
        Assert.Contains("# Style: Artefactus (artefactus) - the owner's main style", text, StringComparison.Ordinal);
        Assert.Contains("Use cards and KPI tiles.", text, StringComparison.Ordinal);
        Assert.Contains("cdnjs.cloudflare.com", text, StringComparison.Ordinal);
        Assert.Contains("- report: Report", text, StringComparison.Ordinal);
        Assert.Contains("/_kit/artefactus/artefactus.css", text, StringComparison.Ordinal);
        Assert.Contains("- html-reports: HTML reports - Dark reports.", text, StringComparison.Ordinal);
        var structured = result["structuredContent"]!;
        Assert.Equal("artefactus", structured["style"]!.GetValue<string>());
        Assert.Equal("/_kit/artefactus/", structured["kit_url"]!.GetValue<string>());

        var other = await h.OkAsync("get_style_guide", Json.Args(("style", "HTML-REPORTS")));
        Assert.Equal("html-reports", other["style"]!.GetValue<string>());
        Assert.False(other["main"]!.GetValue<bool>());

        var missing = await h.ErrorAsync("get_style_guide", Json.Args(("style", "nope")));
        Assert.Equal("not_found", missing["error"]!.GetValue<string>());
        Assert.Contains("artefactus", missing["hint"]!.GetValue<string>(), StringComparison.Ordinal);

        var template = await h.CallAsync("get_template", Json.Args(("name", "report")));
        Assert.Contains("<title>Report template</title>", ServerHarness.TextOf(template), StringComparison.Ordinal);
        Assert.Equal("Report", template["structuredContent"]!["title"]!.GetValue<string>());
        var noTemplate = await h.ErrorAsync("get_template", Json.Args(("style", "artefactus"), ("name", "nope")));
        Assert.Contains("report", noTemplate["hint"]!.GetValue<string>(), StringComparison.Ordinal);
        await h.ErrorAsync("get_template", Json.Args(("style", "artefactus")));
    }

    [Fact]
    public async Task Style_guide_without_packs_still_gives_the_rules()
    {
        await using var h = await ServerHarness.StartAsync(makeStyles: _ => { });
        var result = await h.CallAsync("get_style_guide");
        Assert.False(result["isError"]!.GetValue<bool>());
        Assert.Contains("No style packs", ServerHarness.TextOf(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Local_agent_flow_create_write_publish_edit_publish()
    {
        await using var h = await ServerHarness.StartAsync();
        var created = await h.OkAsync("create_artifact", Json.New(("title", "Local report"), ("project", "alpha"), ("category", "Reports"),
            ("tags", Json.Strings("Q1", "sales"))));
        Assert.Equal("draft", created["state"]!.GetValue<string>());
        var id = created["id"]!.GetValue<string>();
        var path = created["path"]!.GetValue<string>();
        Assert.Equal(h.Paths.WorkingFolder(id), path);
        Assert.Equal($"http://{id.ToLowerInvariant()}.localhost:{h.Server.ContentPort}/index.html", created["url"]!.GetValue<string>());
        Assert.Contains("publish_artifact", created["next"]!.GetValue<string>(), StringComparison.Ordinal);

        File.WriteAllText(Path.Combine(path, "index.html"), Page);
        var published = await h.OkAsync("publish_artifact", Json.Args(("id", id), ("note", "first")));
        Assert.Equal(1, published["version"]!.GetValue<int>());
        Assert.Empty(published["warnings"]!.AsArray());

        var again = await h.OkAsync("publish_artifact", Json.Args(("id", id)));
        Assert.Equal(1, again["version"]!.GetValue<int>());
        Assert.Single(again["warnings"]!.AsArray());

        var edit = await h.OkAsync("edit_artifact", Json.Args(("id", id)));
        Assert.Equal(path, edit["path"]!.GetValue<string>());
        File.WriteAllText(Path.Combine(path, "index.html"), Page.Replace("hello", "hello again", StringComparison.Ordinal));
        var second = await h.OkAsync("publish_artifact", Json.Args(("id", id), ("note", "second")));
        Assert.Equal(2, second["version"]!.GetValue<int>());

        var details = await h.OkAsync("get_artifact", Json.Args(("id", id), ("include_entry", true)));
        Assert.Equal("Local report", details["title"]!.GetValue<string>());
        Assert.Equal("Reports", details["category"]!.GetValue<string>());
        Assert.Equal(["q1", "sales"], details["tags"]!.AsArray().Select(t => t!.GetValue<string>()));
        Assert.Equal(2, details["versions"]!.AsArray().Count);
        Assert.Equal("index.html", details["files"]![0]!["path"]!.GetValue<string>());
        Assert.Contains("hello again", details["entry_text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(path, details["path"]!.GetValue<string>());

        var old = await h.OkAsync("get_artifact", Json.Args(("id", id), ("version", 1), ("path", "index.html")));
        Assert.DoesNotContain("hello again", old["file"]!["text"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Network_agent_flow_with_html_files_and_update()
    {
        await using var h = await ServerHarness.StartAsync(allowLan: true);
        var remote = ServerHarness.FromNetwork(FixedToken.Value);
        var png = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 1, 2 };
        var created = await h.OkAsync("create_artifact", Json.New(
            ("title", "Remote dashboard"),
            ("html", Page.Replace("<p>hello</p>", "<img src=\"img/logo.png\">", StringComparison.Ordinal)),
            ("files", new JsonArray(new JsonObject { ["path"] = "img/logo.png", ["base64"] = Convert.ToBase64String(png) })),
            ("author", "GLM")), remote);
        Assert.Equal("published", created["state"]!.GetValue<string>());
        Assert.Null(created["path"]);
        var id = created["id"]!.GetValue<string>();
        Assert.Empty(created["warnings"]!.AsArray());

        var edit = await h.OkAsync("edit_artifact", Json.Args(("id", id)), remote);
        Assert.Null(edit["path"]);
        Assert.Contains("update_artifact", edit["next"]!.GetValue<string>(), StringComparison.Ordinal);

        var binary = await h.OkAsync("get_artifact", Json.Args(("id", id), ("path", "img/logo.png")), remote);
        Assert.Null(binary["path"]);
        Assert.Equal(png, Convert.FromBase64String(binary["file"]!["base64"]!.GetValue<string>()));

        var updated = await h.OkAsync("update_artifact", Json.Args(("id", id), ("html", Page), ("note", "simpler"), ("project", "beta")), remote);
        Assert.Equal(2, updated["version"]!.GetValue<int>());
        Assert.True(updated["published"]!.GetValue<bool>());

        var metadataOnly = await h.OkAsync("update_artifact", Json.Args(("id", id), ("title", "Renamed")), remote);
        Assert.Equal(2, metadataOnly["version"]!.GetValue<int>());
        Assert.False(metadataOnly["published"]!.GetValue<bool>());

        var replaced = await h.OkAsync("update_artifact", Json.Args(("id", id), ("replace_all", true),
            ("files", new JsonArray(new JsonObject { ["path"] = "index.html", ["text"] = Page }))), remote);
        Assert.Equal(3, replaced["version"]!.GetValue<int>());
        var files = (await h.OkAsync("get_artifact", Json.Args(("id", id)), remote))["files"]!.AsArray();
        Assert.Single(files);

        var import = await h.ErrorAsync("import_path", Json.Args(("path", "C:\\x.html")), remote);
        Assert.Contains("only for agents", import["message"]!.GetValue<string>(), StringComparison.Ordinal);

        var summary = (await h.Store.GetAsync(id))!.Summary;
        Assert.Equal("Renamed", summary.Title);
        Assert.Equal("beta", summary.Project);
        Assert.Equal("GLM", summary.Author);
    }

    [Fact]
    public async Task Client_id_makes_retries_safe()
    {
        await using var h = await ServerHarness.StartAsync();
        var id = Ulid.New().ToString();
        var args = Json.New(("title", "Retry"), ("html", Page), ("id", id));
        var first = await h.OkAsync("create_artifact", args);
        var second = await h.OkAsync("create_artifact", Json.New(("title", "Retry"), ("html", Page), ("id", id)));
        Assert.Equal(first["id"]!.GetValue<string>(), second["id"]!.GetValue<string>());
        Assert.Single((await h.Store.ListAsync(new ArtifactQuery())).Items);

        var clash = await h.ErrorAsync("create_artifact", Json.New(("title", "Other"), ("html", Page), ("id", id)));
        Assert.Equal("conflict", clash["error"]!.GetValue<string>());

        await h.Store.SoftDeleteAsync(id);
        var trashed = await h.ErrorAsync("create_artifact", Json.New(("title", "Retry"), ("html", Page), ("id", id)));
        Assert.Equal("in_trash", trashed["error"]!.GetValue<string>());
        Assert.Contains("different id", trashed["hint"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_and_facets_help_agents_reuse_names()
    {
        await using var h = await ServerHarness.StartAsync();
        for (var i = 0; i < 5; i++)
        {
            await h.OkAsync("create_artifact", Json.New(("title", "Report " + i), ("html", Page), ("project", i < 3 ? "alpha" : "beta"),
                ("category", i % 2 == 0 ? "Reports" : "Dashboards"), ("tags", Json.Strings("t" + (i % 2)))));
            h.Clock.UtcNow += TimeSpan.FromMinutes(1);
        }

        var facets = await h.OkAsync("list_facets");
        Assert.Equal("alpha", facets["projects"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(3, facets["projects"]![0]!["count"]!.GetValue<int>());
        Assert.Equal(2, facets["categories"]!.AsArray().Count);
        Assert.Equal(2, facets["tags"]!.AsArray().Count);

        var first = await h.OkAsync("list_artifacts", Json.Args(("limit", 2)));
        Assert.Equal(["Report 4", "Report 3"], first["items"]!.AsArray().Select(i => i!["title"]!.GetValue<string>()));
        var cursor = first["next_cursor"]!.GetValue<string>();
        var second = await h.OkAsync("list_artifacts", Json.Args(("limit", 2), ("cursor", cursor)));
        Assert.Equal(["Report 2", "Report 1"], second["items"]!.AsArray().Select(i => i!["title"]!.GetValue<string>()));

        var reports = await h.OkAsync("list_artifacts", Json.Args(("category", "reports"), ("project", "alpha")));
        Assert.Equal(["Report 2", "Report 0"], reports["items"]!.AsArray().Select(i => i!["title"]!.GetValue<string>()));
        var tagged = await h.OkAsync("list_artifacts", Json.Args(("tag", "T1"), ("query", "report")));
        Assert.Equal(2, tagged["items"]!.AsArray().Count);
        var unknown = await h.OkAsync("list_artifacts", Json.Args(("category", "nope")));
        Assert.Empty(unknown["items"]!.AsArray());
        Assert.Contains("list_facets", unknown["note"]!.GetValue<string>(), StringComparison.Ordinal);

        await h.ErrorAsync("list_artifacts", Json.Args(("cursor", "garbage")));
        await h.ErrorAsync("list_artifacts", Json.Args(("limit", 500)));
    }

    [Fact]
    public async Task Import_path_copies_a_local_file()
    {
        await using var h = await ServerHarness.StartAsync();
        var source = Path.Combine(h.Root, "outside", "old-report.html");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        File.WriteAllText(source, Page);
        var imported = await h.OkAsync("import_path", Json.New(("path", source), ("project", "archive")));
        Assert.Equal(1, imported["version"]!.GetValue<int>());
        var summary = (await h.Store.GetAsync(imported["id"]!.GetValue<string>()))!.Summary;
        Assert.Equal("Agent page", summary.Title);
        Assert.Equal("Report", summary.Headline);
        Assert.Equal(Json.Description, summary.Description);
        Assert.Equal(ArtifactSource.Import, summary.Source);
        Assert.Equal("archive", summary.Project);
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task The_texts_of_the_card_are_required_and_have_to_fit_the_card()
    {
        await using var h = await ServerHarness.StartAsync();
        const string title = "How to connect payments on example.org";

        var noHeadline = await h.ErrorAsync("create_artifact", Json.Args(("title", title), ("description", Json.Description), ("html", Page)));
        Assert.Equal("invalid_argument", noHeadline["error"]!.GetValue<string>());
        Assert.Contains("'headline' is required", noHeadline["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("1-2 words", noHeadline["hint"]!.GetValue<string>(), StringComparison.Ordinal);

        var noDescription = await h.ErrorAsync("create_artifact", Json.Args(("title", title), ("headline", "Billing"), ("html", Page)));
        Assert.Contains("'description' is required", noDescription["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("90-160", noDescription["hint"]!.GetValue<string>(), StringComparison.Ordinal);

        var phrase = await h.ErrorAsync("create_artifact", Json.New(("title", title), ("headline", "How to connect"), ("html", Page)));
        Assert.Contains("3 words", phrase["message"]!.GetValue<string>(), StringComparison.Ordinal);
        var longWord = await h.ErrorAsync("create_artifact", Json.New(("title", title), ("headline", "Internationalisation"), ("html", Page)));
        Assert.Contains("20 characters", longWord["message"]!.GetValue<string>(), StringComparison.Ordinal);
        var shortText = await h.ErrorAsync("create_artifact", Json.New(("title", title), ("description", "Too short. Really."), ("html", Page)));
        Assert.Contains("18 characters", shortText["message"]!.GetValue<string>(), StringComparison.Ordinal);
        var oneSentence = await h.ErrorAsync("create_artifact", Json.New(("title", title), ("description", "Compares four payment services for the site and shows the fees on small and large payments in one table"), ("html", Page)));
        Assert.Contains("1 sentence;", oneSentence["message"]!.GetValue<string>(), StringComparison.Ordinal);
        var fourSentences = await h.ErrorAsync("create_artifact", Json.New(("title", title), ("description", "Compares four payment services. Shows the fees. Explains the taxes in plain words. Ends with a plan of steps."), ("html", Page)));
        Assert.Contains("4 sentences", fourSentences["message"]!.GetValue<string>(), StringComparison.Ordinal);
        var draftToo = await h.ErrorAsync("create_artifact", Json.Args(("title", title)));
        Assert.Contains("headline", draftToo["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Empty((await h.Store.ListAsync(new ArtifactQuery())).Items);

        var created = await h.OkAsync("create_artifact", Json.Args(("title", title), ("headline", " Billing "),
            ("description", Json.Description), ("html", Page)));
        var id = created["id"]!.GetValue<string>();
        var got = await h.OkAsync("get_artifact", Json.Args(("id", id)));
        Assert.Equal("Billing", got["headline"]!.GetValue<string>());
        Assert.Equal(Json.Description, got["description"]!.GetValue<string>());
        var found = (await h.OkAsync("list_artifacts", Json.Args(("query", "billing"))))["items"]!.AsArray();
        Assert.Equal("Billing", Assert.Single(found)!["headline"]!.GetValue<string>());

        // Later changes: the texts can be replaced, within the same rules, and not taken away.
        var renamed = await h.OkAsync("update_artifact", Json.Args(("id", id), ("headline", "Checkout")));
        Assert.False(renamed["published"]!.GetValue<bool>());
        Assert.Equal("Checkout", (await h.Store.GetAsync(id))!.Summary.Headline);
        var badText = await h.ErrorAsync("update_artifact", Json.Args(("id", id), ("description", "Short.")));
        Assert.Contains("characters", badText["message"]!.GetValue<string>(), StringComparison.Ordinal);
        var emptied = await h.ErrorAsync("update_artifact", Json.Args(("id", id), ("headline", "")));
        Assert.Contains("empty", emptied["message"]!.GetValue<string>(), StringComparison.Ordinal);
        var summary = (await h.Store.GetAsync(id))!.Summary;
        Assert.Equal(("Checkout", Json.Description), (summary.Headline, summary.Description));

        var source = Path.Combine(h.Root, "outside", "page.html");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        File.WriteAllText(source, Page);
        var bareImport = await h.ErrorAsync("import_path", Json.Args(("path", source)));
        Assert.Contains("'headline' is required", bareImport["message"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tool_errors_explain_what_to_fix()
    {
        await using var h = await ServerHarness.StartAsync();
        var missing = await h.CallAsync("publish_artifact", Json.Args(("id", Ulid.New().ToString())));
        Assert.True(missing["isError"]!.GetValue<bool>());
        Assert.Contains("Fix:", ServerHarness.TextOf(missing), StringComparison.Ordinal);
        Assert.Equal("not_found", missing["structuredContent"]!["error"]!.GetValue<string>());

        var badId = await h.ErrorAsync("get_artifact", Json.Args(("id", "nope")));
        Assert.Equal("not_found", badId["error"]!.GetValue<string>());

        var unknownField = await h.ErrorAsync("create_artifact", Json.New(("title", "x"), ("colour", "red")));
        Assert.Contains("colour", unknownField["message"]!.GetValue<string>(), StringComparison.Ordinal);

        var longTitle = await h.ErrorAsync("create_artifact", Json.New(("title", new string('x', 201))));
        Assert.Equal("invalid_argument", longTitle["error"]!.GetValue<string>());

        var noTitle = await h.ErrorAsync("create_artifact", Json.Args(("html", Page)));
        Assert.Contains("title", noTitle["message"]!.GetValue<string>(), StringComparison.Ordinal);

        var wrongType = await h.ErrorAsync("create_artifact", Json.New(("title", "x"), ("tags", "a,b")));
        Assert.Contains("array", wrongType["message"]!.GetValue<string>(), StringComparison.Ordinal);

        var both = await h.ErrorAsync("create_artifact", Json.New(("title", "x"), ("html", Page),
            ("files", new JsonArray(new JsonObject { ["path"] = "index.html", ["text"] = Page }))));
        Assert.Contains("once", both["hint"]!.GetValue<string>(), StringComparison.Ordinal);

        var badBase64 = await h.ErrorAsync("create_artifact", Json.New(("title", "x"),
            ("files", new JsonArray(new JsonObject { ["path"] = "index.html", ["base64"] = "***" }))));
        Assert.Contains("base64", badBase64["message"]!.GetValue<string>(), StringComparison.Ordinal);

        var traversal = await h.ErrorAsync("create_artifact", Json.New(("title", "x"),
            ("files", new JsonArray(new JsonObject { ["path"] = "../index.html", ["text"] = Page }))));
        Assert.Equal("invalid_argument", traversal["error"]!.GetValue<string>());

        var created = await h.OkAsync("create_artifact", Json.New(("title", "x"), ("html", Page)));
        var noFile = await h.ErrorAsync("get_artifact", Json.Args(("id", created["id"]!.GetValue<string>()), ("path", "nope.css")));
        Assert.Equal("not_found", noFile["error"]!.GetValue<string>());
        var noVersion = await h.ErrorAsync("get_artifact", Json.Args(("id", created["id"]!.GetValue<string>()), ("version", 9)));
        Assert.Contains("Available versions: 1", noVersion["hint"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Large_text_files_are_truncated_for_reading()
    {
        await using var h = await ServerHarness.StartAsync();
        var big = new StringBuilder(Page);
        while (big.Length < 300 * 1024) big.Append("<p>0123456789 abcdefghij</p>\n");
        var created = await h.OkAsync("create_artifact", Json.New(("title", "big"), ("html", big.ToString())));
        var read = await h.OkAsync("get_artifact", Json.Args(("id", created["id"]!.GetValue<string>()), ("path", "index.html")));
        Assert.True(read["file"]!["truncated"]!.GetValue<bool>());
        Assert.Equal(200 * 1024, Encoding.UTF8.GetByteCount(read["file"]!["text"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Calls_are_logged_without_content()
    {
        await using var h = await ServerHarness.StartAsync();
        var secret = "secret-body-" + Guid.NewGuid().ToString("N");
        var created = await h.OkAsync("create_artifact", Json.New(("title", "logged"), ("html", "<title>t</title>" + secret)));
        var id = created["id"]!.GetValue<string>();
        var folder = Log.Folder!;
        var lines = Directory.EnumerateFiles(folder, "calls-*.log").SelectMany(ReadShared).ToList();
        Assert.Contains(lines, l => l.Contains("create_artifact id=" + id + " -> ok v1", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains(secret, StringComparison.Ordinal));
    }

    static IEnumerable<string> ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line) lines.Add(line);
        return lines;
    }

    sealed class RecordingPresenter : IArtifactPresenter
    {
        public List<ShowArtifactRequest> Requests { get; } = [];

        public Task<ShowArtifactResult> ShowAsync(ShowArtifactRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            return Task.FromResult(new ShowArtifactResult(true, request.HasPlace ? true : null, "shown"));
        }
    }

    [Fact]
    public async Task Show_artifact_brings_the_window_forward_on_an_existing_artifact()
    {
        await using var h = await ServerHarness.StartAsync();
        var created = await h.OkAsync("create_artifact", Json.New(("title", "Shown page"), ("html", Page)));
        var id = created["id"]!.GetValue<string>();

        var none = await h.ErrorAsync("show_artifact", Json.Args(("id", id)));
        Assert.Equal("invalid_argument", none["error"]!.GetValue<string>());

        var presenter = new RecordingPresenter();
        h.Server.Presenter = presenter;
        var shown = await h.OkAsync("show_artifact", Json.Args(("id", id), ("text", "hello")));
        Assert.True(shown["shown"]!.GetValue<bool>());
        Assert.True(shown["place_found"]!.GetValue<bool>());
        Assert.Equal(new ShowArtifactRequest(id, null, "hello", null), presenter.Requests.Single());

        var missing = await h.ErrorAsync("show_artifact", Json.Args(("id", "01ARZ3NDEKTSV4RRFFQ69G5FAV")));
        Assert.Equal("not_found", missing["error"]!.GetValue<string>());
    }
}
