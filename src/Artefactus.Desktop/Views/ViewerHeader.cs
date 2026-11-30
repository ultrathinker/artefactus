using System.ComponentModel;
using Artefactus.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Artefactus.Desktop;

/// <summary>
/// The header above the page: Prev/Next, the title (click to rename), the version picker and the actions; below them the
/// project, category and tag chips (click to change), the author and the time; then the quiet line about a stopped
/// navigation. The header never overlaps the web view: everything that drops down opens in a window of its own.
/// </summary>
public sealed class ViewerHeader : UserControl
{
    /// <summary>The room between the header and the page under it.</summary>
    internal const double GapBelow = 24;

    readonly ViewerViewModel _viewer;
    readonly Func<Facets> _facets;
    readonly ContentControl _titleHost = new() { Name = "TitleHost", VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _title;
    readonly Border _titleFrame;
    Button? _copyId;
    readonly CountdownClose _noticeClose;
    readonly ComboBox _versions;
    readonly Button _deleteVersion;
    readonly WrapPanel _chips = new() { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6 };
    readonly TextBlock _byline;
    readonly Border _notice;
    readonly SelectableTextBlock _noticeText;
    readonly TimedNotice _status;
    string? _editing;
    bool _syncingVersions;

    public ViewerHeader(ViewerViewModel viewer, Func<Facets> facets, Action previous, Action next)
    {
        _viewer = viewer;
        _facets = facets;
        Name = "ViewerHeader";

        _title = new TextBlock
        {
            Name = "ViewerTitle",
            FontSize = 21,
            FontWeight = FontWeight.ExtraBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _title.Res(TextBlock.ForegroundProperty, "TextMain");
        // A transparent background makes the whole title area clickable, not only the glyphs. The title sits in from the
        // edge of its box by the frame of the rename field (TitleEditInset): the field then fills the same box and its text
        // stands exactly where the title was. Nothing reaches out of the box - a content control cuts off what does.
        _titleFrame = new Border
        {
            Name = "TitleFrame",
            Background = Brushes.Transparent,
            Padding = new Thickness(TitleEditInset, 0, 0, 0),
            Child = _title,
            Cursor = new Cursor(StandardCursorType.Ibeam),
        };
        ToolTip.SetTip(_titleFrame, Strings.EditTitleTooltip);
        _titleFrame.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_titleFrame).Properties.IsLeftButtonPressed || !_viewer.HasArtifact) return;
            e.Handled = true;
            BeginEdit("title");
        };
        _titleHost.Content = _titleFrame;

        _versions = new ComboBox
        {
            Name = "VersionPicker",
            MinWidth = 150,
            MaxWidth = 320,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _versions.Classes.Add("soft");
        ToolTip.SetTip(_versions, Strings.VersionsTooltip);
        _versions.SelectionChanged += (_, _) =>
        {
            if (_syncingVersions) return;
            if (_versions.SelectedItem is VersionChoice choice) _viewer.SelectedVersion = choice;
        };
        // Delete the shown version: half the size of the buttons on the right, hanging on the lower right corner of the
        // picker (drawn there by a transform, so the picker keeps its place in the row).
        _deleteVersion = new Button
        {
            Name = "DeleteVersionButton",
            Content = Ui.Glyph(Ui.TrashGlyph, "TextDim", DeleteVersionGlyph, 2.4),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            RenderTransform = new TranslateTransform(6, 6),
        };
        _deleteVersion.Classes.Add("mini");
        ToolTip.SetTip(_deleteVersion, Strings.DeleteVersionTooltip);
        _deleteVersion.Click += (_, _) => _ = _viewer.DeleteVersionAsync();
        var versionBox = new Panel { Name = "VersionBox", VerticalAlignment = VerticalAlignment.Center, Children = { _versions, _deleteVersion } };

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto"), ColumnSpacing = 4 };
        var prev = Ui.IconButton(Ui.ChevronUpGlyph, Strings.PreviousTooltip, previous, 16, "PreviousButton");
        var nextButton = Ui.IconButton(Ui.ChevronDownGlyph, Strings.NextTooltip, next, 16, "NextButton");
        prev.Classes.Add("round");
        nextButton.Classes.Add("round");
        top.Children.Add(prev);
        Grid.SetColumn(nextButton, 1);
        top.Children.Add(nextButton);
        // The copy-id button right before the title: the id is how an AI agent knows which artifact the owner means.
        var copyId = Ui.IconButton(Ui.CopyGlyph, Strings.CopyIdTooltip, () => _ = CopyIdAsync(), 16, "CopyIdButton");
        _copyId = copyId;
        var titleRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(8, 0, 12, 0) };
        titleRow.Children.Add(copyId);
        _titleHost.Margin = new Thickness(2, 0, 0, 0);
        // The box of the title is as tall as the buttons of the row and cuts nothing: the frame makes the rename field a
        // hair taller than the row, and it must neither be shaved nor push the header - and the page under it - down.
        _titleHost.Height = RowHeight;
        _titleHost.ClipToBounds = false;
        Grid.SetColumn(_titleHost, 1);
        titleRow.Children.Add(_titleHost);
        Grid.SetColumn(titleRow, 2);
        top.Children.Add(titleRow);
        Grid.SetColumn(versionBox, 3);
        top.Children.Add(versionBox);
        var actions = Ui.Row(0,
            Ui.IconButton(Ui.FullScreenGlyph, Strings.FullScreenTooltip, () => FullScreenRequested?.Invoke(this, EventArgs.Empty), 16, "FullScreenButton"),
            Ui.IconButton(Ui.ExternalGlyph, Strings.OpenInBrowserTooltip, _viewer.OpenInBrowser, 16, "OpenInBrowserButton"),
            Ui.IconButton(Ui.FolderGlyph, Strings.OpenFolderTooltip, () => _ = _viewer.OpenFolderAsync(), 16, "OpenFolderButton"),
            Ui.IconButton(Ui.FileGlyph, Strings.CopyPathTooltip, () => _ = _viewer.CopyPathAsync(), 16, "CopyPathButton"),
            Ui.IconButton(Ui.TrashGlyph, Strings.TrashTooltip, () => TrashRequested?.Invoke(this, EventArgs.Empty), 16, "TrashButton"));
        actions.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(actions, 4);
        top.Children.Add(actions);

