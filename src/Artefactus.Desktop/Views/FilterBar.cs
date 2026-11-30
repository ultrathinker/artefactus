using System.ComponentModel;
using Artefactus.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace Artefactus.Desktop;

/// <summary>
/// The quiet top of the feed: a small search box and three buttons (filters, styles, settings). The funnel reveals one row
/// with the Project, Category and Tag pickers; the active filters stay visible as chips that remove themselves on click.
/// </summary>
public sealed class FilterBar : UserControl
{
    readonly MainViewModel _model;
    readonly FilterState _filters;
    readonly TextBox _search;
    readonly Border _searchPill;
    readonly ToggleButton _filtersToggle;
    readonly ToggleButton _stylesToggle;
    readonly Grid _pickers;
    readonly ComboBox _project;
    readonly ComboBox _category;
    readonly ComboBox _tag;
    readonly WrapPanel _chips;
    bool _syncing;

    public FilterBar(MainViewModel model, Action openSettings)
    {
        _model = model;
        _filters = model.Feed.Filters;
        Name = "FilterBar";
        // A user control clips to its bounds, which would cut off the shadow of the search field.
        ClipToBounds = false;

        _search = new TextBox
        {
            Name = "SearchBox",
            Watermark = Strings.SearchPlaceholder,
            InnerLeftContent = new ContentControl
            {
                Content = Ui.Glyph(Ui.SearchGlyph, "TextFaint", 14),
                Margin = new Thickness(2, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
            },
            VerticalAlignment = VerticalAlignment.Center,
        };
        _search.Classes.Add("search");
        // The pill is a border of our own around a bare text box: its shape, its shadow and its focus ring do not depend on
        // how the theme draws the states of a text box.
        _searchPill = new Border { Name = "SearchPill", Child = _search };
        _searchPill.Classes.Add("searchpill");
        _search.GotFocus += (_, _) => _searchPill.Classes.Set("focused", true);
        _search.LostFocus += (_, _) => _searchPill.Classes.Set("focused", false);
        _searchPill.PointerPressed += (_, _) => _search.Focus();
        _search.TextChanged += (_, _) =>
        {
            if (!_syncing) _filters.SetText(_search.Text);
        };

        _filtersToggle = Ui.IconToggle(Ui.FunnelGlyph, Strings.FiltersTooltip, 16, "FiltersToggle");
        _filtersToggle.IsCheckedChanged += (_, _) =>
        {
            if (!_syncing) _model.FiltersOpen = _filtersToggle.IsChecked == true;
        };
        _stylesToggle = Ui.IconToggle(Ui.PaletteGlyph, Strings.StylesTooltip, 16, "StylesToggle");
        _stylesToggle.IsCheckedChanged += (_, _) =>
        {
            if (!_syncing) _model.Mode = _stylesToggle.IsChecked == true ? MainMode.Styles : MainMode.Feed;
        };
        var settings = Ui.IconButton(Ui.GearGlyph, Strings.SettingsTooltip, openSettings, 16, "SettingsButton");

        // The search field across the whole panel, the three buttons centred under it.
        var buttons = new StackPanel
        {
            Name = "BarButtons",
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _filtersToggle, _stylesToggle, settings },
        };
        var top = new StackPanel { Spacing = 4, Children = { _searchPill, buttons } };

        _project = Picker("ProjectPicker", Strings.ProjectPicker);
        _category = Picker("CategoryPicker", Strings.CategoryPicker);
        _tag = Picker("TagPicker", Strings.TagPicker);
        _project.SelectionChanged += (_, _) =>
        {
            if (!_syncing) _filters.SetProject(Value(_project));
        };
        _category.SelectionChanged += (_, _) =>
        {
            if (_syncing) return;
            var picked = _category.SelectedItem as PickerItem;
            _filters.SetCategory(picked?.Value, picked?.Label);
        };
        _tag.SelectionChanged += (_, _) =>
        {
            if (!_syncing) _filters.SetTag(Value(_tag));
        };
        _pickers = new Grid { Name = "FilterRow", ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 6 };
        _pickers.Children.Add(_project);
        Grid.SetColumn(_category, 1);
        _pickers.Children.Add(_category);
        Grid.SetColumn(_tag, 2);
        _pickers.Children.Add(_tag);

        _chips = new WrapPanel { Name = "ChipsRow", Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6 };

        // The window puts the bar into a floating panel over the feed (MainWindow).
        Content = new StackPanel
        {
            Spacing = 8,
            Children = { top, _pickers, _chips },
        };
        Refresh();
    }

