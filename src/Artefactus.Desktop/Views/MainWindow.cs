using Avalonia.Media.Imaging;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Artefactus.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Artefactus.Desktop;

/// <summary>
/// The main window: the feed (or the styles gallery) on the left, the header and the page on the right, a splitter between
/// them. Closing it hides it to the tray. The web view is a native window, so nothing is ever drawn over its area: empty
/// states replace it, and drag and drop shows its hint in the left column only.
/// </summary>
public sealed class MainWindow : Window
{
    // Down to this width the feed cards stay wider than they are tall (they show a line less of text when narrow).
    internal const double MinLeftWidth = 300;
    const double MaxLeftWidth = 640;

    readonly MainViewModel _model;
    readonly IArtifactViewer _viewer;
    readonly ISettingsStore _settings;
    readonly FilterBar _filterBar;
    readonly ListBox _feedList;
    readonly StylesGalleryList _gallery;
    readonly Control _feedArea;
    readonly Control _emptyFeed;
    readonly Control _noMatches;
    readonly TimedNotice _error;
    readonly TimedNotice _notice;
    readonly Border _dropHint;
    readonly ViewerHeader _header;
    readonly StylesGalleryHeader _galleryHeader;
    readonly Control _viewerHost;
    readonly Control _nothingSelected;
    readonly Border _viewerCard;
    readonly Border _topPanel;

    /// <summary>The gap between the top of the window and the floating search panel; cards show in it as they scroll.</summary>
    internal const double TopGap = 14;

    /// <summary>The top margin of the page and of the first card while the header panels are hidden: the page's bottom margin.</summary>
    internal const double HiddenPanelsTop = 16;

    /// <summary>
    /// The room between the floating search panel and the first card: the same as between the header on the right and the
    /// page (ViewerHeader), so the first card and the page start level.
    /// </summary>
    internal const double UnderTopPanel = ViewerHeader.GapBelow;

    internal const double FeedScrollBarWidth = 10;

    /// <summary>The room on each side of the floating search panel: a third of the room beside the cards.</summary>
    internal const double TopPanelSide = 6;

    /// <summary>The height of the header panels, the same on the left (search) and on the right (the shown artifact).</summary>
    internal const double HeaderHeight = 92;

    /// <summary>The width of the splitter between the panes: the whole gap between the feed and the right side.</summary>
    internal const double SplitterWidth = 14;

    /// <summary>How far the feed must be scrolled before the button back to its top shows.</summary>
    internal const double ToTopAfter = 360;

    readonly Button _toTop;
    readonly Control _leftSide;
    readonly Control _titleBar;
    readonly Control[] _splitterParts;
    readonly Avalonia.Controls.Primitives.Popup _exitFullScreen;
    bool _fullScreen;
    DateTime _placeSavedAt;
    WindowState _stateBeforeFullScreen;
    GridLength _leftBeforeFullScreen;
    readonly Button _showPanels;
    readonly ThemeVariantScope _topScope;
    bool _headersHidden;
    bool _pointerOnFeed;
    DateTime _lastFeedScroll;
    readonly DispatcherTimer _placeTimer;
    readonly IArtifactViewer _pageViewer;
    (string Id, double Offset)? _pageScroll;
    double? _feedOffsetToRestore;
    DateTime _feedRestoreUntil;
    readonly Grid _root;
    readonly DispatcherTimer _clock;
    ScrollViewer? _feedScroll;
    bool _syncingSelection;
    int _dragDepth;

    public MainWindow(MainViewModel model, IArtifactViewer viewer, ISettingsStore settings, Action openSettings)
    {
        _pageViewer = viewer;
        _model = model;
        _viewer = viewer;
        _settings = settings;
        Title = Strings.AppName;
        Name = "MainWindow";
        MinWidth = 760;
        MinHeight = 480;
        Width = 1280;
        Height = 820;
        this.Res(BackgroundProperty, "WindowBg");
        try
        {
            Icon = IconAssets.CreateWindowIcon();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or FileNotFoundException)
        {
            AppLog.Warn("The window icon could not be loaded: " + e.Message);
        }

        // Left column.
        _filterBar = new FilterBar(model, openSettings);
        _feedList = new ListBox
        {
            Name = "FeedList",
            ItemsSource = model.Feed.Cards,
            ItemTemplate = Ui.Template<CardViewModel>(card => new CardView(card)),
            SelectionMode = SelectionMode.Single,
            // The list is scrolled to the selected card by SyncListSelection, after the layout has caught up with a
            // moved card: scrolling in the same pass as the move makes the virtualizing panel arrange a stale card at an
            // invalid place and throw (a new version of the selected card far down the feed ended the program).
            AutoScrollToSelectedItem = false,
        };
        _feedList.Classes.Add("feed");
        _feedList.SelectionChanged += OnListSelectionChanged;
        _feedList.TemplateApplied += (_, e) =>
        {
            _feedScroll = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
            if (_feedScroll is not null) _feedScroll.ScrollChanged += (_, _) =>
            {
                MaybeLoadMore();
                _lastFeedScroll = DateTime.UtcNow;
                UpdateToTop();
                // Hide it again a moment after scrolling stops, unless the pointer is on the feed.
                DispatcherTimer.RunOnce(UpdateToTop, TimeSpan.FromSeconds(2.1));
            };
        };

        _emptyFeed = Placeholder("EmptyFeed", Strings.EmptyFeedTitle, Strings.EmptyFeedText);
        var clear = Ui.TextButton(Strings.ClearFilters, () => _model.ClearFilters(), "link", "ClearFiltersButton");
        clear.HorizontalAlignment = HorizontalAlignment.Center;
        var noMatchesText = Ui.Text(Strings.NothingMatches, 12.5, "TextDim");
        noMatchesText.HorizontalAlignment = HorizontalAlignment.Center;
        _noMatches = new StackPanel
        {
            Name = "NoMatches",
            Spacing = 4,
            Margin = new Thickness(16, 24),
            Children = { noMatchesText, clear },
        };

        // Lines that can be selected and close by themselves after a while (TimedNotice).
        _error = new TimedNotice("FeedError", "DangerText") { Margin = new Thickness(12, 0, 12, 6) };
        _error.Closed += (_, _) => _model.Feed.DismissError();
        _notice = new TimedNotice("NoticeLine", "TextDim") { Margin = new Thickness(12, 0, 12, 6) };
        _notice.Closed += (_, _) => _model.Notice = null;

        _dropHint = new Border
        {
            Name = "DropHint",
            Margin = new Thickness(14, 0, 14, 10),
            Padding = new Thickness(14, 16),
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1.5),
            IsVisible = false,
            Child = Ui.Wrap(Strings.DropHint, 12.5, "Accent"),
        }.Res(Border.BackgroundProperty, "AccentSoft").Res(Border.BorderBrushProperty, "Accent");

