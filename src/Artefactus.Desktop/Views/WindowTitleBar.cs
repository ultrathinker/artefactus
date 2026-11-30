using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Path = Avalonia.Controls.Shapes.Path;

namespace Artefactus.Desktop;

/// <summary>
/// The window's own title bar, drawn by the application in the slate of the header panels: taller than the one Windows
/// draws (like a browser's), with the icon, the title and the three caption buttons. Dragging it moves the window, a
/// double click maximizes or restores it.
/// </summary>
internal sealed class WindowTitleBar : Border
{
    /// <summary>The height of the bar; the bar Windows draws is about 31.</summary>
    public const double BarHeight = 40;

    const double ButtonWidth = 46;
    static readonly IBrush Slate = new SolidColorBrush(Color.Parse("#FF262522"));
    static readonly IBrush Glyph = new SolidColorBrush(Color.Parse("#FFEDEAE4"));
    static readonly IBrush Hover = new SolidColorBrush(Color.Parse("#1FFFFFFF"));
    static readonly IBrush Pressed = new SolidColorBrush(Color.Parse("#33FFFFFF"));
    static readonly IBrush CloseHover = new SolidColorBrush(Color.Parse("#FFC42B1C"));
    static readonly IBrush CloseDown = new SolidColorBrush(Color.Parse("#FFB3261E"));

    readonly Window _window;
    readonly Path _maximizeGlyph;

    public WindowTitleBar(Window window, Bitmap? icon)
    {
        _window = window;
        Name = "WindowTitleBar";
        Height = BarHeight;
        Background = Slate;

        var title = new TextBlock
        {
            Text = window.Title,
            Name = "WindowTitle",
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#FFE4E0D9")),
            VerticalAlignment = VerticalAlignment.Center,
            // One line exactly as tall as the letters, so centring the line centres the letters.
            LineHeight = 22,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var start = new StackPanel
        {
            Name = "WindowTitleStart",
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(14, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (icon is not null)
            start.Children.Add(new Image { Name = "WindowTitleIcon", Source = icon, Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center });
        start.Children.Add(title);

        _maximizeGlyph = MaximizeGlyph(false);
        var minimize = CaptionButton("MinimizeButton", Line(), Hover, Pressed, () => window.WindowState = WindowState.Minimized);
        var maximize = CaptionButton("MaximizeButton", _maximizeGlyph, Hover, Pressed, ToggleMaximized);
        var close = CaptionButton("CloseButton", Cross(), CloseHover, CloseDown, window.Close);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(minimize);
        buttons.Children.Add(maximize);
        buttons.Children.Add(close);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(start);
        Grid.SetColumn(buttons, 1);
        grid.Children.Add(buttons);
        Child = grid;

        PointerPressed += OnPressed;
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty) _maximizeGlyph.Data = MaximizeGlyph(window.WindowState == WindowState.Maximized).Data;
            else if (e.Property == Window.TitleProperty) title.Text = window.Title;
        };
    }

    void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
        {
            ToggleMaximized();
            e.Handled = true;
            return;
        }

        _window.BeginMoveDrag(e);
        e.Handled = true;
    }

    void ToggleMaximized() =>
        _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    static Border CaptionButton(string name, Path glyph, IBrush hover, IBrush down, Action click)
    {
        var button = new Border
        {
            Name = name,
            Width = ButtonWidth,
            Background = Brushes.Transparent,
            Child = glyph,
            Cursor = new Cursor(StandardCursorType.Arrow),
        };
        var pressed = false;
        button.PointerEntered += (_, _) =>
        {
            button.Background = hover;
            if (ReferenceEquals(hover, CloseHover)) glyph.Stroke = Brushes.White;
        };
        button.PointerExited += (_, _) =>
        {
            button.Background = Brushes.Transparent;
            glyph.Stroke = Glyph;
            pressed = false;
        };
        button.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) return;
            pressed = true;
            button.Background = down;
            e.Handled = true;
        };
        button.PointerReleased += (_, e) =>
        {
            e.Handled = true;
            if (!pressed) return;
            pressed = false;
            button.Background = hover;
            if (new Rect(button.Bounds.Size).Contains(e.GetPosition(button))) click();
        };
        return button;
    }

    static Path Shape(string data) => new()
    {
        Data = Geometry.Parse(data),
        Stroke = Glyph,
        StrokeThickness = 1,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    static Path Line() => Shape("M0,0.5 L10,0.5");

    static Path Cross() => Shape("M0,0 L10,10 M10,0 L0,10");

    static Path MaximizeGlyph(bool maximized) => maximized
        ? Shape("M0.5,2.5 h7 v7 h-7 Z M2.5,2.5 v-2 h7 v7 h-2")
        : Shape("M0.5,0.5 h9 v9 h-9 Z");
}