    public TextBox SearchBox => _search;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _model.PropertyChanged += OnChanged;
        _model.Feed.PropertyChanged += OnChanged;
        _filters.PropertyChanged += OnChanged;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _model.PropertyChanged -= OnChanged;
        _model.Feed.PropertyChanged -= OnChanged;
        _filters.PropertyChanged -= OnChanged;
        base.OnDetachedFromVisualTree(e);
    }

    void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.FiltersOpen) or nameof(MainViewModel.Mode) or nameof(FeedViewModel.Facets)
            or nameof(FilterState.Chips) or nameof(FilterState.Text) or nameof(FilterState.Project) or nameof(FilterState.Tag)
            or nameof(FilterState.CategoryId))
            Refresh();
    }

    void Refresh()
    {
        _syncing = true;
        try
        {
            if ((_search.Text ?? "").Trim() != _filters.Text) _search.Text = _filters.Text;
            _filtersToggle.IsChecked = _model.FiltersOpen;
            _stylesToggle.IsChecked = _model.Mode == MainMode.Styles;
            // The gallery has nothing to search or filter: the search box and the funnel step aside.
            _searchPill.IsVisible = _model.Mode == MainMode.Feed;
            _filtersToggle.IsVisible = _model.Mode == MainMode.Feed;
            _pickers.IsVisible = _model.FiltersOpen && _model.Mode == MainMode.Feed;

            var facets = _model.Feed.Facets;
            Fill(_project, Strings.ProjectPicker, facets.Projects.Select(p => new PickerItem(p.Value, p.Value)), _filters.Project);
            Fill(_category, Strings.CategoryPicker, facets.Categories.Select(c => new PickerItem(c.Id, c.Name)), _filters.CategoryId);
            Fill(_tag, Strings.TagPicker, facets.Tags.Select(t => new PickerItem(t.Value, "#" + t.Value)), _filters.Tag);

            _chips.Children.Clear();
            foreach (var chip in _filters.Chips)
            {
                var value = chip;
                var button = new Button
                {
                    Content = Ui.Row(5, new TextBlock { Text = chip.Label, VerticalAlignment = VerticalAlignment.Center },
                        Ui.Glyph(Ui.CloseGlyph, "AccentText", 10, 2.2)),
                };
                button.Classes.Add("chip");
                button.Classes.Add("filter");
                ToolTip.SetTip(button, Strings.RemoveFilterTooltip);
                button.Click += (_, _) => _filters.Remove(value);
                _chips.Children.Add(button);
            }

            _chips.IsVisible = _filters.Chips.Count > 0 && _model.Mode == MainMode.Feed;
        }
        finally
        {
            _syncing = false;
        }
    }

    static ComboBox Picker(string name, string placeholder)
    {
        var box = new ComboBox
        {
            Name = name,
            PlaceholderText = placeholder,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            FontSize = 12,
            MinHeight = 32,
        };
        box.Classes.Add("pill");
        return box;
    }

    static string? Value(ComboBox box) => (box.SelectedItem as PickerItem)?.Value;

    /// <summary>The first entry clears the filter; the chosen value stays selected while the list is rebuilt.</summary>
    static void Fill(ComboBox box, string label, IEnumerable<PickerItem> values, string? selected)
    {
        var items = new List<PickerItem> { new(null, Strings.AnyValue + " " + label.ToLowerInvariant()) };
        items.AddRange(values);
        if (selected is not null && items.All(i => i.Value != selected)) items.Add(new PickerItem(selected, selected));
        box.ItemsSource = items;
        box.SelectedItem = selected is null ? null : items.First(i => i.Value == selected);
    }

    sealed record PickerItem(string? Value, string Label)
    {
        public override string ToString() => Label;
    }
}
