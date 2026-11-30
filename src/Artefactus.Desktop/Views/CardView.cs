using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace Artefactus.Desktop;

/// <summary>
/// One card of the feed, drawn as a thick white tile standing off the desk, lit from the top left: the front face, a grey
/// side showing on the right and at the bottom, and a soft shadow falling down and to the right. On the face: the thumbnail
/// (the top of the page, or a coloured placeholder with the first letter) with the version and draft badges, one big word,
/// a short text and, centred at the bottom, the time, the author, the unread dot and the archive mark. Every card has the
/// same size, wider than tall; text that does not fit ends in an ellipsis. Under the pointer the tile rises a little.
/// </summary>
public sealed class CardView : UserControl
{
    /// <summary>How far the tile is raised: 0 at rest, 1 under the pointer.</summary>
    public static readonly StyledProperty<double> LiftProperty = AvaloniaProperty.Register<CardView, double>(nameof(Lift));

    /// <summary>The room left free beside the tile, on each side, within the pane.</summary>
    internal const double SideRoom = 2;

    /// <summary>
    /// The room between the pane and the tile on the left, and between the tile (its side included) and the scroll bar on
    /// the right: the padding of the feed plus <see cref="SideRoom"/>.
    /// </summary>
    internal const double EdgeRoom = 18;

    /// <summary>Width to height of the thumbnail on the card: wider than the page picture, which shows from its top.</summary>
    internal const double ThumbnailRatio = 2.0;

    internal const double FaceRadius = 26;
    internal const double FacePadding = 12;

    /// <summary>The corner of the thumbnail follows the corner of the face: the outer radius less the padding.</summary>
    internal const double ThumbnailRadius = FaceRadius - FacePadding;

    internal const int BlurbLines = 3;
    internal const double BlurbLineHeight = 15;

    /// <summary>
    /// A face at least this wide has room for the full text; a narrower one shows a line less of the short text and a
    /// smaller big word, so the card stays wider than tall.
    /// </summary>
    internal const double RoomyWidth = 275;

    /// <summary>How thick the tile is: how far its side shows to the right and below the face.</summary>
    internal const double Thickness = 3.5;

    internal const double RiseOnHover = 4;
    internal static readonly TimeSpan LiftDuration = TimeSpan.FromMilliseconds(220);

    readonly CardViewModel _card;
    readonly Border _thumbnail;
    readonly TextBlock _letter;
    readonly Border _versionBadge;
    readonly TextBlock _versionText;
    readonly Border _draftBadge;
    readonly Border _unreadDot;
    readonly TextBlock _headline;
    readonly TextBlock _blurb;
    readonly TextBlock _meta;
    readonly Control _archived;
    readonly Border _side;
    readonly Panel _blurbBox;
    readonly TranslateTransform _rise = new();
    FeedShadowLayer? _layer;
    double _depth;
    Bitmap? _bitmap;
    Bitmap? _fitted;
    PixelSize _fittedSize;
    bool _fitQueued;
    string? _shownPath;

    public CardView(CardViewModel card)
    {
        _card = card;
        Name = "Card";
        // A user control clips to its bounds, which would cut off the shadow of the tile.
        ClipToBounds = false;

        _letter = new TextBlock
        {
            FontSize = 46,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _versionText = new TextBlock { FontSize = 11, FontWeight = FontWeight.Bold };
        _versionText.Res(TextBlock.ForegroundProperty, "BadgeText");
        _versionBadge = new Border
        {
            Name = "VersionBadge",
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 3),
            Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Child = _versionText,
        }.Res(Border.BackgroundProperty, "BadgeBg");

        var draftText = new TextBlock { Text = Strings.DraftBadge, FontSize = 11, FontWeight = FontWeight.Bold };
        draftText.Res(TextBlock.ForegroundProperty, "DraftText");
        _draftBadge = new Border
        {
            Name = "DraftBadge",
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 3),
            Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = draftText,
            BoxShadow = BoxShadows.Parse("0 2 6 0 #1F000000"),
        }.Res(Border.BackgroundProperty, "DraftBg");

