using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Artefactus.Desktop.Tests;

public sealed class MainWindowTests
{
    static async Task<(Harness Harness, MainWindow Window)> OpenAsync(FakeArtifactStore? store = null, ThemeVariant? theme = null,
        FakeClock? clock = null, ArtefactusSettings? settings = null)
    {
        clock ??= new FakeClock();
        var harness = new Harness(store ?? SampleData.Showcase(clock), clock: clock, settings: settings);
        var window = harness.Window();
        if (theme is not null) window.RequestedThemeVariant = theme;
        window.Show();
        await harness.Model.InitializeAsync();
        Dispatcher.UIThread.RunJobs();
        return (harness, window);
    }

    static async Task SelectAsync(Harness harness, int index)
    {
        harness.Feed.Selected = harness.Feed.Cards[index];
        await harness.Model.ViewerLoad;
        Dispatcher.UIThread.RunJobs();
    }

    static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? window.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException("No " + typeof(T).Name + " named " + name);

    static void Close(MainWindow window, Harness harness)
    {
        window.AllowClose = true;
        window.Close();
        harness.Dispose();
    }

    [AvaloniaFact]
    public async Task The_window_shows_the_feed_and_the_selected_artifact_in_the_web_view_light()
    {
        var (harness, window) = await OpenAsync(theme: ThemeVariant.Light);
        await SelectAsync(harness, 0);

        Assert.Equal("Artefactus", window.Title);
        Assert.Equal(6, window.FeedList.ItemCount);
        Assert.Same(harness.Feed.Cards[0], window.FeedList.SelectedItem);
        Assert.Equal(new Uri(ContentUrls.For(SampleData.Id(1), null, "index.html", 39301)), harness.Viewer.Navigations[^1]);
        Assert.True(harness.Viewer.Policy!.Allows(harness.Viewer.Navigations[^1]));
        Assert.True(harness.Viewer.View.IsVisible);
        Assert.False(Find<Control>(window, "NothingSelected").IsVisible);
        Assert.Equal("Release 2.12 readiness: test matrix and open risks", Find<TextBlock>(window, "ViewerTitle").Text);
        Assert.Equal("notes", Find<Button>(window, "ProjectChip").Content);
        Assert.Equal("Reports", Find<Button>(window, "CategoryChip").Content);

        // A shown page fills its frame, right under the header; the frame is rounded like the page.
        var viewerCard = Find<Border>(window, "ViewerCard");
        Assert.Equal(new CornerRadius(WebArtifactViewer.PageCornerRadius), viewerCard.CornerRadius);

        // The search panel floats over the feed: the feed runs the whole height, its first card starts below the panel,
        // the scroll bar starts below the panel, and the cards keep 18 on the left and 18 to the scroll bar.
        var top = Find<Border>(window, "TopPanel");
        var pane = window.FeedList.FindAncestorOfType<Border>()!;
        Assert.Equal(MainWindow.TopGap, top.TranslatePoint(default, pane)!.Value.Y, 0.6);
        Assert.Equal(0, window.FeedList.TranslatePoint(default, pane)!.Value.Y, 0.6);
        var face = window.FeedList.GetVisualDescendants().OfType<Border>().First(b => b.Name == "CardFrame");
        var side = window.FeedList.GetVisualDescendants().OfType<Border>().First(b => b.Name == "CardSide");
        var bar = window.FeedList.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>()
            .Single(b => b.Orientation == Avalonia.Layout.Orientation.Vertical);
        var topBottom = top.TranslatePoint(new Point(0, top.Bounds.Height), pane)!.Value.Y;
        Assert.True(face.TranslatePoint(default, pane)!.Value.Y >= topBottom + MainWindow.UnderTopPanel - 0.6);
        // The first card starts level with the page on the right.
        Assert.Equal(viewerCard.TranslatePoint(default, window)!.Value.Y, face.TranslatePoint(default, window)!.Value.Y, 1);
        Assert.True(bar.TranslatePoint(default, pane)!.Value.Y >= topBottom);
        var faceLeft = face.TranslatePoint(default, pane)!.Value.X;
        var sideRight = side.TranslatePoint(new Point(side.Bounds.Width, 0), pane)!.Value.X;
        var barLeft = bar.TranslatePoint(default, pane)!.Value.X;
        Assert.Equal(CardView.EdgeRoom, faceLeft, 0.6);
        Assert.Equal(CardView.EdgeRoom, barLeft - sideRight, 0.6);
        Assert.Equal(MainWindow.FeedScrollBarWidth, bar.Bounds.Width);
        Assert.Equal(new Thickness(0), viewerCard.Padding);
        Assert.Equal(0, viewerCard.Margin.Top);
        Assert.Equal(viewerCard.Bounds.Size, harness.Viewer.View.Bounds.Size);

        Shots.Save(window, "main-light");

        // Scrolled: the cards pass under the floating panel and show again in the gap above it.
        var scroll = window.FeedList.GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.False(window.ToTopShown);
        scroll.Offset = new Vector(0, 150);
        Dispatcher.UIThread.RunJobs();
        Shots.Save(window, "main-scrolled");
        // Far enough down, the button back to the top shows; it takes the feed back and hides again.
        scroll.Offset = new Vector(0, MainWindow.ToTopAfter + 40);
        Dispatcher.UIThread.RunJobs();
        if (scroll.Offset.Y > MainWindow.ToTopAfter)
        {
            Assert.True(window.ToTopShown);
            Find<Button>(window, "ToTopButton").Command?.Execute(null);
            Find<Button>(window, "ToTopButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, scroll.Offset.Y);
            Assert.False(window.ToTopShown);
        }

        scroll.Offset = default;
        Dispatcher.UIThread.RunJobs();

        // The search panel on the left and the header on the right have the same height; the splitter fills the gap.
        Assert.Equal(Find<Border>(window, "HeaderCard").Bounds.Height, top.Bounds.Height, 0.6);
        Assert.Equal(MainWindow.SplitterWidth, Find<Control>(window, "Splitter").Bounds.Width);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task The_window_follows_the_dark_theme()
    {
        var (harness, window) = await OpenAsync(theme: ThemeVariant.Dark);
        await SelectAsync(harness, 1);
        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Shots.Save(window, "main-dark");
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task Nothing_selected_hides_the_web_view_instead_of_covering_it()
    {
        var (harness, window) = await OpenAsync(theme: ThemeVariant.Light);

        Assert.False(harness.Viewer.View.IsVisible);
        Assert.True(Find<Control>(window, "NothingSelected").IsVisible);
        Assert.False(Find<Control>(window, "ViewerHeader").IsVisible);

        await SelectAsync(harness, 2);
        Assert.True(harness.Viewer.View.IsVisible);
        Assert.False(Find<Control>(window, "NothingSelected").IsVisible);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task An_empty_store_explains_how_artifacts_arrive()
    {
        var (harness, window) = await OpenAsync(new FakeArtifactStore(), ThemeVariant.Light);

        Assert.True(Find<Control>(window, "EmptyFeed").IsVisible);
        Assert.False(window.FeedList.IsVisible);
        // Without a page the place of the page is a rounded paper panel that keeps a margin at the top.
        var viewerCard = Find<Border>(window, "ViewerCard");
        Assert.Equal(new CornerRadius(22), viewerCard.CornerRadius);
        Assert.Equal(14, viewerCard.Margin.Top);
        Assert.Equal(14, viewerCard.Bounds.Top);
        Shots.Save(window, "main-empty");
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task The_funnel_opens_the_pickers_and_active_filters_show_as_chips()
    {
        var (harness, window) = await OpenAsync(theme: ThemeVariant.Light);
        Assert.False(Find<Control>(window, "FilterRow").IsVisible);
        Assert.False(Find<Control>(window, "ChipsRow").IsVisible);

        Find<Avalonia.Controls.Primitives.ToggleButton>(window, "FiltersToggle").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(harness.Model.FiltersOpen);
        Assert.True(Find<Control>(window, "FilterRow").IsVisible);

        var projects = Find<ComboBox>(window, "ProjectPicker");
        projects.SelectedIndex = projects.Items.Cast<object>().ToList().FindIndex(i => i.ToString() == "notes");
        await harness.Feed.PendingRefresh;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("notes", harness.Feed.Filters.Project);
        Assert.Null(harness.Feed.Error);
        Assert.Equal(1, window.FeedList.ItemCount);
        Assert.True(Find<Control>(window, "ChipsRow").IsVisible);

        await SelectAsync(harness, 0);
        Shots.Save(window, "main-filters");

        var chip = Find<WrapPanel>(window, "ChipsRow").Children.OfType<Button>().Single();
        chip.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await harness.Feed.PendingRefresh;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(harness.Feed.Filters.Project);
        Assert.Equal(6, window.FeedList.ItemCount);
        Assert.Null(projects.SelectedItem);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task Keys_move_through_the_feed_focus_the_search_and_clear_the_filters()
    {
        var (harness, window) = await OpenAsync();
        window.FeedList.Focus();

        window.KeyPressQwerty(PhysicalKey.J, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(harness.Feed.Cards[0], harness.Feed.Selected);
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.J, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(harness.Feed.Cards[2], harness.Feed.Selected);
        window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(harness.Feed.Cards[1], harness.Feed.Selected);
        window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(harness.Feed.Cards[0], harness.Feed.Selected);
        Assert.Same(harness.Feed.Cards[0], window.FeedList.SelectedItem);

        window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(window.SearchBox, window.FocusManager!.GetFocusedElement());
        // The pill around the search box shows the focus as a ring of its own.
        var pill = window.SearchBox.FindAncestorOfType<Border>()!;
        Assert.Equal("SearchPill", pill.Name);
        Assert.Contains("focused", pill.Classes);
        Shots.Save(window, "main-search-focus");

        // In the search box letters are text, but Down still moves the feed.
        window.KeyTextInput("rel");
        Dispatcher.UIThread.RunJobs();
        await harness.Feed.PendingRefresh;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("rel", harness.Feed.Filters.Text);
        Assert.Equal(1, window.FeedList.ItemCount);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await harness.Feed.PendingRefresh;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("", harness.Feed.Filters.Text);
        Assert.Equal(6, window.FeedList.ItemCount);
        Assert.Equal("", window.SearchBox.Text);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task Delete_asks_and_moves_the_artifact_to_the_trash()
    {
        var (harness, window) = await OpenAsync();
        await SelectAsync(harness, 0);
        window.FeedList.Focus();

        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        await Task.Delay(10);
        Dispatcher.UIThread.RunJobs();

        Assert.Single(harness.Confirmer.Questions);
        Assert.Equal([SampleData.Id(1)], harness.Store.SoftDeleted);
        Assert.Equal(5, window.FeedList.ItemCount);
        Assert.Equal(SampleData.Id(2), harness.Feed.Selected?.Id);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task Window_shortcuts_pressed_inside_the_page_reach_the_window()
    {
        var (harness, window) = await OpenAsync();
        await SelectAsync(harness, 0);

        harness.Viewer.Press(ViewerCommand.Next);
        await harness.Model.ViewerLoad;
        Dispatcher.UIThread.RunJobs();
        Assert.Same(harness.Feed.Cards[1], harness.Feed.Selected);
        harness.Viewer.Press(ViewerCommand.Previous);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(harness.Feed.Cards[0], harness.Feed.Selected);

        harness.Viewer.Press(ViewerCommand.Search);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(window.SearchBox, window.FocusManager!.GetFocusedElement());

        harness.Viewer.Press(ViewerCommand.FocusFeed);
        Dispatcher.UIThread.RunJobs();
        var focused = window.FocusManager.GetFocusedElement() as Visual;
        Assert.NotNull(focused);
        Assert.True(ReferenceEquals(focused, window.FeedList) || focused!.FindAncestorOfType<ListBox>() == window.FeedList);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task A_stopped_navigation_shows_a_quiet_line_in_the_header()
    {
        var (harness, window) = await OpenAsync(theme: ThemeVariant.Light);
        await SelectAsync(harness, 0);
        var notice = Find<Control>(window, "BlockedNotice");
        Assert.False(notice.IsVisible);

        harness.Viewer.Block(new Uri("https://example.org/tracker?id=42"));
        Dispatcher.UIThread.RunJobs();

        Assert.True(notice.IsVisible);
        Assert.Equal("https://example.org/tracker?id=42", harness.Model.Viewer.BlockedUrl);
        Shots.Save(window, "main-blocked-navigation");

        Find<Button>(window, "OpenBlockedButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["https://example.org/tracker?id=42"], harness.Browser.Opened);
        Assert.False(notice.IsVisible);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task A_live_insert_does_not_change_the_selected_item_of_the_list()
    {
        var (harness, window) = await OpenAsync();
        await SelectAsync(harness, 2);
        var selected = harness.Feed.Selected;
        var navigations = harness.Viewer.Navigations.Count;

        harness.Store.Publish(SampleData.Summary(SampleData.Id(900), "Brand new", harness.Clock, 0, seen: false));
        harness.Store.Publish(harness.Store.Items.Single(i => i.Id == SampleData.Id(5)) with
        {
            CurrentVersion = 6, PublishedAt = harness.Clock.UtcNow, Seen = false,
        });
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Brand new", harness.Feed.Cards[1].Title);
        Assert.Equal(SampleData.Id(5), harness.Feed.Cards[0].Id);
        Assert.Same(selected, harness.Feed.Selected);
        Assert.Same(selected, window.FeedList.SelectedItem);
        Assert.Equal(navigations, harness.Viewer.Navigations.Count);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task A_new_version_of_the_shown_artifact_reloads_the_live_view()
    {
        var (harness, window) = await OpenAsync();
        await SelectAsync(harness, 0);
        var reloads = harness.Viewer.Reloads;

        harness.Store.Publish(harness.Store.Items.Single(i => i.Id == SampleData.Id(1)) with { CurrentVersion = 4, PublishedAt = harness.Clock.UtcNow });
        await Task.Delay(10);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(reloads + 1, harness.Viewer.Reloads);
        Assert.StartsWith("v4", harness.Model.Viewer.SelectedVersion!.Label, StringComparison.Ordinal);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task The_styles_button_turns_the_left_column_into_the_gallery_light()
    {
        var (harness, window) = await OpenAsync(theme: ThemeVariant.Light);
        await SelectAsync(harness, 0);

        Find<Avalonia.Controls.Primitives.ToggleButton>(window, "StylesToggle").IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(MainMode.Styles, harness.Model.Mode);
        Assert.True(Find<Control>(window, "StylesGallery").IsVisible);
        Assert.False(window.FeedList.IsEffectivelyVisible);
        Assert.False(Find<Control>(window, "ViewerHeader").IsVisible);
        Assert.True(Find<Control>(window, "StylesHeader").IsVisible);
        var (html, baseUri) = harness.Viewer.Documents[^1];
        Assert.Contains("<base href=", html, StringComparison.Ordinal);
        Assert.Equal("http://00000000000000000000000000.localhost:39301/", baseUri.AbsoluteUri);
        Assert.True(Find<Control>(window, "MainStyleBadge").IsVisible);
        Shots.Save(window, "styles-light");

        harness.Model.Gallery.Selected = harness.Model.Gallery.Items.Single(i => i.Template?.Name == "status-report");
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<Control>(window, "MakeMainStyleButton").IsVisible);
        Find<Button>(window, "MakeMainStyleButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["anthropic-html"], harness.Styles.MainStyleChanges);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(MainMode.Feed, harness.Model.Mode);
        Assert.Equal(new Uri(ContentUrls.For(SampleData.Id(1), null, "index.html", 39301)), harness.Viewer.Navigations[^1]);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task The_styles_gallery_in_the_dark_theme()
    {
        var (harness, window) = await OpenAsync(theme: ThemeVariant.Dark);
        harness.Model.Mode = MainMode.Styles;
        Dispatcher.UIThread.RunJobs();
        Shots.Save(window, "styles-dark");
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task A_new_version_of_the_selected_card_far_down_the_feed_moves_it_up_without_a_crash()
    {
        var clock = new FakeClock();
        var (harness, window) = await OpenAsync(SampleData.Store(60, clock), clock: clock);
        var scroll = window.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.FindAncestorOfType<ListBox>()?.Name == "FeedList");
        for (var i = 0; i < 12; i++)
        {
            scroll.Offset = new Vector(0, scroll.Offset.Y + 600);
            Dispatcher.UIThread.RunJobs();
            await harness.Feed.PendingRefresh;
            Dispatcher.UIThread.RunJobs();
        }

        var far = harness.Feed.Cards[Math.Min(harness.Feed.Cards.Count - 1, 30)];
        await harness.Model.ShowArtifactAsync(far.Id);
        Dispatcher.UIThread.RunJobs();

        // An agent publishes a new version of it: the card moves to the top of the feed and stays selected.
        harness.Store.Publish(far.Summary with { CurrentVersion = far.Summary.CurrentVersion + 1, PublishedAt = clock.UtcNow.AddMinutes(1) });
        for (var i = 0; i < 5; i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Same(far, harness.Feed.Cards[0]);
        Assert.Same(far, harness.Feed.Selected);
        // The feed followed the card to the top.
        Assert.True(scroll.Offset.Y < 300, "offset " + scroll.Offset.Y);
        Assert.IsType<ListBoxItem>(window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FeedList").ContainerFromItem(far));
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task An_agent_shows_an_artifact_far_down_the_feed_and_a_place_on_its_page()
    {
        var clock = new FakeClock();
        var (harness, window) = await OpenAsync(SampleData.Store(60, clock), clock: clock);
        window.Hide();
        var presenter = new WindowPresenter(() => window, harness.Model, harness.Viewer, harness.Dispatcher);
        var id = SampleData.Id(45);

        var result = await presenter.ShowAsync(new ShowArtifactRequest(id, Selector: "#variant-7"));
        Dispatcher.UIThread.RunJobs();
        Assert.True(result.Shown);
        Assert.True(result.PlaceFound);
        Assert.True(window.IsVisible);
        Assert.Equal(id, harness.Feed.Selected?.Id);
        Assert.Equal((id, "#variant-7", (string?)null, (int?)null), harness.Viewer.Places.Single());
        // The feed scrolled to the card.
        var list = window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FeedList");
        Assert.IsType<ListBoxItem>(list.ContainerFromItem(harness.Feed.Selected!));

        var missing = await presenter.ShowAsync(new ShowArtifactRequest(id, Selector: "#missing"));
        Assert.False(missing.PlaceFound);
        var plain = await presenter.ShowAsync(new ShowArtifactRequest(SampleData.Id(3)));
        Assert.True(plain.Shown);
        Assert.Null(plain.PlaceFound);
        Assert.Equal(2, harness.Viewer.Places.Count);
        Close(window, harness);
    }

    [AvaloniaFact]
    public void The_place_script_carries_its_arguments_as_safe_javascript()
    {
        var script = WebArtifactViewer.PlaceScript("#a'b", "say \"hi\"</script>", null);
        // The values arrive as JSON strings: no quote or tag of theirs can close the script.
        Assert.DoesNotContain("</script>", script);
        Assert.DoesNotContain("'b", script);
        Assert.DoesNotContain("\"hi\"", script);
        Assert.EndsWith(",null)", script);
        Assert.EndsWith("(null,null,120)", WebArtifactViewer.PlaceScript(null, null, 120));
    }

    [AvaloniaFact]
    public async Task A_press_on_the_content_takes_the_keyboard_from_the_page_and_a_press_on_the_title_bar_does_not()
    {
        var (harness, window) = await OpenAsync();
        await SelectAsync(harness, 0);
        var bar = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "WindowTitleBar");
        var feed = Find<Panel>(window, "LeftPane");
        var before = harness.Viewer.KeyboardTakes;

        // The middle of the title bar (its text), away from the buttons: the window is not content.
        var onBar = bar.TranslatePoint(new Point(bar.Bounds.Width / 2, bar.Bounds.Height / 2), window)!.Value;
        window.MouseDown(onBar, MouseButton.Left);
        window.MouseUp(onBar, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, harness.Viewer.KeyboardTakes);

        var onFeed = feed.TranslatePoint(new Point(feed.Bounds.Width / 2, feed.Bounds.Height - 6), window)!.Value;
        window.MouseDown(onFeed, MouseButton.Left);
        window.MouseUp(onFeed, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(harness.Viewer.KeyboardTakes > before);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task F11_and_the_header_button_show_the_page_on_the_whole_screen_and_lead_back()
    {
        var (harness, window) = await OpenAsync();
        var bar = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "WindowTitleBar");
        var feed = Find<Panel>(window, "LeftPane");

        // Nothing is shown yet: there is nothing to fill the screen with.
        window.SetFullScreen(true);
        Assert.False(window.IsFullScreen);

        await SelectAsync(harness, 0);
        var header = Find<Border>(window, "HeaderCard");
        var viewerCard = Find<Border>(window, "ViewerCard");
        window.WindowState = WindowState.Maximized;
        Dispatcher.UIThread.RunJobs();
        var placement = harness.Settings.Current.Window;

        Find<Button>(window, "FullScreenButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.IsFullScreen);
        Assert.Equal(WindowState.FullScreen, window.WindowState);
        Assert.False(bar.IsEffectivelyVisible);
        Assert.False(feed.IsEffectivelyVisible);
        Assert.False(header.IsEffectivelyVisible);
        Assert.True(harness.Viewer.FullPage);
        Assert.Equal(1, harness.Viewer.PageFocuses);
        // The page starts at the very corner of the window and is as large as the window.
        Assert.Equal(default, viewerCard.TranslatePoint(default, window)!.Value);
        Assert.Equal(window.ClientSize.Width, viewerCard.Bounds.Width, 1);
        Assert.Equal(window.ClientSize.Height, viewerCard.Bounds.Height, 1);
        Assert.True(Find<Avalonia.Controls.Primitives.Popup>(window, "ExitFullScreenPopup").IsOpen);
        Shots.Save(window, "main-full-screen");

        // Hiding to the tray while on the whole screen keeps the window's own place, not the screen.
        Assert.Equal(placement, harness.Settings.Current.Window);

        // F11 pressed while the page has the keyboard leads back.
        harness.Viewer.Press(ViewerCommand.FullScreen);
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.IsFullScreen);
        Assert.Equal(WindowState.Maximized, window.WindowState);
        Assert.True(bar.IsEffectivelyVisible);
        Assert.True(feed.IsEffectivelyVisible);
        Assert.True(header.IsEffectivelyVisible);
        Assert.False(harness.Viewer.FullPage);
        Assert.False(Find<Avalonia.Controls.Primitives.Popup>(window, "ExitFullScreenPopup").IsOpen);
        Assert.True(feed.Bounds.Width >= 300);

        // F11 in the window itself turns it on again, Esc turns it off.
        window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.IsFullScreen);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.IsFullScreen);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task A_double_click_on_a_header_panel_hides_both_and_the_menu_ball_brings_them_back()
    {
        var (harness, window) = await OpenAsync();
        await SelectAsync(harness, 0);
        var header = Find<Border>(window, "HeaderCard");
        var top = Find<Border>(window, "TopPanel");
        var viewerCard = Find<Border>(window, "ViewerCard");

        // A double click on a button does nothing; on an empty place of the panel it hides both panels.
        var empty = header.TranslatePoint(new Point(header.Bounds.Width * 0.62, header.Bounds.Height - 10), window)!.Value;
        window.MouseDown(empty, MouseButton.Left);
        window.MouseUp(empty, MouseButton.Left);
        window.MouseDown(empty, MouseButton.Left);
        window.MouseUp(empty, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.HeadersHidden);
        Assert.False(header.IsEffectivelyVisible);
        Assert.False(top.IsEffectivelyVisible);
        var menu = Find<Button>(window, "ShowPanelsButton");
        Assert.True(menu.IsEffectivelyVisible);
        // Both balls have a white ring just inside their edge.
        foreach (var ball in new[] { menu, Find<Button>(window, "ToTopButton") })
        {
            var ring = ball.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("ring"));
            Assert.Equal(1.5, ring.BorderThickness.Left);
            Assert.Equal(2.5, ring.Margin.Left);
        }
        Assert.True(harness.Settings.Current.HeadersHidden);

        // The page reaches up to the margin it keeps at the bottom; the first card starts level with it.
        var pageTop = viewerCard.TranslatePoint(default, window)!.Value.Y;
        var pageBottom = window.Bounds.Height - viewerCard.TranslatePoint(new Point(0, viewerCard.Bounds.Height), window)!.Value.Y;
        Assert.Equal(pageBottom, pageTop - WindowTitleBar.BarHeight, 1);
        var card = window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("card"));
        Assert.Equal(pageTop, card.TranslatePoint(default, window)!.Value.Y, 2);
        // The menu ball at the top left and the back-to-top ball at the top right are level, as far from their edges.
        var feed = Find<Panel>(window, "LeftPane");
        var toTop = Find<Button>(window, "ToTopButton");
        Assert.Equal(menu.TranslatePoint(default, window)!.Value.Y, toTop.TranslatePoint(default, window)!.Value.Y, 1);
        var leftGap = menu.TranslatePoint(default, feed)!.Value.X;
        var rightGap = feed.Bounds.Width - toTop.TranslatePoint(new Point(toTop.Bounds.Width, 0), feed)!.Value.X;
        Assert.Equal(leftGap, rightGap, 1);
        Shots.Save(window, "main-panels-hidden");

        menu.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.HeadersHidden);
        Assert.True(header.IsEffectivelyVisible);
        Assert.True(top.IsEffectivelyVisible);
        Assert.False(menu.IsVisible);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task The_button_before_the_title_copies_the_artifact_id()
    {
        var (harness, window) = await OpenAsync();
        await SelectAsync(harness, 1);
        var button = Find<Button>(window, "CopyIdButton");
        Assert.True(button.TranslatePoint(default, window)!.Value.X < Find<TextBlock>(window, "ViewerTitle").TranslatePoint(default, window)!.Value.X);
        button.Command?.Execute(null);
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(10);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(harness.Feed.Selected!.Id, harness.Clipboard.Text);
        // The line under the header shows the id, can be selected, and closes with its round button.
        var status = Find<SelectableTextBlock>(window, "ViewerStatusText");
        Assert.True(status.IsEffectivelyVisible);
        Assert.EndsWith(": " + harness.Feed.Selected!.Id, status.Text);
        var close = Find<CountdownClose>(window, "ViewerStatusClose");
        Thread.Sleep(2500);
        close.Tick();
        Dispatcher.UIThread.RunJobs();
        Assert.InRange(close.Progress, 0.3, 0.6);
        Shots.Save(window, "main-id-copied");
        var point = close.TranslatePoint(new Point(close.Bounds.Width / 2, close.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(harness.Model.Viewer.Status);
        Assert.False(status.IsEffectivelyVisible);
        Close(window, harness);
    }

    [AvaloniaFact]
    public void The_close_circle_fills_and_closes_by_itself()
    {
        var circle = new CountdownClose();
        var window = new Window { Content = circle, Width = 100, Height = 100 };
        window.Show();
        var closed = false;
        circle.Closed += (_, _) => closed = true;
        circle.Start(TimeSpan.FromMilliseconds(150));
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        var half = false;
        while (!closed && DateTime.UtcNow < until)
        {
            // The headless platform runs no timers: the test drives the frames.
            circle.Tick();
            Dispatcher.UIThread.RunJobs();
            if (circle.Progress is > 0 and < 1) half = true;
            Thread.Sleep(10);
        }

        Assert.True(closed);
        Assert.True(half, "the rim fills step by step");
        Assert.Equal(1, circle.Progress);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_window_has_its_own_taller_slate_title_bar_with_three_caption_buttons()
    {
        var (harness, window) = await OpenAsync();
        var bar = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "WindowTitleBar");
        Assert.Equal(40, bar.Bounds.Height, 1);
        Assert.Equal(0, bar.TranslatePoint(default, window)!.Value.Y, 1);
        foreach (var name in new[] { "MinimizeButton", "MaximizeButton", "CloseButton" })
            Assert.Single(bar.GetVisualDescendants().OfType<Border>(), b => b.Name == name);
        Assert.True(window.ExtendClientAreaToDecorationsHint);
        // The icon and the title sit in the middle of the bar.
        foreach (var part in new Control[] { Find<Image>(window, "WindowTitleIcon"), Find<TextBlock>(window, "WindowTitle") })
        {
            var middle = part.TranslatePoint(new Point(0, part.Bounds.Height / 2), bar)!.Value.Y;
            Assert.Equal(20, middle, 1);
        }

        Assert.Equal(18, Find<TextBlock>(window, "WindowTitle").FontSize);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task Closing_remembers_the_shown_artifact_and_the_next_start_opens_it_again()
    {
        var (harness, window) = await OpenAsync();
        await harness.Model.ShowArtifactAsync(harness.Feed.Cards[2].Id);
        Dispatcher.UIThread.RunJobs();
        var id = harness.Feed.Selected!.Id;
        window.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(id, harness.Settings.Current.Place?.ArtifactId);
        Close(window, harness);

        var (again, second) = await OpenAsync(settings: harness.Settings.Current);
        await again.Model.ViewerLoad;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(id, again.Feed.Selected?.Id);
        Close(second, again);
    }

    [AvaloniaFact]
    public async Task Closing_hides_to_the_tray_and_remembers_the_place_and_the_splitter()
    {
        var settings = SampleData.Settings() with { LeftPaneWidth = 460 };
        var (harness, window) = await OpenAsync(settings: settings);
        Assert.Equal(460, window.FeedList.FindAncestorOfType<Border>()!.Bounds.Width, 0.5);

        window.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.False(window.IsVisible);
        Assert.NotNull(harness.Settings.Current.Window);
        Assert.Equal(1280, harness.Settings.Current.Window!.Width);
        Assert.Equal(460, harness.Settings.Current.LeftPaneWidth);
        Close(window, harness);
    }

    [AvaloniaFact]
    public async Task The_small_button_at_the_version_picker_deletes_the_shown_version_after_a_question()
    {
        var (harness, window) = await OpenAsync();
        await SelectAsync(harness, 0);
        var button = Find<Button>(window, "DeleteVersionButton");
        var picker = Find<ComboBox>(window, "VersionPicker");
        var trash = Find<Button>(window, "TrashButton");
        Assert.True(button.IsVisible);
        // Half the size of the buttons on the right...
        Assert.InRange(button.Bounds.Width / trash.Bounds.Width, 0.45, 0.6);
        Assert.InRange(ViewerHeader.DeleteVersionGlyph / 16, 0.5, 0.6);
        // ...on the lower right corner of the picker, clear of the buttons that follow.
        var corner = picker.TranslatePoint(new Point(picker.Bounds.Width, picker.Bounds.Height), window)!.Value;
        var centre = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        Assert.InRange(centre.X - corner.X, -8, 4);
        Assert.InRange(centre.Y - corner.Y, -8, 4);
        var fullScreen = Find<Button>(window, "FullScreenButton");
        Assert.True(centre.X + button.Bounds.Width / 2 <= fullScreen.TranslatePoint(default, window)!.Value.X + 8);
        Shots.Save(window, "version-delete-button");

        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        await Task.Delay(10);
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("really want to delete version v3", Assert.Single(harness.Confirmer.Questions), StringComparison.Ordinal);
        Assert.Equal([(SampleData.Id(1), 3)], harness.Store.DeletedVersions);
        Assert.StartsWith("v2 · current", harness.Model.Viewer.SelectedVersion!.Label, StringComparison.Ordinal);
        Assert.True(button.IsVisible);

        // An artifact with one version: that one goes with the artifact (the trash button), so the small button is away.
        harness.Feed.Selected = harness.Feed.Find(SampleData.Id(2));
        await harness.Model.ViewerLoad;
        Dispatcher.UIThread.RunJobs();
        Assert.Single(harness.Model.Viewer.Versions);
        Assert.False(button.IsVisible);
        Close(window, harness);
    }

    [AvaloniaFact]
    public void The_question_about_an_old_version_has_a_tick_box_for_all_old_versions()
    {
        var plain = new ConfirmWindow(Strings.DeleteVersionTitle, Strings.DeleteVersionQuestion(3, "Report", 2), Strings.DeleteVersionConfirm);
        plain.Show();
        Assert.DoesNotContain(plain.GetVisualDescendants(), v => v is CheckBox);
        Assert.False(plain.OptionChecked);
        plain.Close();

        var asked = new ConfirmWindow(Strings.DeleteVersionTitle, Strings.DeleteVersionQuestion(2, "Report", null),
            Strings.DeleteVersionConfirm, Strings.DeleteOldVersionsOption(4, 5));
        asked.Show();
        Dispatcher.UIThread.RunJobs();
        var box = asked.GetVisualDescendants().OfType<CheckBox>().Single();
        Assert.Equal("ConfirmOption", box.Name);
        // Not ticked until the owner ticks it; it stands between the question and the buttons.
        Assert.False(asked.OptionChecked);
        var confirm = asked.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ConfirmButton");
        Assert.True(box.TranslatePoint(default, asked)!.Value.Y < confirm.TranslatePoint(default, asked)!.Value.Y);
        box.IsChecked = true;
        Assert.True(asked.OptionChecked);
        Shots.Save(asked, "confirm-old-versions");
        asked.Close();
    }

    [AvaloniaFact]
    public async Task The_title_edits_in_place_and_saves_on_enter()
    {
        var (harness, window) = await OpenAsync();
        await SelectAsync(harness, 0);
        var title = Find<TextBlock>(window, "ViewerTitle");
        var textLeft = title.TranslatePoint(default, window)!.Value.X;
        var headerHeight = Find<Border>(window, "HeaderCard").Bounds.Height;

        var point = title.TranslatePoint(new Point(5, 5), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.IsType<InlineEditor>(Find<ContentControl>(window, "TitleHost").Content);
        var editor = window.GetVisualDescendants().OfType<InlineEditor>().Single();
        Shots.Save(window, "title-edit");
        // The field stands where the title was: its text starts where the text of the title started, at the title's size.
        var box = editor.GetVisualDescendants().OfType<TextBox>().First();
        var boxLeft = box.TranslatePoint(default, window)!.Value.X;
        Assert.Equal(textLeft, boxLeft + ViewerHeader.TitleEditInset, 1);
        // The whole field lies inside the box of the title: that box cuts off what reaches out of it, and the left edge
        // of the field (its frame and rounded corners) was cut away.
        var hostLeft = Find<ContentControl>(window, "TitleHost").TranslatePoint(default, window)!.Value.X;
        Assert.True(boxLeft >= hostLeft, $"The field starts {hostLeft - boxLeft} left of its box.");
        Assert.True(editor.TranslatePoint(default, window)!.Value.X >= hostLeft);
        // Renaming does not make the header taller: the page under it stays where it is.
        Assert.Equal(headerHeight, Find<Border>(window, "HeaderCard").Bounds.Height, 0.5);
        // ...and does not slide under the copy-id button before it.
        var copyId = Find<Button>(window, "CopyIdButton");
        Assert.True(boxLeft >= copyId.TranslatePoint(new Point(copyId.Bounds.Width, 0), window)!.Value.X);
        Assert.Equal(21, box.FontSize);
        editor.Text = "Readiness for 2.12";
        editor.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Task.Delay(10);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Readiness for 2.12", harness.Store.Updates.Single().Title);
        Assert.Equal("Readiness for 2.12", Find<TextBlock>(window, "ViewerTitle").Text);
        Close(window, harness);
    }
}