        // The shadows of the cards are one layer under the list (FeedShadowLayer).
        var feedPanel = FeedShadowLayer.Host(_feedList, _emptyFeed, _noMatches);
        _feedArea = feedPanel;
        _gallery = new StylesGalleryList(model.Gallery, () => _model.Mode = MainMode.Feed);

        // The search bar floats over the feed in a panel of its own, like the header on the right: the feed runs the whole
        // height of the pane, its cards pass under the panel, show again in the gap above it, and get its shadow.
        _topPanel = new Border
        {
            Name = "TopPanel",
            Margin = new Thickness(TopPanelSide, TopGap, TopPanelSide, 0),
            Padding = new Thickness(10, 10, 10, 6),
            MinHeight = HeaderHeight,
            VerticalAlignment = VerticalAlignment.Top,
            ZIndex = 1,
            Child = new StackPanel { Spacing = 6, Children = { _filterBar, _error, _notice, _dropHint } },
        };
        _topPanel.Classes.Add("panel");
        _topPanel.Classes.Add("header");
        _topPanel.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty) InsetUnderTopPanel();
        };
        _feedList.TemplateApplied += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(InsetUnderTopPanel);
        _feedList.LayoutUpdated += (_, _) =>
        {
            if (_feedOffsetToRestore is not null) Avalonia.Threading.Dispatcher.UIThread.Post(RestoreFeedOffset, DispatcherPriority.Background);
        };
        _error.Margin = _notice.Margin = new Thickness(4, 0, 4, 0);
        _dropHint.Margin = new Thickness(0, 2, 0, 0);

        // Back to the top of the feed, as in a messenger: shows once the feed is scrolled down, at the right under the panel.
        // The button draws nothing itself; the translucent ball with the arrow is its content.
        _toTop = new Button
        {
            Name = "ToTopButton",
            Content = new Border
            {
                Classes = { "ball" },
                Child = new Border { Classes = { "ring" }, Child = Ui.Glyph(Ui.ChevronUpGlyph, "AccentText", 18, 2.2) },
            },
        };
        ToolTip.SetTip(_toTop, Strings.ToTopTooltip);
        _toTop.Click += (_, _) => ScrollFeedToTop();
        _toTop.Classes.Add("totop");
        _toTop.HorizontalAlignment = HorizontalAlignment.Right;
        _toTop.VerticalAlignment = VerticalAlignment.Top;
        _toTop.ZIndex = 2;
        _toTop.Opacity = 0;
        _toTop.IsHitTestVisible = false;
        _toTop.Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(180) }];

        // The round menu button that brings the header panels back once a double click hid them: the same ball, opaque.
        _showPanels = new Button
        {
            Name = "ShowPanelsButton",
            Content = new Border
            {
                Classes = { "ball", "solid" },
                Child = new Border { Classes = { "ring" }, Child = Ui.Glyph(Ui.MenuGlyph, "AccentText", 18, 2) },
            },
            IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            ZIndex = 2,
        };
        _showPanels.Classes.Add("totop");
        ToolTip.SetTip(_showPanels, Strings.ShowPanelsTooltip);
        _showPanels.Click += (_, _) => SetHeadersHidden(false);

        // Slate, like the header on the right: the dark side of the palette, so all inside turns light.
        var topScope = new ThemeVariantScope { RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark, Child = _topPanel, ZIndex = 1 };
        _topScope = topScope;
        // A double click on an empty place of a header panel hides both of them.
        _topPanel.AddHandler(Gestures.DoubleTappedEvent, OnPanelDoubleTapped);
        var leftPane = new Panel { Name = "LeftPane", Background = Brushes.Transparent, Children = { feedPanel, _gallery, topScope, _toTop, _showPanels } };
        leftPane.PointerEntered += (_, _) =>
        {
            _pointerOnFeed = true;
            UpdateToTop();
        };
        leftPane.PointerMoved += (_, _) =>
        {
            if (_pointerOnFeed) return;
            _pointerOnFeed = true;
            UpdateToTop();
        };
        leftPane.PointerExited += (_, _) =>
        {
            _pointerOnFeed = false;
            UpdateToTop();
        };
        // The feed sits on the grey desk of the window itself; its cards float on it.
        var left = new Border { Child = leftPane, Background = Brushes.Transparent };
        _leftSide = left;

        // Right side.
        _header = new ViewerHeader(model.Viewer, () => _model.Feed.Facets, () => _model.SelectPrevious(), () => _ = _model.SelectNextAsync());
        _header.TrashRequested += (_, _) => _ = _model.TrashSelectedAsync();
        _header.FullScreenRequested += (_, _) => SetFullScreen(true);
        _galleryHeader = new StylesGalleryHeader(model.Gallery);
        _header.AddHandler(Gestures.DoubleTappedEvent, OnPanelDoubleTapped);
        _galleryHeader.AddHandler(Gestures.DoubleTappedEvent, OnPanelDoubleTapped);
        _viewerHost = viewer.View;
        _viewerHost.Name = "ViewerHost";
        _nothingSelected = Placeholder("NothingSelected", Strings.NothingSelectedTitle, Strings.NothingSelectedText);
        var rightDock = new DockPanel();
        DockPanel.SetDock(_header, Dock.Top);
        rightDock.Children.Add(_header);
        DockPanel.SetDock(_galleryHeader, Dock.Top);
        rightDock.Children.Add(_galleryHeader);
        // A page is shown as a plain rectangle, like a site in a browser: the web view is a native window with square
        // corners, and a rounded frame around it only fights with them. Without a page the same place is a rounded paper
        // panel with the placeholder text (ShowViewerCard).
        _viewerCard = new Border
        {
            Name = "ViewerCard",
            Child = new Panel { Children = { _nothingSelected, _viewerHost } },
        };
        _viewerCard.Classes.Add("panel");
        ShowViewerCard(page: false, underHeader: false);
        rightDock.Children.Add(_viewerCard);

        // The splitter is the whole gap between the feed and the right side, where the eye sees the edge; a grip in its
        // middle shows it can be dragged.
        var splitter = new GridSplitter
        {
            Name = "Splitter",
            ResizeDirection = GridResizeDirection.Columns,
            Background = Brushes.Transparent,
            Width = SplitterWidth,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.SizeWestEast),
        };
        var splitterLine = new Border
        {
            Name = "SplitterGrip",
            Width = 6,
            Height = 44,
            CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Child = new StackPanel
            {
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new Border { Width = 2, Height = 2, CornerRadius = new CornerRadius(1) }.Res(Border.BackgroundProperty, "SurfaceBg"),
                    new Border { Width = 2, Height = 2, CornerRadius = new CornerRadius(1) }.Res(Border.BackgroundProperty, "SurfaceBg"),
                    new Border { Width = 2, Height = 2, CornerRadius = new CornerRadius(1) }.Res(Border.BackgroundProperty, "SurfaceBg"),
                },
            },
        };
        splitterLine.Classes.Add("grip");
        splitter.PointerEntered += (_, _) => splitterLine.Classes.Set("hot", true);
        splitter.PointerExited += (_, _) => splitterLine.Classes.Set("hot", false);
        splitter.DragCompleted += (_, _) => SaveLeftWidth();
        _splitterParts = [splitter, splitterLine];

        var leftWidth = Math.Clamp(settings.Current.LeftPaneWidth, MinLeftWidth, MaxLeftWidth);
        _root = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(leftWidth, GridUnitType.Pixel) { MinWidth = MinLeftWidth, MaxWidth = MaxLeftWidth },
                new ColumnDefinition(SplitterWidth, GridUnitType.Pixel),
                new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 360 },
            },
        };
        _root.Children.Add(left);
        Grid.SetColumn(splitter, 1);
        _root.Children.Add(splitter);
        Grid.SetColumn(splitterLine, 1);
        _root.Children.Add(splitterLine);
        Grid.SetColumn(rightDock, 2);
        _root.Children.Add(rightDock);
        // The window draws its own title bar (WindowTitleBar): taller than the one of Windows, in the slate of the headers.
        // Windows keeps the frame, the resize edges, the shadow and the rounded corners.
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = Avalonia.Platform.ExtendClientAreaChromeHints.NoChrome;
        ExtendClientAreaTitleBarHeightHint = 0;
        Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType(x, typeof(Avalonia.Controls.Chrome.TitleBar)))
        {
            Setters = { new Avalonia.Styling.Setter(IsVisibleProperty, false) },
        });
        Bitmap? titleIcon = null;
        try
        {
            // Drawn at 24 points: the 64 picture stays sharp at any display scale.
            titleIcon = IconAssets.Load(64);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or FileNotFoundException)
        {
            AppLog.Warn("The title bar icon could not be loaded: " + e.Message);
        }

        var titleBar = new WindowTitleBar(this, titleIcon);
        _titleBar = titleBar;
        DockPanel.SetDock(titleBar, Dock.Top);

        // The way back from the whole screen: a round button over the page, in a pop-up window of its own (the page is a
        // native window, so nothing drawn by the window itself can lie over it). Faint until the pointer is on it.
        var exitBall = new Button
        {
            Name = "ExitFullScreenButton",
            Content = new Border
            {
                Classes = { "ball", "solid" },
                Child = new Border { Classes = { "ring" }, Child = Ui.Glyph(Ui.ExitFullScreenGlyph, "AccentText", 18, 2) },
            },
            Opacity = 0.5,
            Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(160) }],
        };
        exitBall.Classes.Add("totop");
        ToolTip.SetTip(exitBall, Strings.ExitFullScreenTooltip);
        exitBall.PointerEntered += (_, _) => exitBall.Opacity = 1;
        exitBall.PointerExited += (_, _) => exitBall.Opacity = 0.5;
        exitBall.Click += (_, _) => SetFullScreen(false);
        _exitFullScreen = new Avalonia.Controls.Primitives.Popup
        {
            Name = "ExitFullScreenPopup",
            Child = exitBall,
            IsLightDismissEnabled = false,
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = Avalonia.Controls.Primitives.PopupPositioning.PopupAnchor.TopRight,
            PlacementGravity = Avalonia.Controls.Primitives.PopupPositioning.PopupGravity.BottomLeft,
            HorizontalOffset = -18,
            VerticalOffset = 8,
        };
        DockPanel.SetDock(_exitFullScreen, Dock.Top);
        var frame = new DockPanel { Name = "WindowFrame", Children = { titleBar, _exitFullScreen, _root } };
        _exitFullScreen.PlacementTarget = frame;
        frame.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty && _fullScreen) Dispatcher.UIThread.Post(PlaceExitButton, DispatcherPriority.Background);
        };
        // A maximized window reaches past the screen by its frame; the content stays on the screen.
        void KeepOnScreen() => frame.Margin = WindowState == WindowState.Maximized ? OffScreenMargin : default;
        PropertyChanged += (_, e) =>
        {
            if (e.Property == OffScreenMarginProperty || e.Property == WindowStateProperty) KeepOnScreen();
        };
        Content = frame;

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnPreviewPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);

        _viewer.NavigationBlocked += OnNavigationBlocked;
        _viewer.CommandRequested += OnViewerCommand;
        _model.PropertyChanged += OnModelChanged;
        _model.Feed.PropertyChanged += OnFeedChanged;
        _model.Feed.SelectionChanged += (_, card) => AppLog.Debug("Selected " + (card?.Id ?? "nothing"));
        _model.Feed.CardsReset += (_, _) => SyncListSelection();
        _model.Viewer.PropertyChanged += OnViewerModelChanged;
        _model.Viewer.ReloadRequested += (_, _) => _viewer.Reload();
        _model.Gallery.PropertyChanged += OnGalleryChanged;

        _clock = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _clock.Tick += (_, _) =>
        {
            _model.Feed.RefreshTimes();
            _model.Viewer.RefreshTime();
        };

        Closing += OnClosing;
        Opened += (_, _) => _clock.Start();
        TitleBar.Slate(this);
        // The keyboard of the page (kept across leaving the window and coming back) is the business of PageKeyboard.
        Deactivated += (_, _) => AppLog.Debug("Window deactivated; focus was " + FocusName());
        Activated += (_, _) => AppLog.Debug("Window activated; focus is " + FocusName());
        PropertyChanged += (_, e) =>
        {
            if (e.Property != WindowStateProperty) return;
            AppLog.Debug("Window state " + e.OldValue + " -> " + e.NewValue);
            if (WindowState != WindowState.Minimized) UpdateToTop();
        };
        _placeTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => _ = TrackPageScrollAsync());
        Opened += (_, _) => _placeTimer.Start();
        RestorePlace(settings.Current.Place);
        if (settings.Current.HeadersHidden) SetHeadersHidden(true, remember: false);
        RestorePlacement(settings.Current.Window);
        UpdateLayoutState();
    }

    /// <summary>Set by Quit: the next close really closes instead of hiding to the tray.</summary>
    public bool AllowClose { get; set; }

    public TextBox SearchBox => _filterBar.SearchBox;

    public ListBox FeedList => _feedList;

    /// <summary>Hides the window to the tray and remembers where it was.</summary>
    public void HideToTray()
    {
        SetFullScreen(false);
        SavePlacement();
        SavePlace();
        Hide();
    }

    /// <summary>
    /// Hides the two header panels (more room for the cards and the page) or brings them back; remembered for the next
    /// start. While they are hidden a round menu button at the top of the feed brings them back.
    /// </summary>
    public void SetHeadersHidden(bool hidden, bool remember = true)
    {
        if (hidden == _headersHidden) return;
        _headersHidden = hidden;
        AppLog.Debug("Header panels " + (hidden ? "hidden" : "shown"));
        _topScope.IsVisible = !hidden;
        _showPanels.IsVisible = hidden;
        UpdateLayoutState();
        InsetUnderTopPanel();
        if (remember) _settings.Update(s => s with { HeadersHidden = hidden });
    }

    internal bool HeadersHidden => _headersHidden;

    /// <summary>The shown page fills the whole screen (F11, the button in the header).</summary>
    public bool IsFullScreen => _fullScreen;

    public void ToggleFullScreen() => SetFullScreen(!_fullScreen);

    /// <summary>Opens the way-back button anew at the top right corner of the window as it is now.</summary>
    void PlaceExitButton()
    {
        if (!_fullScreen) return;
        _exitFullScreen.IsOpen = false;
        _exitFullScreen.IsOpen = true;
    }

    /// <summary>
    /// Shows the page on the whole screen: no title bar, no feed, no header panels, no margins, over the taskbar. A
    /// round button at the top right (and F11) leads back; the window then is as it was (maximized stays maximized).
    /// There is nothing to fill the screen with when no page is shown, so then nothing happens.
    /// </summary>
    public void SetFullScreen(bool full)
    {
        if (full == _fullScreen || (full && !_viewerHost.IsVisible)) return;
        _fullScreen = full;
        AppLog.Debug("Full screen " + (full ? "on" : "off"));
        if (full)
        {
            _stateBeforeFullScreen = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
            _leftBeforeFullScreen = _root.ColumnDefinitions[0].Width;
            _root.ColumnDefinitions[0].MinWidth = 0;
            _root.ColumnDefinitions[0].Width = new GridLength(0);
            _root.ColumnDefinitions[1].Width = new GridLength(0);
        }
        else
        {
            _root.ColumnDefinitions[0].MinWidth = MinLeftWidth;
            _root.ColumnDefinitions[0].Width = _leftBeforeFullScreen;
            _root.ColumnDefinitions[1].Width = new GridLength(SplitterWidth);
        }

        _titleBar.IsVisible = !full;
        _leftSide.IsVisible = !full;
        foreach (var part in _splitterParts) part.IsVisible = !full;
        _pageViewer.SetFullPage(full);
        UpdateLayoutState();
        WindowState = full ? WindowState.FullScreen : _stateBeforeFullScreen;
        _exitFullScreen.IsOpen = full;
        // Once the window has its new size the button is put at its corner again.
        if (full) Dispatcher.UIThread.Post(PlaceExitButton, DispatcherPriority.Background);
        // The owner is about to use the page: its keys (a game) go straight to it.
        if (full) Dispatcher.UIThread.Post(_pageViewer.FocusPage, DispatcherPriority.Background);
    }

    /// <summary>A double click on an empty place of a header panel (not on a button, a field or a text to select) hides them.</summary>
    void OnPanelDoubleTapped(object? sender, TappedEventArgs e)
    {
        for (var visual = e.Source as Visual; visual is not null && !ReferenceEquals(visual, sender); visual = visual.GetVisualParent())
        {
            if (visual is Button or TextBox or ComboBox or AutoCompleteBox or SelectableTextBlock or CountdownClose ||
                visual.Name == "TitleFrame" || (visual is StyledElement styled && styled.Classes.Contains("searchpill"))) return;
        }

        e.Handled = true;
        SetHeadersHidden(true);
    }

    /// <summary>Shows the window in front of the others, restored if it was minimized (an agent asked to show something).</summary>
    public void BringToFront()
    {
        if (!IsVisible) Show();
        if (TryGetPlatformHandle() is { HandleDescriptor: "HWND" } handle) ForegroundWindow.Bring(handle.Handle);
        else if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Puts the keyboard into the search box (Ctrl+F, also from inside the page).</summary>
    public void FocusSearch()
    {
        SetHeadersHidden(false);
        TakeNativeFocus();
        _filterBar.SearchBox.Focus(NavigationMethod.Tab);
        _filterBar.SearchBox.SelectAll();
    }

    /// <summary>Puts the keyboard back into the feed (F6, a click on the feed, also from inside the page).</summary>
    public void FocusFeed()
    {
        TakeNativeFocus();
        if (_model.Mode == MainMode.Styles)
        {
            _gallery.Focus();
            return;
        }

        var index = _model.Feed.Selected is null ? -1 : _model.Feed.Cards.IndexOf(_model.Feed.Selected);
        if (index >= 0 && _feedList.ContainerFromIndex(index) is { } container) container.Focus(NavigationMethod.Directional);
        else _feedList.Focus();
    }

    void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        var inText = FocusManager?.GetFocusedElement() is TextBox or AutoCompleteBox ||
                     (FocusManager?.GetFocusedElement() as Visual)?.FindAncestorOfType<AutoCompleteBox>() is not null;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var plain = e.KeyModifiers == KeyModifiers.None;

        if (ctrl && e.Key == Key.F)
        {
            FocusSearch();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F6)
        {
            FocusFeed();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F11 && e.KeyModifiers == KeyModifiers.None)
        {
            ToggleFullScreen();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _fullScreen)
        {
            SetFullScreen(false);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (inText && !ReferenceEquals(FocusManager?.GetFocusedElement(), _filterBar.SearchBox)) return;
            if (_model.Mode == MainMode.Styles)
            {
                _model.Mode = MainMode.Feed;
                e.Handled = true;
                return;
            }

            if (_model.ClearFilters())
            {
                FocusFeed();
                e.Handled = true;
            }

            return;
        }

        var searchFocused = ReferenceEquals(FocusManager?.GetFocusedElement(), _filterBar.SearchBox);
        if (inText && !searchFocused) return;
        if ((plain || alt) && (e.Key == Key.Down || (!inText && plain && e.Key == Key.J)))
        {
            _ = _model.SelectNextAsync();
            e.Handled = true;
        }
        else if ((plain || alt) && (e.Key == Key.Up || (!inText && plain && e.Key == Key.K)))
        {
            _model.SelectPrevious();
            e.Handled = true;
        }
        else if (!inText && plain && e.Key == Key.Home)
        {
            _model.SelectNewest();
            e.Handled = true;
        }
        else if (!inText && plain && e.Key == Key.Delete)
        {
            _ = _model.TrashSelectedAsync();
            e.Handled = true;
        }
    }

    void OnViewerCommand(object? sender, ViewerCommand command)
    {
        switch (command)
        {
            case ViewerCommand.Search:
                FocusSearch();
                break;
            case ViewerCommand.FocusFeed:
                FocusFeed();
                break;
            case ViewerCommand.Previous:
                _model.SelectPrevious();
                break;
            case ViewerCommand.Next:
                _ = _model.SelectNextAsync();
                break;
            case ViewerCommand.FullScreen:
                ToggleFullScreen();
                break;
        }
    }

    /// <summary>
    /// A press on the content Avalonia draws (never the web view itself) takes the keyboard back from the page. The title
    /// bar is the frame of the window, not content: moving, minimizing or maximizing the window leaves the keyboard where
    /// it is, as in a browser - a game in the page goes on after the window was minimized by its button and brought back.
    /// </summary>
    void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source && (ReferenceEquals(source, _titleBar) || _titleBar.IsVisualAncestorOf(source))) return;
        TakeNativeFocus();
    }

    void TakeNativeFocus()
    {
        _pageViewer.KeyboardTaken();
        if (!OperatingSystem.IsWindows()) return;
        var handle = TryGetPlatformHandle();
        if (handle is null || handle.HandleDescriptor != "HWND" || handle.Handle == 0) return;
        try
        {
            if (GetFocus() != handle.Handle) SetFocus(handle.Handle);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not a Win32 desktop.
        }
    }

    [DllImport("user32.dll")]
    static extern nint GetFocus();

    [DllImport("user32.dll")]
    static extern nint SetFocus(nint hwnd);

    void OnListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection) return;
        // A list may report an item it is just letting go of; only cards that are still in the feed are taken.
        if (_feedList.SelectedItem is CardViewModel card && ReferenceEquals(_model.Feed.Find(card.Id), card)) _model.Feed.Selected = card;
    }

    void SyncListSelection()
    {
        _syncingSelection = true;
        try
        {
            _feedList.SelectedItem = _model.Feed.Selected;
            if (_model.Feed.Selected is { } selected)
                Dispatcher.UIThread.Post(() => ScrollToCard(selected), DispatcherPriority.Background);
        }
        finally
        {
            _syncingSelection = false;
        }

        Dispatcher.UIThread.Post(MaybeLoadMore, DispatcherPriority.Background);
    }

    /// <summary>Brings a card into view once the layout is done; a failure is logged, never the end of the program.</summary>
    void ScrollToCard(CardViewModel card)
    {
        if (!ReferenceEquals(_model.Feed.Selected, card) || !_model.Feed.Cards.Contains(card)) return;
        try
        {
            _feedList.ScrollIntoView(card);
        }
        catch (InvalidOperationException e)
        {
            AppLog.Warn("The feed could not scroll to the selected card: " + e.Message);
        }
    }

    void MaybeLoadMore()
    {
        if (_feedScroll is null || !_model.Feed.HasMore || _model.Feed.IsLoading) return;
        var remaining = _feedScroll.Extent.Height - _feedScroll.Offset.Y - _feedScroll.Viewport.Height;
        if (remaining < _feedScroll.Viewport.Height * 1.5) _ = _model.Feed.LoadMoreAsync();
    }

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Mode):
                UpdateLayoutState();
                ShowCurrentPage();
                break;
            case nameof(MainViewModel.Notice):
                UpdateLayoutState();
                break;
        }
    }

    void OnFeedChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FeedViewModel.Selected):
                SyncListSelection();
                break;
            case nameof(FeedViewModel.IsEmpty):
            case nameof(FeedViewModel.NothingMatches):
            case nameof(FeedViewModel.Error):
                UpdateLayoutState();
                break;
            case nameof(FeedViewModel.HasMore):
            case nameof(FeedViewModel.IsLoading):
                Dispatcher.UIThread.Post(MaybeLoadMore, DispatcherPriority.Background);
                break;
        }
    }

    void OnViewerModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewerViewModel.Url) && _model.Mode == MainMode.Feed) ShowCurrentPage();
        if (e.PropertyName == nameof(ViewerViewModel.HasArtifact)) UpdateLayoutState();
    }

    void OnGalleryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StylesGalleryViewModel.Preview) && _model.Mode == MainMode.Styles) ShowCurrentPage();
    }

    void OnNavigationBlocked(object? sender, Uri address)
    {
        if (_model.Mode == MainMode.Feed) _model.Viewer.NoteBlocked(address);
    }

    /// <summary>Points the web view at what the right side should show now; an empty right side hides it instead.</summary>
    void ShowCurrentPage()
    {
        if (_model.Mode == MainMode.Styles)
        {
            if (_model.Gallery.Preview is { } preview)
                _viewer.ShowHtml(preview.Html, preview.BaseUri, NavigationPolicy.ForTemplatePreview());
            else
                _viewer.Clear();
        }
        else if (_model.Viewer.Url is { } url)
        {
            _viewer.Navigate(url, _model.Viewer.Policy);
        }
        else
        {
            _viewer.Clear();
        }

        UpdateLayoutState();
    }

    void UpdateLayoutState()
    {
        var styles = _model.Mode == MainMode.Styles;
        _filterBar.IsVisible = true;
        _feedArea.IsVisible = !styles;
        _gallery.IsVisible = styles;
        _emptyFeed.IsVisible = !styles && _model.Feed.IsEmpty;
        _noMatches.IsVisible = !styles && _model.Feed.NothingMatches;
        _feedList.IsVisible = !_model.Feed.IsEmpty && !_model.Feed.NothingMatches;
        _error.Show(_model.Feed.Error);
        _notice.Show(styles ? null : _model.Notice);

        var panels = !_headersHidden && !_fullScreen;
        _header.IsVisible = panels && !styles && _model.Viewer.HasArtifact;
        _galleryHeader.IsVisible = panels && styles && _model.Gallery.Selected is not null;
        var showPage = styles ? _model.Gallery.Preview is not null : _model.Viewer.HasArtifact;
        // Nothing to fill the screen with any more (the artifact went to the trash): back to the window.
        if (_fullScreen && !showPage)
        {
            Dispatcher.UIThread.Post(() => SetFullScreen(false));
        }
        _viewerHost.IsVisible = showPage;
        _nothingSelected.IsVisible = !showPage && !styles;
        ShowViewerCard(showPage, _header.IsVisible || _galleryHeader.IsVisible);
    }

    /// <summary>
    /// The place of the page: a square frame filled by the page, or a rounded paper panel when there is no page. Under a
    /// header it starts right below it; without one it keeps the top margin the header would have.
    /// </summary>
    void ShowViewerCard(bool page, bool underHeader)
    {
        _viewerCard.Classes.Set("page", page);
        _viewerCard.Padding = page ? default : new Thickness(8);
        // Without the header panels the page reaches up to the same margin it keeps at the bottom; on the whole screen it
        // has no margins at all.
        _viewerCard.Margin = _fullScreen ? default : new Thickness(0, underHeader ? 0 : _headersHidden ? HiddenPanelsTop : 14, 16, 16);
        if (_fullScreen) _viewerCard.CornerRadius = default;
        else _viewerCard.ClearValue(Border.CornerRadiusProperty);
    }

    /// <summary>
    /// Keeps the feed clear of the floating search panel: the first card starts below it, the scroll bar starts below it
    /// (the content scrolls the whole height, as under the floating bars of a browser), and so do the placeholders and the
    /// styles gallery.
    /// </summary>
    void InsetUnderTopPanel()
    {
        // Without the panels the first card starts at the top margin of the page, level with it.
        var bottom = _headersHidden ? HiddenPanelsTop - UnderTopPanel : _topPanel.Bounds.Bottom;
        if (!_headersHidden && bottom <= 0) return;
        var side = CardView.EdgeRoom - CardView.SideRoom;
        _feedList.Padding = new Thickness(side, bottom + UnderTopPanel, side, 24);
        var right = CardView.EdgeRoom + FeedScrollBarWidth - 4;
        // Without the panels both balls go to the top, level with the cards and the page: the menu ball at the left, the
        // back-to-top ball at the right, each as far from its edge. (The balls are drawn 10 inside their buttons.)
        _showPanels.Margin = new Thickness(right, HiddenPanelsTop - 10, 0, 0);
        _toTop.Margin = new Thickness(0, _headersHidden ? HiddenPanelsTop - 10 : bottom, right, 0);
        if (_feedScroll?.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>()
                .FirstOrDefault(b => b.Orientation == Orientation.Vertical) is { } bar)
            // From the middle of the rounded top corner of the first card down to the middle of the bottom corner of the feed.
            bar.Margin = new Thickness(0, bottom + UnderTopPanel + CardView.FaceRadius / 2, 0, 24 + CardView.FaceRadius / 2);
        var under = new Thickness(0, bottom, 0, 0);
        _gallery.Margin = under;
        _emptyFeed.Margin = new Thickness(16, bottom + 24, 16, 24);
        _noMatches.Margin = new Thickness(16, bottom + 24, 16, 24);
    }

    /// <summary>
    /// Shows the button back to the top while the feed is scrolled down far enough and the pointer is on the feed (or the
    /// feed was scrolled a moment ago); hides it at the top.
    /// </summary>
    void UpdateToTop()
    {
        var scrolled = _feedScroll is { } scroll && scroll.Offset.Y > ToTopAfter && _model.Mode == MainMode.Feed;
        var show = scrolled && (_pointerOnFeed || DateTime.UtcNow - _lastFeedScroll < TimeSpan.FromSeconds(2));
        if (show != _toTop.IsHitTestVisible) AppLog.Debug("Back-to-top button " + (show ? "shown" : "hidden"));
        _toTop.Opacity = show ? 1 : 0;
        _toTop.IsHitTestVisible = show;
    }

    internal bool ToTopShown => _toTop.IsHitTestVisible;

    void ScrollFeedToTop()
    {
        if (_feedScroll is not null) _feedScroll.Offset = new Vector(_feedScroll.Offset.X, 0);
        UpdateToTop();
    }

    static Control Placeholder(string name, string title, string text)
    {
        var heading = Ui.Text(title, 15, "TextMain", FontWeight.SemiBold);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        var body = Ui.Wrap(text, 12.5, "TextDim");
        body.TextAlignment = TextAlignment.Center;
        body.MaxWidth = 320;
        body.HorizontalAlignment = HorizontalAlignment.Center;
        return new StackPanel
        {
            Name = name,
            Spacing = 6,
            Margin = new Thickness(16, 48, 16, 16),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Children = { heading, body },
        };
    }

    // Drag and drop: the hint lives in the left column; nothing is drawn over the web view.

    void OnDragEnter(object? sender, DragEventArgs e)
    {
        _dragDepth++;
        var accept = HasFiles(e);
        e.DragEffects = accept ? DragDropEffects.Copy : DragDropEffects.None;
        _dropHint.IsVisible = accept;
    }

    void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = HasFiles(e) ? DragDropEffects.Copy : DragDropEffects.None;

    void OnDragLeave(object? sender, DragEventArgs e)
    {
        _dragDepth = Math.Max(0, _dragDepth - 1);
        if (_dragDepth == 0) _dropHint.IsVisible = false;
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        _dragDepth = 0;
        _dropHint.IsVisible = false;
        var paths = DroppedPaths(e);
        if (paths.Count == 0) return;
        e.Handled = true;
        _ = _model.ImportAsync(paths);
    }