        // The picture is the fill of a rounded border rather than a clipped image: the fill is drawn with smooth edges, a clip
        // is not, and its corners look cut. The page shows from its top.
        _thumbnail = new Border
        {
            Name = "CardThumbnail",
            CornerRadius = new CornerRadius(ThumbnailRadius),
            BorderThickness = new Thickness(1),
            Child = new Panel { Children = { _letter, _draftBadge, _versionBadge } },
        }.Res(Border.BorderBrushProperty, "ThumbBorder");
        _thumbnail.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty) QueueFit();
        };

        // The big word: upper case, centred, on one line.
        _headline = new TextBlock
        {
            Name = "CardHeadline",
            FontSize = 22,
            FontWeight = FontWeight.SemiBold,
            LetterSpacing = 1.2,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            Margin = new Thickness(0, 12, 0, 0),
        };
        _headline.Res(TextBlock.ForegroundProperty, "TextMain");

        _blurb = new TextBlock
        {
            Name = "CardBlurb",
            FontSize = 11.5,
            FontWeight = FontWeight.Medium,
            LineHeight = BlurbLineHeight,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = BlurbLines,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _blurb.Res(TextBlock.ForegroundProperty, "TextDim");
        // The same room on every card, whether the text takes one line or three; a short text sits in the middle of it.
        _blurbBox = new Panel { Height = BlurbLines * BlurbLineHeight, Margin = new Thickness(6, 4, 6, 0), Children = { _blurb } };

        _unreadDot = Ui.Dot("Accent", 7);
        _unreadDot.Name = "UnreadDot";
        _unreadDot.Margin = new Thickness(0, 0, 6, 0);
        ToolTip.SetTip(_unreadDot, Strings.UnreadTooltip);
        _meta = new TextBlock
        {
            Name = "CardMeta",
            FontSize = 11,
            FontWeight = FontWeight.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _meta.Res(TextBlock.ForegroundProperty, "TextFaint");
        _archived = Ui.Glyph(Ui.ArchiveGlyph, "TextFaint", 12, 1.7);
        _archived.Name = "ArchivedMark";
        _archived.Margin = new Thickness(6, 0, 0, 0);
        ToolTip.SetTip(_archived, Strings.ArchivedTooltip);
        // Centred, and the middle column gives the meta line what is left, so a long line ends in an ellipsis.
        var metaRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0),
        };
        metaRow.Children.Add(_unreadDot);
        Grid.SetColumn(_meta, 1);
        metaRow.Children.Add(_meta);
        Grid.SetColumn(_archived, 2);
        metaRow.Children.Add(_archived);

        var body = new StackPanel { Children = { new AspectBox { Ratio = ThumbnailRatio, Child = _thumbnail }, _headline, _blurbBox, metaRow } };
        // The face of the tile; the selection is a black ring (App.axaml, Border.card).
        var face = new Border
        {
            Name = "CardFrame",
            CornerRadius = new CornerRadius(FaceRadius),
            BorderThickness = new Thickness(1.5),
            Padding = new Thickness(FacePadding - 1.5),
            Child = body,
        };
        face.Classes.Add("card");

        // The back of the tile: the shape of the face set off down and to the right, carrying the shadow of the whole tile;
        // the extrusion between the face and the back fills in the side, so the tile reads as one thick piece.
        _side = new Border
        {
            Name = "CardSide",
            CornerRadius = new CornerRadius(FaceRadius),
            IsHitTestVisible = false,
            Background = new SolidColorBrush(TileExtrusion.Far),
        };
        var extrusion = new TileExtrusion { IsHitTestVisible = false };

        Content = new TileStage(_side, extrusion, face, FitTo) { RenderTransform = _rise };
        Transitions = [new DoubleTransition { Property = LiftProperty, Duration = LiftDuration, Easing = new CubicEaseOut() }];
        ApplyLift(0);
        EffectiveViewportChanged += (_, e) => PlaceInLight(e.EffectiveViewport);
        ActualThemeVariantChanged += (_, _) => Refresh();
        Refresh();
    }

    public CardViewModel Card => _card;

    public double Lift
    {
        get => GetValue(LiftProperty);
        set => SetValue(LiftProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty) Lift = IsPointerOver ? 1 : 0;
        else if (change.Property == LiftProperty) ApplyLift(Lift);
    }

    /// <summary>Raises the tile a little; its shadow grows longer and softer.</summary>
    void ApplyLift(double lift)
    {
        _rise.Y = -RiseOnHover * Math.Clamp(lift, 0, 1);
        UpdateShadow();
    }

    /// <summary>
    /// How far down the visible part of the feed the card is: 0 at the top, 1 at the bottom. The light hangs at the upper
    /// left, so the lower a card is, the longer the shadow it casts to the right; the shadows change as the feed scrolls.
    /// </summary>
    internal double Depth => _depth;

    /// <summary>How far to the right the shadow of the tile reaches beyond its side.</summary>
    internal double ShadowReach { get; private set; }

    void PlaceInLight(Rect viewport)
    {
        if (viewport.Height < 1 || Bounds.Height < 1) return;
        // The viewport comes in the coordinates of the card: its top lies at viewport.Y, so the card starts -viewport.Y below it.
        var depth = Math.Clamp((Bounds.Height / 2 - viewport.Y) / viewport.Height, 0, 1);
        if (Math.Abs(depth - _depth) < 0.003) return;
        _depth = depth;
        UpdateShadow();
    }

    /// <summary>
    /// The shadow the tile casts on the wall: long, wide and soft, to the right and a little down, a warm dark like the wall.
    /// It lengthens with <see cref="Depth"/> and when the tile is raised.
    /// </summary>
    internal BoxShadow CastShadow { get; private set; }

    /// <summary>
    /// Where the back of the tile lies in the coordinates of <paramref name="relativeTo"/>, the rise under the pointer
    /// included; null while the card is not laid out.
    /// </summary>
    internal Rect? TileRect(Visual relativeTo)
    {
        if (_side.Bounds.Width < 1 || _side.TranslatePoint(default, relativeTo) is not { } origin) return null;
        return new Rect(origin, _side.Bounds.Size);
    }

    /// <summary>
    /// Works out the cast shadow. In a feed with a shadow layer the layer draws it, under all the cards; a card on its own
    /// draws it itself. A short dark shadow close to the tile is always the card's own.
    /// </summary>
    void UpdateShadow()
    {
        var lift = Math.Clamp(Lift, 0, 1);
        ShadowReach = 16 + 30 * _depth + 8 * lift;
        CastShadow = new BoxShadow
        {
            OffsetX = ShadowReach,
            OffsetY = 9 + 10 * _depth + 5 * lift,
            Blur = 44 + 26 * _depth + 10 * lift,
            Spread = 3,
            Color = Color.FromArgb(0x8A, 0x3E, 0x33, 0x27),
        };
        var contact = new BoxShadow { OffsetX = 2, OffsetY = 2, Blur = 6, Color = Color.FromArgb(0x33, 0x2A, 0x24, 0x1C) };
        if (_layer is null)
        {
            _side.BoxShadow = new BoxShadows(CastShadow, [contact]);
        }
        else
        {
            _side.BoxShadow = new BoxShadows(contact);
            _layer.InvalidateVisual();
        }
    }

    /// <summary>The number of lines of the short text a face of this width shows.</summary>
    internal static int BlurbLinesFor(double faceWidth) => faceWidth >= RoomyWidth ? BlurbLines : BlurbLines - 1;

    /// <summary>Fits the text to the width of the face, before the face is measured.</summary>
    void FitTo(double faceWidth)
    {
        if (double.IsInfinity(faceWidth) || faceWidth < 1) return;
        var lines = BlurbLinesFor(faceWidth);
        if (_blurb.MaxLines == lines) return;
        _blurb.MaxLines = lines;
        _blurbBox.Height = lines * BlurbLineHeight;
        _headline.FontSize = lines == BlurbLines ? 22 : 19;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _card.PropertyChanged += OnCardChanged;
        _layer = FeedShadowLayer.For(this.FindAncestorOfType<ListBox>());
        _layer?.Add(this);
        UpdateShadow();
        Refresh();
        _card.RequestThumbnail();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _card.PropertyChanged -= OnCardChanged;
        _layer?.Remove(this);
        _layer = null;
        ReleaseBitmap();
        base.OnDetachedFromVisualTree(e);
    }

    void OnCardChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    void Refresh()
    {
        _headline.Text = _card.Headline.ToUpper(CultureInfo.CurrentCulture);
        _blurb.Text = _card.Blurb;
        ToolTip.SetTip(_headline, _card.Title);
        _meta.Text = _card.MetaLine;
        _unreadDot.IsVisible = _card.IsUnread;
        _draftBadge.IsVisible = _card.IsDraft;
        _versionBadge.IsVisible = _card.VersionBadge is not null;
        _versionText.Text = _card.VersionBadge ?? "";
        _archived.IsVisible = _card.IsArchived;
        var dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        _letter.Foreground = new SolidColorBrush(_card.Placeholder.LetterColor(dark));
        _letter.Text = _card.Placeholder.Letter;
        ShowThumbnail(_card.ThumbnailPath);
        _letter.IsVisible = _bitmap is null;
        if (_bitmap is null) _thumbnail.Background = _card.Placeholder.BackgroundBrush(dark);
        else ShowFitted();
    }

    /// <summary>
    /// The page picture, scaled once (high quality) to the very pixels the card shows it at: drawing a large picture small
    /// on every frame blurs and breaks up the small text of the page; a picture of the right size keeps it clean. The
    /// fit is made again when the card changes its width.
    /// </summary>
    void ShowFitted()
    {
        if (_bitmap is null) return;
        var wanted = FittedSize();
        if (wanted is { } size && (_fitted is null || _fittedSize != size))
        {
            var old = _fitted;
            _fitted = _bitmap.CreateScaledBitmap(size, BitmapInterpolationMode.HighQuality);
            _fittedSize = size;
            old?.Dispose();
        }

        var shown = _fitted ?? _bitmap;
        _thumbnail.Background = new ImageBrush(shown) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top };
    }

    /// <summary>The pixel size of the picture at the width the card shows it, keeping its aspect; null before layout.</summary>
    PixelSize? FittedSize()
    {
        if (_bitmap is null || TopLevel.GetTopLevel(this) is not { } top || _thumbnail.Bounds.Width < 4) return null;
        var width = (int)Math.Ceiling(_thumbnail.Bounds.Width * top.RenderScaling);
        if (width >= _bitmap.PixelSize.Width) return null;
        var height = Math.Max(1, (int)Math.Round((double)width * _bitmap.PixelSize.Height / _bitmap.PixelSize.Width));
        return new PixelSize(width, height);
    }

    void QueueFit()
    {
        if (_fitQueued || _bitmap is null) return;
        _fitQueued = true;
        void Fit()
        {
            _fitQueued = false;
            ShowFitted();
        }

        // The first fit at once; later ones once the width has settled (a splitter drag changes it many times a second).
        if (_fitted is null) Avalonia.Threading.Dispatcher.UIThread.Post(Fit, Avalonia.Threading.DispatcherPriority.Background);
        else Avalonia.Threading.DispatcherTimer.RunOnce(Fit, TimeSpan.FromMilliseconds(120));
    }

    /// <summary>The size the picture is drawn from (tests).</summary>
    internal PixelSize? ShownPictureSize => (_fitted ?? _bitmap)?.PixelSize;

    /// <summary>A page picture is shown on the card.</summary>
    internal bool ShowsPicture => _bitmap is not null;

    void ShowThumbnail(string? path)
    {
        if (path == _shownPath) return;
        ReleaseBitmap();
        _shownPath = path;
        if (path is null) return;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            _bitmap = new Bitmap(stream);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            AppLog.Warn("A thumbnail could not be read: " + e.Message);
        }
    }

    void ReleaseBitmap()
    {
        if (_bitmap is not null) _thumbnail.Background = null;
        _fitted?.Dispose();
        _fitted = null;
        _bitmap?.Dispose();
        _bitmap = null;
        _shownPath = null;
    }
}

