using Artefactus.Desktop.Tests.Fakes;

namespace Artefactus.Desktop.Tests;

public sealed class StylesGalleryTests
{
    [Fact]
    public void The_main_pack_comes_first_and_its_first_template_is_shown()
    {
        var styles = new FakeStyleRegistry();
        var gallery = new StylesGalleryViewModel(styles, new FakeSettingsStore(SampleData.Settings(41001)));

        gallery.Reload();

        Assert.Equal("artefactus", gallery.Items[0].Pack.Id);
        Assert.True(gallery.Items[0].IsHeader);
        Assert.True(gallery.Items[0].IsMain);
        Assert.Equal("report", gallery.Selected?.Template?.Name);
        Assert.True(gallery.SelectedIsMain);
        var preview = gallery.Preview!;
        Assert.Equal(new Uri("http://00000000000000000000000000.localhost:41001/"), preview.BaseUri);
        Assert.Contains("<head><base href=\"http://00000000000000000000000000.localhost:41001/\">", preview.Html, StringComparison.Ordinal);
        Assert.Contains("/_kit/artefactus/style.css", preview.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void Making_another_pack_main_tells_the_registry_and_moves_the_badge()
    {
        var styles = new FakeStyleRegistry();
        var gallery = new StylesGalleryViewModel(styles, new FakeSettingsStore());
        gallery.Reload();

        gallery.Selected = gallery.Items.Single(i => i.Template?.Name == "code-review");
        Assert.False(gallery.SelectedIsMain);
        Assert.Contains("Code review", gallery.Preview!.Html, StringComparison.Ordinal);

        gallery.MakeMain();

        Assert.Equal(["anthropic-html"], styles.MainStyleChanges);
        Assert.True(gallery.SelectedIsMain);
        Assert.Equal("code-review", gallery.Selected?.Template?.Name);
        Assert.Equal("anthropic-html", gallery.Items[0].Pack.Id);
        Assert.True(gallery.Items.Where(i => i.Pack.Id == "anthropic-html").All(i => i.IsMain));
    }

    [Fact]
    public void A_pack_header_shows_no_preview()
    {
        var gallery = new StylesGalleryViewModel(new FakeStyleRegistry(), new FakeSettingsStore());
        gallery.Reload();
        gallery.Selected = gallery.Items.First(i => i.IsHeader && i.Pack.Id == "anthropic-html");
        Assert.Null(gallery.Preview);
    }

    [Theory]
    [InlineData("<html><HEAD lang=\"en\"><title>x</title></HEAD></html>", "<HEAD lang=\"en\"><base href=")]
    [InlineData("<html><body>x</body></html>", "<html><head><base href=")]
    [InlineData("<p>bare</p>", "<base href=")]
    public void The_base_goes_first_in_the_head(string html, string expectedStart)
    {
        var result = StylesGalleryViewModel.WithBase(html, new Uri("http://00000000000000000000000000.localhost:39301/"));
        Assert.Contains(expectedStart, result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_styles_mode_of_the_main_model_reloads_the_gallery()
    {
        using var harness = new Harness();
        await harness.Model.InitializeAsync();
        harness.Model.ToggleStyles();
        Assert.Equal(MainMode.Styles, harness.Model.Mode);
        Assert.NotEmpty(harness.Model.Gallery.Items);
        harness.Model.ToggleStyles();
        Assert.Equal(MainMode.Feed, harness.Model.Mode);
    }
}
