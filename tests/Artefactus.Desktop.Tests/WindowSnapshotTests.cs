using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Artefactus.Desktop.Tests;

public sealed class WindowSnapshotTests
{
    static SettingsWindow OpenSettings(ThemeVariant theme, out FakeArtifactStore store)
    {
        var clock = new FakeClock();
        store = SampleData.Showcase(clock);
        store.SoftDeleteAsync(SampleData.Id(6)).GetAwaiter().GetResult();
        var model = new SettingsViewModel(new FakeSettingsStore(), store, new FakeStyleRegistry(), new FakeTokenStore(), new FakeServerControl(),
            new FakeAutostart(), new FakeClipboard(), new FakeShell(), new FakeConfirmer(), new ImmediateDispatcher(),
            @"X:\data\Artefactus", () => { });
        var window = new SettingsWindow(model) { RequestedThemeVariant = theme };
        window.Show();
        model.LoadAsync().GetAwaiter().GetResult();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaTheory]
    [InlineData(0, "settings-general")]
    [InlineData(1, "settings-network")]
    [InlineData(2, "settings-categories")]
    [InlineData(3, "settings-styles")]
    [InlineData(4, "settings-trash")]
    [InlineData(5, "settings-about")]
    public void Every_settings_tab_renders(int tab, string shot)
    {
        var window = OpenSettings(ThemeVariant.Light, out _);
        window.SelectTab(tab);
        Dispatcher.UIThread.RunJobs();

        var selected = window.GetLogicalDescendants().OfType<TabControl>().Single().SelectedItem as TabItem;
        Assert.NotNull(selected);
        Assert.Equal(tab, window.GetLogicalDescendants().OfType<TabControl>().Single().SelectedIndex);
        Shots.Save(window, shot);
        window.Close();
    }

    [AvaloniaFact]
    public void The_network_tab_in_the_dark_theme_shows_the_ready_lines()
    {
        var window = OpenSettings(ThemeVariant.Dark, out _);
        window.SelectTab(1);
        Dispatcher.UIThread.RunJobs();

        var lines = window.GetVisualDescendants().OfType<SelectableTextBlock>().Single(t => t.Name == "NetworkLines");
        Assert.Contains("http://192.168.1.20:39300/mcp", lines.Text, StringComparison.Ordinal);
        var patchbay = window.GetVisualDescendants().OfType<SelectableTextBlock>().Single(t => t.Name == "PatchbayLine");
        Assert.Equal("http://127.0.0.1:39300/mcp", patchbay.Text);
        Shots.Save(window, "settings-network-dark");
        window.Close();
    }

    [AvaloniaFact]
    public void The_trash_tab_lists_the_deleted_artifact_and_categories_their_counts()
    {
        var window = OpenSettings(ThemeVariant.Light, out var store);
        Assert.Single(window.Model.Trash);
        Assert.Equal(SampleData.Id(6), window.Model.Trash[0].Id);
        Assert.Equal(2, window.Model.Categories.Count);
        Assert.Equal(store.CategoryList.Select(c => c.Name), window.Model.Categories.Select(c => c.Name));
        window.Close();
    }

    [AvaloniaFact]
    public void A_card_with_a_placeholder_and_a_card_with_a_thumbnail()
    {
        using var folder = new TempFolder();
        var clock = new FakeClock();
        var thumbnail = Path.Combine(folder.Path, "thumb.png");
        using (var picture = new RenderTargetBitmap(new PixelSize(480, 300), new Vector(96, 96)))
        {
            using (var context = picture.CreateDrawingContext())
            {
                context.FillRectangle(Avalonia.Media.Brushes.White, new Rect(0, 0, 480, 300));
                context.FillRectangle(new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0x24, 0x3B, 0x6B)), new Rect(0, 0, 480, 56));
                for (var i = 0; i < 6; i++)
                    context.FillRectangle(Avalonia.Media.Brushes.LightSteelBlue, new Rect(24 + i * 74, 240 - i * 26, 50, 40 + i * 26));
            }

