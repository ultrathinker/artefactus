namespace Artefactus.Desktop.Tests;

public sealed class NavigationPolicyTests
{
    const string Id = "01JDAAAAAAAAAAAAAAAAAA0001";

    [Theory]
    [InlineData("http://01jdaaaaaaaaaaaaaaaaaa0001.localhost:39301/index.html", true)]
    [InlineData("http://01JDAAAAAAAAAAAAAAAAAA0001.localhost:39301/sub/page.html?x=1#top", true)]
    [InlineData("http://01jdaaaaaaaaaaaaaaaaaa0001-v3.localhost:39301/index.html", true)]
    [InlineData("http://01jdaaaaaaaaaaaaaaaaaa0001-v12.localhost:39301/", true)]
    [InlineData("about:blank", true)]
    [InlineData("http://01jdaaaaaaaaaaaaaaaaaa0001-v0.localhost:39301/", false)]
    [InlineData("http://01jdaaaaaaaaaaaaaaaaaa0001-vx.localhost:39301/", false)]
    [InlineData("http://01jdaaaaaaaaaaaaaaaaaa0002.localhost:39301/", false)]
    [InlineData("http://01jdaaaaaaaaaaaaaaaaaa0001.localhost:39300/mcp", false)]
    [InlineData("https://01jdaaaaaaaaaaaaaaaaaa0001.localhost:39301/", false)]
    [InlineData("http://user@01jdaaaaaaaaaaaaaaaaaa0001.localhost:39301/", false)]
    [InlineData("http://127.0.0.1:39301/", false)]
    [InlineData("https://example.org/", false)]
    [InlineData("file:///C:/Windows/win.ini", false)]
    [InlineData("data:text/html,hi", false)]
    [InlineData("javascript:alert(1)", false)]
    public void An_artifact_may_only_navigate_inside_its_own_origins(string address, bool allowed) =>
        Assert.Equal(allowed, NavigationPolicy.ForArtifact(Id, 39301).Allows(new Uri(address)));

    [Theory]
    [InlineData("data:text/html;charset=utf-8;base64,PGgxPg==", true)]
    [InlineData("about:blank", true)]
    [InlineData("https://example.org/", false)]
    [InlineData("http://00000000000000000000000000.localhost:39301/", false)]
    public void A_template_preview_allows_only_its_inline_document(string address, bool allowed) =>
        Assert.Equal(allowed, NavigationPolicy.ForTemplatePreview().Allows(new Uri(address)));

    [Theory]
    [InlineData("http://01jdaaaaaaaaaaaaaaaaaa0001.localhost:39301/widget.html", true)]
    [InlineData("http://01jdaaaaaaaaaaaaaaaaaa0001-v2.localhost:39301/widget.html", true)]
    [InlineData("about:blank", true)]
    [InlineData("about:srcdoc", true)]
    [InlineData("data:text/html,made-by-the-page", true)]
    [InlineData("blob:http://01jdaaaaaaaaaaaaaaaaaa0001.localhost:39301/4f2a9c1e-8b1d-4c55-9d1e-2f7a3b6c9e10", true)]
    [InlineData("blob:https://attacker.example/4f2a9c1e-8b1d-4c55-9d1e-2f7a3b6c9e10", false)]
    [InlineData("https://attacker.example/login", false)]
    [InlineData("http://01jdaaaaaaaaaaaaaaaaaa0002.localhost:39301/", false)]
    [InlineData("http://127.0.0.1:39300/mcp", false)]
    [InlineData("file:///C:/Windows/win.ini", false)]
    public void A_frame_may_hold_only_the_artifact_own_documents(string address, bool allowed) =>
        Assert.Equal(allowed, NavigationPolicy.ForArtifact(Id, 39301).AllowsFrame(new Uri(address)));

    [Fact]
    public void Frames_of_a_template_preview_or_an_empty_view_hold_only_inline_documents()
    {
        Assert.True(NavigationPolicy.ForTemplatePreview().AllowsFrame(new Uri("about:srcdoc")));
        Assert.False(NavigationPolicy.ForTemplatePreview().AllowsFrame(new Uri("https://example.org/")));
        Assert.False(NavigationPolicy.Nothing.AllowsFrame(new Uri("http://01jdaaaaaaaaaaaaaaaaaa0001.localhost:39301/")));
        Assert.False(NavigationPolicy.Nothing.AllowsFrame(null));
    }

    [Fact]
    public void Nothing_shown_allows_only_about_blank()
    {
        Assert.True(NavigationPolicy.Nothing.Allows(new Uri("about:blank")));
        Assert.False(NavigationPolicy.Nothing.Allows(new Uri("http://01jdaaaaaaaaaaaaaaaaaa0001.localhost:39301/")));
        Assert.False(NavigationPolicy.Nothing.Allows(null));
    }
}