#pragma warning disable CS0618 // The 11.x drag data API; its replacement arrives with Avalonia 12.
    static bool HasFiles(DragEventArgs e) => e.Data.Contains(DataFormats.Files);

    static List<string> DroppedPaths(DragEventArgs e) =>
        (e.Data.GetFiles() ?? []).Select(item => item.TryGetLocalPath()).OfType<string>().ToList();
#pragma warning restore CS0618

    // Placement.

    void RestorePlacement(WindowPlacement? placement)
    {
        var minimum = new Size(MinWidth, MinHeight);
        if (placement is null || placement.Width < MinWidth || placement.Height < MinHeight)
        {
            // The first start: the default size, made smaller when the screen is small, in the middle of the screen.
            if (Screens.Primary is { } primary)
            {
                var first = WindowGeometry.Fit(new WindowPlacement(0, 0, Width, Height, false), primary.WorkingArea, primary.Scaling, minimum);
                Width = first.Width;
                Height = first.Height;
            }

            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        var point = new PixelPoint(placement.X, placement.Y);
        var screen = Screens.ScreenFromPoint(point + new PixelPoint(40, 20)) ?? Screens.Primary;
        if (screen is null)
        {
            Width = placement.Width;
            Height = placement.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (placement.Maximized) WindowState = WindowState.Maximized;
            return;
        }

        // A size saved by an older version could be larger than the screen (the size of a maximized window): the window
        // then comes back smaller and centred, so its edges can be reached again.
        var fitted = WindowGeometry.Fit(placement, screen.WorkingArea, screen.Scaling, minimum);
        Width = fitted.Width;
        Height = fitted.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = fitted.Position;
        if (fitted.Maximized) WindowState = WindowState.Maximized;
    }

    void SavePlacement()
    {
        // The whole screen is a way to look at one page, not a place of the window.
        if (WindowState == WindowState.Minimized || WindowState == WindowState.FullScreen || _fullScreen) return;
        var maximized = WindowState == WindowState.Maximized;
        var previous = _settings.Current.Window;
        WindowPlacement placement;
        if (NormalBounds() is { } normal)
        {
            // While the window is maximized its Width and Height are those of the screen; Windows keeps the normal bounds.
            var position = maximized ? normal.Position : Position;
            placement = new WindowPlacement(position.X, position.Y, normal.Size.Width, normal.Size.Height, maximized);
        }
        else if (maximized)
        {
            placement = (previous ?? new WindowPlacement(Position.X, Position.Y, 1280, 820, false)) with { Maximized = true };
        }
        else
        {
            placement = new WindowPlacement(Position.X, Position.Y, Math.Round(Width), Math.Round(Height), false);
        }

        var left = Math.Round(_root.ColumnDefinitions[0].ActualWidth);
        _settings.Update(s => s with
        {
            Window = placement,
            LeftPaneWidth = left >= MinLeftWidth ? left : s.LeftPaneWidth,
        });
    }

    (PixelPoint Position, Size Size)? NormalBounds()
    {
        var handle = TryGetPlatformHandle();
        if (handle is null || handle.HandleDescriptor != "HWND") return null;
        var screen = Screens.ScreenFromVisual(this) ?? Screens.Primary;
        var origin = screen is null ? default : screen.WorkingArea.TopLeft - screen.Bounds.TopLeft;
        return WindowGeometry.TryNormalBounds(handle.Handle, RenderScaling, new PixelPoint(origin.X, origin.Y), out var position, out var size)
            ? (position, size)
            : null;
    }

    string FocusName() => FocusManager?.GetFocusedElement() is { } focused ? focused.GetType().Name : "nothing";

    /// <summary>Keeps how far the shown page is scrolled, read from the page every two seconds while the window is open.</summary>
    async Task TrackPageScrollAsync()
    {
        if (!IsVisible || _model.Feed.Selected is not { } card || !_model.Viewer.HasArtifact) return;
        if (await _pageViewer.ReadScrollAsync() is { } offset && _model.Feed.Selected?.Id == card.Id) _pageScroll = (card.Id, offset);
        // Should the program end without a goodbye (a crash), the next start still opens near where the owner was.
        if (DateTime.UtcNow - _placeSavedAt > TimeSpan.FromSeconds(10) && CurrentPlace() != _settings.Current.Place) SavePlace();
    }

    LastPlace CurrentPlace()
    {
        var id = _model.Feed.Selected?.Id;
        var page = _pageScroll is { } scroll && scroll.Id == id ? scroll.Offset : 0;
        return new LastPlace(id, Math.Round(_feedScroll?.Offset.Y ?? 0), Math.Round(page));
    }

    /// <summary>Writes where the owner left off: the shown artifact, the scroll of the feed and of its page.</summary>
    void SavePlace()
    {
        var place = CurrentPlace();
        _placeSavedAt = DateTime.UtcNow;
        _settings.Update(s => s with { Place = place });
    }

    /// <summary>
    /// Opens where the owner left off: selects the artifact (loading the feed down to it), scrolls its page once it has
    /// loaded, and scrolls the feed back once it is long enough.
    /// </summary>
    void RestorePlace(LastPlace? place)
    {
        if (place?.ArtifactId is not { Length: > 0 } id) return;
        if (place.PageOffset > 0) _pageViewer.ScrollWhenLoaded(id, place.PageOffset);
        if (place.FeedOffset > 0)
        {
            _feedOffsetToRestore = place.FeedOffset;
            _feedRestoreUntil = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        }
        _ = _model.ShowArtifactAsync(id);
    }

    /// <summary>Puts the feed back to the saved offset once it can scroll that far (tried while the feed lays out).</summary>
    void RestoreFeedOffset()
    {
        if (_feedOffsetToRestore is not { } offset || _feedScroll is not { } scroll) return;
        var most = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
        // The feed loads page by page; when it is all there (or it takes too long) the nearest place is good enough.
        if (most < offset && (!_model.Feed.HasMore || DateTime.UtcNow > _feedRestoreUntil))
        {
            _feedOffsetToRestore = null;
            if (most > 0) scroll.Offset = new Vector(scroll.Offset.X, most);
            return;
        }

        if (most < offset && _model.Feed.Cards.Count > 0 && most > 0 && scroll.Extent.Height > 0)
        {
            scroll.Offset = new Vector(scroll.Offset.X, most);
            return;
        }

        if (most < offset) return;
        scroll.Offset = new Vector(scroll.Offset.X, offset);
        _feedOffsetToRestore = null;
    }

    void SaveLeftWidth()
    {
        var left = Math.Round(_root.ColumnDefinitions[0].ActualWidth);
        if (left >= MinLeftWidth) _settings.Update(s => s with { LeftPaneWidth = left });
    }

    void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (AllowClose)
        {
            SetFullScreen(false);
            SavePlacement();
            SavePlace();
            _placeTimer.Stop();
            _clock.Stop();
            return;
        }

        e.Cancel = true;
        HideToTray();
    }
}
