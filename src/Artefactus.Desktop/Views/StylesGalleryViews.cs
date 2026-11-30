using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace Artefactus.Desktop;

/// <summary>The left column in styles mode: the packs, each followed by its templates.</summary>
public sealed class StylesGalleryList : UserControl
{
    readonly StylesGalleryViewModel _gallery;
    readonly ListBox _list;
    readonly TextBlock _empty;
    bool _syncing;

    public StylesGalleryList(StylesGalleryViewModel gallery, Action back)
    {
        _gallery = gallery;
        Name = "StylesGallery";

        var backButton = Ui.IconButton(Ui.BackGlyph, Strings.BackToFeed, back, 16, "BackToFeedButton");
        var heading = Ui.Row(6, backButton, Ui.Text(Strings.StylesHeader, 15, "TextMain", FontWeight.SemiBold));
        heading.Margin = new Thickness(8, 2, 8, 6);

        _list = new ListBox
        {
            Name = "GalleryList",
            ItemTemplate = Ui.Template<StyleGalleryItem>(BuildRow),
        };
        _list.Classes.Add("gallery");
        _list.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _list.SelectedItem is StyleGalleryItem item) _gallery.Selected = item;
        };

        _empty = Ui.Wrap(Strings.NoStyles, 12.5, "TextDim");
        _empty.Margin = new Thickness(16, 8);

        var hint = Ui.Wrap(Strings.MainStyleHint, 11.5, "TextFaint");
        hint.Margin = new Thickness(16, 6, 16, 12);

        var dock = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top);
        dock.Children.Add(heading);
        DockPanel.SetDock(hint, Dock.Bottom);
        dock.Children.Add(hint);
        DockPanel.SetDock(_empty, Dock.Top);
        dock.Children.Add(_empty);
        dock.Children.Add(_list);
        Content = dock;
        Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _gallery.PropertyChanged += OnChanged;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _gallery.PropertyChanged -= OnChanged;
        base.OnDetachedFromVisualTree(e);
    }

    void OnChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    void Refresh()
    {
        _syncing = true;
        try
        {
            if (!ReferenceEquals(_list.ItemsSource, _gallery.Items)) _list.ItemsSource = _gallery.Items;
            _list.SelectedItem = _gallery.Selected;
            _empty.IsVisible = _gallery.Items.Count == 0;
            _empty.Text = _gallery.Error ?? Strings.NoStyles;
        }
        finally
        {
            _syncing = false;
        }
    }

    static Control BuildRow(StyleGalleryItem item)
    {
        if (item.IsHeader)
        {
            var name = Ui.Text(item.Pack.Name, 13, "TextMain", FontWeight.SemiBold);
            var row = Ui.Row(8, name);
            if (item.IsMain)
            {
                var badge = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(6, 1, 6, 2),
                    Child = Ui.Text(Strings.MainStyleBadge, 10.5, "Accent", FontWeight.SemiBold),
                }.Res(Border.BackgroundProperty, "AccentSoft");
                row.Children.Add(badge);
            }

            row.Margin = new Thickness(0, 6, 0, 0);
            return row;
        }

        var title = Ui.Text(item.Label, 12.5, "TextDim");
        title.Margin = new Thickness(12, 0, 0, 0);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        return title;
    }
}

/// <summary>The header in styles mode: the pack, its source and licence, and the main style switch.</summary>
public sealed class StylesGalleryHeader : UserControl
{
    readonly StylesGalleryViewModel _gallery;
    readonly TextBlock _title;
    readonly TextBlock _description;
    readonly TextBlock _source;
    readonly Button _makeMain;
    readonly Border _mainBadge;

    public StylesGalleryHeader(StylesGalleryViewModel gallery)
    {
        _gallery = gallery;
        Name = "StylesHeader";
        _title = Ui.Text("", 18, "TextMain", FontWeight.SemiBold);
        _title.Name = "StyleTitle";
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _description = Ui.Wrap("", 12.5, "TextDim");
        _description.MaxLines = 2;
        _description.TextTrimming = TextTrimming.CharacterEllipsis;
        _source = Ui.Text("", 11.5, "TextFaint");
        _source.TextTrimming = TextTrimming.CharacterEllipsis;

        _makeMain = Ui.TextButton(Strings.MakeMainStyle, _gallery.MakeMain, "accent", "MakeMainStyleButton");
        _mainBadge = new Border
        {
            Name = "MainStyleBadge",
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 3, 10, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Text(Strings.MainStyleBadge, 12, "Accent", FontWeight.SemiBold),
        }.Res(Border.BackgroundProperty, "AccentSoft");

        var texts = Ui.Column(4, _title, _description, _source);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        grid.Children.Add(texts);
        var right = new Panel { Children = { _makeMain, _mainBadge }, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        // A white card floating on the grey desk, like the header of an artifact (App.axaml, Border.panel).
        var card = new Border
        {
            Margin = new Thickness(6, 14, 16, 8),
            Padding = new Thickness(18, 12, 18, 12),
            Child = grid,
        };
        card.Classes.Add("panel");
        card.Classes.Add("header");
        Content = new ThemeVariantScope { RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark, Child = card };
        Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _gallery.PropertyChanged += OnChanged;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _gallery.PropertyChanged -= OnChanged;
        base.OnDetachedFromVisualTree(e);
    }

    void OnChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    void Refresh()
    {
        var item = _gallery.Selected;
        IsVisible = item is not null;
        if (item is null) return;
        var pack = item.Pack;
        _title.Text = item.Template is null ? pack.Name : pack.Name + "  ·  " + item.Template.Title;
        _description.Text = pack.Description;
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(pack.License)) parts.Add(pack.License!);
        if (!string.IsNullOrWhiteSpace(pack.Source)) parts.Add(pack.Source!);
        if (!string.IsNullOrWhiteSpace(pack.Attribution)) parts.Add(pack.Attribution!);
        _source.Text = string.Join("  ·  ", parts);
        _source.IsVisible = parts.Count > 0;
        _makeMain.IsVisible = !_gallery.SelectedIsMain;
        _mainBadge.IsVisible = _gallery.SelectedIsMain;
    }
}