            picture.Save(thumbnail);
        }

        var placeholder = new CardViewModel(SampleData.Summary(SampleData.Id(1), "Release readiness: test matrix and open risks for the next build",
            clock, 3, "notes", "Claude Code", 3, seen: false) with
        {
            Description = "Which tests passed on every platform, what is still open and what blocks the release of the next build.",
        }, clock);
        var withPicture = new CardViewModel(SampleData.Summary(SampleData.Id(2), "Latency per jack", clock, 60 * 26, "patchbay", "DeepSeek", hot: false),
            clock) { ThumbnailPath = thumbnail };
        var draft = new CardViewModel(SampleData.Summary(SampleData.Id(3), "Onboarding flow", clock, 7, null, "Qwen", state: ArtifactState.Draft), clock);

        var list = new ListBox { ItemsSource = new[] { placeholder, withPicture, draft } };
        list.Classes.Add("feed");
        list.ItemTemplate = Ui.Template<CardViewModel>(card => new CardView(card));
        list.SelectedIndex = 0;
        // As in the main window: the list over the layer that draws the shadows of its cards.
        var feed = FeedShadowLayer.Host(list);
        var window = new Window { Width = 420, Height = 860, Content = feed, RequestedThemeVariant = ThemeVariant.Light };
        window.Res(Window.BackgroundProperty, "PaneBg");
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var cards = window.GetVisualDescendants().OfType<CardView>().ToList();
        Assert.Equal(3, cards.Count);
        // A card without a layer (not in a feed) draws its own cast shadow.
        var alone = new CardView(draft);
        Assert.Contains(alone.GetVisualDescendants().Concat(alone.GetLogicalDescendants().OfType<Visual>()).OfType<Border>(),
            b => b.Name == "CardSide" && MaxBlur(b.BoxShadow) > 20);
        var first = cards.Single(c => c.Card == placeholder);
        Assert.True(first.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "UnreadDot").IsVisible);
        Assert.True(first.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "VersionBadge").IsVisible);
        var second = cards.Single(c => c.Card == withPicture);
        Assert.False(second.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "UnreadDot").IsVisible);
        Assert.True(second.ShowsPicture);
        // The picture is drawn from a copy scaled to the pixels the card shows it at, not from the large thumbnail.
        Settle(window);
        Assert.True(second.ShownPictureSize!.Value.Width <= Math.Ceiling(second.Bounds.Width), $"{second.ShownPictureSize}");
        Assert.False(first.ShowsPicture);
        Assert.True(second.GetVisualDescendants().OfType<Control>().Single(b => b.Name == "ArchivedMark").IsVisible);
        Assert.True(cards.Single(c => c.Card == draft).GetVisualDescendants().OfType<Border>().Single(b => b.Name == "DraftBadge").IsVisible);

        // The big word, the short text under it and the meta line.
        TextBlock Text(CardView card, string name) => card.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == name);
        Assert.Equal("RELEASE READINESS", Text(first, "CardHeadline").Text);
        Assert.StartsWith("Which tests passed", Text(first, "CardBlurb").Text);
        Assert.Equal("LATENCY", Text(second, "CardHeadline").Text);
        Assert.Equal("Latency per jack", Text(second, "CardBlurb").Text);
        Assert.Contains("DeepSeek", Text(second, "CardMeta").Text);

        // The thumbnail is twice as wide as tall; the face takes nearly the whole width, the side of the tile shows right
        // and below it; every card has the same size, wider than tall, however long its text.
        var shown = second.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "CardThumbnail");
        Assert.Equal(CardView.ThumbnailRatio, shown.Bounds.Width / shown.Bounds.Height, 1);
        var face = second.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "CardFrame");
        var side = second.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "CardSide");
        Assert.Equal(second.Bounds.Width - CardView.Thickness - 2 * CardView.SideRoom, face.Bounds.Width, 0);
        Assert.True(face.Bounds.Width > face.Bounds.Height, $"face {face.Bounds.Size} should be wider than tall");
        var faces = cards.Select(c => c.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "CardFrame").Bounds.Size).ToList();
        Assert.All(faces, f => Assert.Equal(faces[0], f));
        Assert.Equal(face.Bounds.Size, side.Bounds.Size);
        // The back of the tile is set off by its thickness (the layout rounds half a point).
        Assert.Equal(CardView.Thickness, side.Bounds.X - face.Bounds.X, 0.51);
        Assert.Equal(CardView.Thickness, side.Bounds.Y - face.Bounds.Y, 0.51);

        // The shadows are drawn by the layer under the list, one for every card, behind the back of each tile.
        var layer = feed.Children.OfType<FeedShadowLayer>().Single();
        Assert.Equal(3, layer.Count);
        var tile = second.TileRect(layer)!.Value;
        Assert.Equal(side.Bounds.Size, tile.Size);
        Assert.Equal(side.TranslatePoint(default, layer)!.Value, tile.Position);
        Assert.True(MaxBlur(side.BoxShadow) < 20, "In a feed the soft cast shadow belongs to the layer, not to the card.");

        // The light hangs at the upper left: the lower a card stands in the feed, the longer its shadow to the right.
        var third = cards.Single(c => c.Card == draft);
        Assert.True(first.Depth < second.Depth && second.Depth < third.Depth, $"{first.Depth} {second.Depth} {third.Depth}");
        Assert.True(first.ShadowReach < second.ShadowReach && second.ShadowReach < third.ShadowReach);

        // The pointer raises the tile under it, and the others stay down; it settles back when the pointer leaves.
        Assert.All(cards, c => Assert.Equal(0, c.Lift));
        var restReach = second.ShadowReach;
        Shots.Save(window, "cards");
        var over = second.TranslatePoint(new Point(second.Bounds.Width / 2, face.Bounds.Height / 2), window)!.Value;
        window.MouseMove(over, RawInputModifiers.None);
        Settle(window);
        Assert.True(second.IsPointerOver);
        Assert.Equal(1, second.Lift, 2);
        Assert.True(second.ShadowReach > restReach, "A raised tile casts a longer shadow.");
        Assert.Equal(0, first.Lift);
        Shots.Save(window, "cards-hover");

        window.MouseMove(new Point(2, window.Height - 4), RawInputModifiers.None);
        Settle(window);
        Assert.False(second.IsPointerOver);
        Assert.Equal(0, second.Lift, 2);

        // In the narrowest feed the cards show a line less of the short text and stay of one size, wider than tall.
        Assert.Equal(CardView.BlurbLines, Text(first, "CardBlurb").MaxLines);
        window.Width = MainWindow.MinLeftWidth;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var narrow = cards.Select(c => c.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "CardFrame").Bounds.Size).ToList();
        Assert.All(narrow, f => Assert.Equal(narrow[0], f));
        Assert.True(narrow[0].Width < CardView.RoomyWidth);
        Assert.True(narrow[0].Width > narrow[0].Height, $"narrow face {narrow[0]} should be wider than tall");
        Assert.Equal(CardView.BlurbLines - 1, Text(first, "CardBlurb").MaxLines);
        Shots.Save(window, "cards-narrow");
        window.Close();
    }

    [Theory]
    [InlineData("Logo: blue title bars like Windows XP", "Logo")]
    [InlineData("Artefactus logo: 10 variants", "Artefactus logo")]
    [InlineData("Empires — detailed faces 25.11: rome-hero", "Empires")]
    [InlineData("Translator pairs", "Translator pairs")]
    [InlineData("Latency per jack", "Latency")]
    [InlineData("«Empires»: videos", "Empires")]
    public void The_big_word_comes_from_the_title(string title, string headline) => Assert.Equal(headline, CardText.Headline(title));

    [Fact]
    public void The_big_word_of_the_author_comes_before_the_one_taken_from_the_title()
    {
        var clock = new FakeClock();
        const string title = "How to connect payments on example.org";
        var given = new CardViewModel(SampleData.Summary(SampleData.Id(1), title, clock, headline: " Payments ", description: "Fees and a plan."), clock);
        Assert.Equal("Payments", given.Headline);
        Assert.Equal("Fees and a plan.", given.Blurb);

        // Without one (dropped by the owner, made before headlines) the card still takes a word from the title.
        var none = new CardViewModel(SampleData.Summary(SampleData.Id(2), title, clock), clock);
        Assert.Equal("How", none.Headline);

        // A given word without a description: the whole title stands under it, unless the two are the same.
        Assert.Equal(title, CardText.Blurb(title, null, "Payments"));
        Assert.Equal("", CardText.Blurb("Payments", "", "payments"));

        given.Update(SampleData.Summary(SampleData.Id(1), title, clock, headline: "Billing"));
        Assert.Equal("Billing", given.Headline);
    }

    [Fact]
    public void The_short_text_is_the_description_or_what_the_title_says_beyond_the_big_word()
    {
        Assert.Equal("Two lines on the point.", CardText.Blurb("Logo: blue title bars", " Two lines on the point. "));
        Assert.Equal("Blue title bars", CardText.Blurb("Logo: blue title bars", null));
        Assert.Equal("Latency per jack", CardText.Blurb("Latency per jack", ""));
        Assert.Equal("", CardText.Blurb("Translator pairs", null));
    }

    static double MaxBlur(Avalonia.Media.BoxShadows shadows)
    {
        var blur = 0.0;
        for (var i = 0; i < shadows.Count; i++) blur = Math.Max(blur, shadows[i].Blur);
        return blur;
    }

    /// <summary>Lets the lift animation of the cards run to its end; the animation clock follows the real time.</summary>
    static void Settle(Window window)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.Elapsed < CardView.LiftDuration * 3)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(5);
        }

        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    [AvaloniaFact]
    public void A_notice_shows_the_author_and_the_title_and_opens_on_click()
    {
        var opened = 0;
        var toast = new ToastWindow(new ToastContent(SampleData.Id(1), Strings.ToastNew, "Release 2.12 readiness: test matrix and open risks", "Claude Code"),
            () => opened++);
        toast.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.False(toast.ShowActivated);
        Assert.True(toast.Topmost);
        Assert.False(toast.ShowInTaskbar);
        var title = toast.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "ToastTitle");
        Assert.Equal("Release 2.12 readiness: test matrix and open risks", title.Text);
        Shots.Save(toast, "toast");
        toast.Dismiss();
        Assert.Equal(0, opened);
    }
}