/// <summary>
/// Lays out a tile: the face takes the width less the side of the tile and <see cref="CardView.SideRoom"/>, centred; the side
/// lies under it, set off by <see cref="CardView.Thickness"/> down and to the right, with room left below for the shadow.
/// </summary>
sealed class TileStage : Panel
{
    internal const double ShadowRoom = 8;

    readonly Control _side;
    readonly Control _extrusion;
    readonly Control _face;
    readonly Action<double> _fit;

    public TileStage(Control side, Control extrusion, Control face, Action<double> fit)
    {
        _side = side;
        _extrusion = extrusion;
        _face = face;
        _fit = fit;
        ClipToBounds = false;
        Children.Add(side);
        Children.Add(extrusion);
        Children.Add(face);
    }

    internal static double FaceWidth(double width) =>
        double.IsInfinity(width) ? width : Math.Max(0, Math.Round(width - CardView.Thickness - 2 * CardView.SideRoom));

    protected override Size MeasureOverride(Size availableSize)
    {
        var faceWidth = FaceWidth(availableSize.Width);
        _fit(faceWidth);
        _face.Measure(new Size(faceWidth, double.PositiveInfinity));
        _side.Measure(_face.DesiredSize);
        _extrusion.Measure(_face.DesiredSize);
        var width = double.IsInfinity(availableSize.Width) ? _face.DesiredSize.Width + CardView.Thickness : availableSize.Width;
        return new Size(width, _face.DesiredSize.Height + CardView.Thickness + ShadowRoom);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = Math.Min(FaceWidth(finalSize.Width), finalSize.Width - CardView.Thickness);
        var height = _face.DesiredSize.Height;
        var left = Math.Round((finalSize.Width - width - CardView.Thickness) / 2);
        _side.Arrange(new Rect(left + CardView.Thickness, CardView.Thickness, width, height));
        _extrusion.Arrange(new Rect(left, 0, width, height));
        _face.Arrange(new Rect(left, 0, width, height));
        return finalSize;
    }
}

/// <summary>
/// The side of a tile: copies of its rounded outline, one for every pixel of depth between the face and the back, shading
/// from a light grey under the face to a darker grey at the back.
/// </summary>
sealed class TileExtrusion : Control
{
    // The light comes from the top left, so the right side and the bottom are in shade.
    // Darker than the wall behind, so the thickness reads against both the white face and the wall.
    internal static readonly Color Near = Color.FromRgb(0xBF, 0xBB, 0xB3);
    internal static readonly Color Far = Color.FromRgb(0x9C, 0x97, 0x8D);

    public TileExtrusion() => ClipToBounds = false;

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (size.Width < 1 || size.Height < 1) return;
        var steps = (int)Math.Ceiling(CardView.Thickness * 2);
        for (var i = steps; i >= 1; i--)
        {
            var offset = CardView.Thickness * i / steps;
            var t = (double)i / steps;
            var color = Color.FromRgb(Mix(Near.R, Far.R, t), Mix(Near.G, Far.G, t), Mix(Near.B, Far.B, t));
            context.DrawRectangle(new SolidColorBrush(color), null, new RoundedRect(new Rect(new Point(offset, offset), size), CardView.FaceRadius));
        }
    }

    static byte Mix(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);
}