        _byline = new TextBlock { Name = "Byline", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        _byline.Res(TextBlock.ForegroundProperty, "TextDim");

        _noticeText = new SelectableTextBlock
        {
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            SelectionBrush = new SolidColorBrush(Color.Parse("#7A5E9A76")),
        };
        _noticeText.Res(TextBlock.ForegroundProperty, "NoticeText");
        var noticeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 6 };
        var shield = Ui.Glyph(Ui.ShieldGlyph, "NoticeText", 14, 1.7);
        noticeRow.Children.Add(shield);
        Grid.SetColumn(_noticeText, 1);
        noticeRow.Children.Add(_noticeText);
        var openBlocked = Ui.TextButton(Strings.OpenInBrowser, _viewer.OpenBlockedInBrowser, "link", "OpenBlockedButton");
        openBlocked.FontSize = 12;
        Grid.SetColumn(openBlocked, 2);
        noticeRow.Children.Add(openBlocked);
        _noticeClose = new CountdownClose { Name = "BlockedNoticeClose", VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_noticeClose, Strings.CloseNoticeTooltip);
        _noticeClose.Closed += (_, _) => _viewer.DismissBlocked();
        Grid.SetColumn(_noticeClose, 3);
        noticeRow.Children.Add(_noticeClose);
        _notice = new Border
        {
            Name = "BlockedNotice",
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 3, 6, 3),
            Child = noticeRow,
        }.Res(Border.BackgroundProperty, "NoticeBg");

        // The result of the last action: selectable, closes by itself after a while (TimedNotice).
        _status = new TimedNotice("ViewerStatus", "TextDim") { Margin = new Thickness(4, 0, 0, 0) };
        _status.Closed += (_, _) => _viewer.Status = null;

        var body = new StackPanel { Spacing = 10, Children = { top, _chips, _notice, _status } };
        // A white card floating on the grey desk (App.axaml, Border.panel).
        var card = new Border
        {
            Name = "HeaderCard",
            Margin = new Thickness(0, 14, 16, GapBelow),
            // The same height as the search panel on the left (MainWindow.HeaderHeight).
            MinHeight = MainWindow.HeaderHeight,
            Padding = new Thickness(12, 12, 16, 12),
            Child = body,
        };
        card.Classes.Add("panel");
        // A header always sits over a shown page (MainWindow shows it only with one).
        card.Classes.Add("header");
        // Its shadow falls on the page under it: the page is a native window, so it is laid over the page (RoundedNativeCorners).
        RoundedNativeCorners.ShadowCaster = card;
        // Slate, like the search panel on the left: the dark side of the palette, so all inside turns light.
        Content = new ThemeVariantScope { RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark, Child = card };

        Refresh();
    }

    /// <summary>The trash button: the window asks, then moves the whole artifact to the trash (the same path as the Delete key).</summary>
    public event EventHandler? TrashRequested;

    /// <summary>The button "the page on the whole screen" was pressed.</summary>
    public event EventHandler? FullScreenRequested;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _viewer.PropertyChanged += OnViewerChanged;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _viewer.PropertyChanged -= OnViewerChanged;
        base.OnDetachedFromVisualTree(e);
    }

    void OnViewerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewerViewModel.Details)) _editing = null;
        Refresh();
    }

    void Refresh()
    {
        if (_editing != "title")
        {
            _title.Text = _viewer.Title;
            _titleHost.Content = _titleFrame;
        }

        _syncingVersions = true;
        try
        {
            if (!ReferenceEquals(_versions.ItemsSource, _viewer.Versions)) _versions.ItemsSource = _viewer.Versions;
            _versions.SelectedItem = _viewer.SelectedVersion;
            _versions.IsVisible = _viewer.Versions.Count > 0;
            _deleteVersion.IsVisible = _versions.IsVisible && _viewer.CanDeleteVersion;
        }
        finally
        {
            _syncingVersions = false;
        }

        _byline.Text = _viewer.Byline;
        ToolTip.SetTip(_byline, _viewer.BylineTooltip);
        var blocked = _viewer.BlockedUrl is null ? null : Strings.BlockedPrefix + _viewer.BlockedUrl;
        if (_notice.IsVisible != blocked is not null || (blocked is not null && blocked != _noticeText.Text))
        {
            if (blocked is null) _noticeClose.Stop();
            else _noticeClose.Start(TimeSpan.FromSeconds(TimedNotice.Seconds));
        }

        _notice.IsVisible = blocked is not null;
        _noticeText.Text = blocked;
        ToolTip.SetTip(_noticeText, _viewer.BlockedUrl);
        _status.Show(_viewer.Status);
        BuildChips();
    }

    void BuildChips()
    {
        _chips.Children.Clear();
        if (!_viewer.HasArtifact) return;
        var facets = _facets();

        if (_editing == "project")
            _chips.Children.Add(Editor(_viewer.Project ?? "", facets.Projects.Select(p => p.Value), v => _ = _viewer.SetProjectAsync(v)));
        else
            _chips.Children.Add(Chip(_viewer.Project, Strings.AddProject, Strings.ProjectTooltip, () => BeginEdit("project"), "ProjectChip"));

        if (_editing == "category")
            _chips.Children.Add(Editor(_viewer.CategoryName ?? "", facets.Categories.Select(c => c.Name), v => _ = _viewer.SetCategoryAsync(v)));
        else
            _chips.Children.Add(Chip(_viewer.CategoryName, Strings.AddCategory, Strings.CategoryTooltip, () => BeginEdit("category"), "CategoryChip"));

        foreach (var tag in _viewer.Tags)
        {
            var value = tag;
            var chip = new Button
            {
                Content = Ui.Row(4, new TextBlock { Text = "#" + tag, VerticalAlignment = VerticalAlignment.Center },
                    Ui.Glyph(Ui.CloseGlyph, "TextFaint", 10, 2)),
            };
            chip.Classes.Add("chip");
            ToolTip.SetTip(chip, Strings.TagTooltip);
            chip.Click += (_, _) => _ = _viewer.RemoveTagAsync(value);
            _chips.Children.Add(chip);
        }

        if (_editing == "tag")
            _chips.Children.Add(Editor("", facets.Tags.Select(t => t.Value), v => _ = _viewer.AddTagAsync(v), 110));
        else
            _chips.Children.Add(Chip(null, Strings.AddTag, Strings.AddTag, () => BeginEdit("tag"), "AddTagChip"));

        _chips.Children.Add(_byline);
    }

    static Button Chip(string? value, string empty, string tooltip, Action onClick, string name)
    {
        var chip = new Button { Name = name, Content = value ?? empty };
        chip.Classes.Add("chip");
        if (value is null) chip.Classes.Add("ghost");
        ToolTip.SetTip(chip, tooltip);
        chip.Click += (_, _) => onClick();
        return chip;
    }

    InlineEditor Editor(string initial, IEnumerable<string> suggestions, Action<string> commit, double minWidth = 140) =>
        new(initial, suggestions, commit, EndEdit, minWidth);

    void BeginEdit(string what)
    {
        _editing = what;
        if (what == "title")
        {
            // In place: the same size and weight as the title, the text exactly where the title was, as wide as the title area.
            var editor = new InlineEditor(_viewer.Title, [], v => _ = _viewer.RenameAsync(v), EndEdit, 240)
            {
                Name = "TitleEditor",
                MaxWidth = double.PositiveInfinity,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            editor.Classes.Add("titleedit");
            _titleHost.Content = editor;
            return;
        }

        BuildChips();
    }

    /// <summary>How far the text of the title editor sits in from its edge (border and padding of App.axaml titleedit).</summary>
    internal const double TitleEditInset = 8;

    /// <summary>The height of the top row: a glyph of 16 in a button with 8 around it (App.axaml, Button.icon).</summary>
    internal const double RowHeight = 32;

    /// <summary>The glyph of the delete-version button: half of the 16 of the buttons on the right, and a hair for legibility.</summary>
    internal const double DeleteVersionGlyph = 9;

    async Task CopyIdAsync()
    {
        await _viewer.CopyIdAsync();
        if (_copyId is not { } button) return;
        // A tick for a moment: the ID is in the clipboard.
        button.Content = Ui.Glyph(Ui.CheckGlyph, "Select", 16, 2);
        Avalonia.Threading.DispatcherTimer.RunOnce(() => button.Content = Ui.Glyph(Ui.CopyGlyph, "TextDim", 16), TimeSpan.FromSeconds(1.5));
    }

    void EndEdit()
    {
        _editing = null;
        Avalonia.Threading.Dispatcher.UIThread.Post(Refresh);
    }
}
