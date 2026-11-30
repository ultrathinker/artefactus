using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace Artefactus.Desktop;

/// <summary>Small builders for the windows, so that the layout code reads like the picture. Colours follow the theme.</summary>
public static class Ui
{
    /// <summary>Binds a property to a theme resource, so the control follows a light/dark switch.</summary>
    public static T Res<T>(this T control, AvaloniaProperty property, string key) where T : Control
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }

    public static IBrush Brush(string key) =>
        Application.Current?.TryGetResource(key, Application.Current.ActualThemeVariant, out var value) == true && value is IBrush brush
            ? brush
            : Brushes.Gray;

    public static TextBlock Text(string text, double size = 13, string brush = "TextMain", FontWeight? weight = null)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = weight ?? FontWeight.Normal,
        };
        return block.Res(TextBlock.ForegroundProperty, brush);
    }

    public static TextBlock Wrap(string text, double size = 13, string brush = "TextMain")
    {
        var block = Text(text, size, brush);
        block.TextWrapping = TextWrapping.Wrap;
        return block;
    }

    public static StackPanel Row(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    public static StackPanel Column(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = spacing };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    public static Button IconButton(string glyph, string tooltip, Action onClick, double size = 16, string? name = null)
    {
        var button = new Button { Content = Glyph(glyph, "TextDim", size) };
        if (name is not null) button.Name = name;
        button.Classes.Add("icon");
        ToolTip.SetTip(button, tooltip);
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Avalonia.Controls.Primitives.ToggleButton IconToggle(string glyph, string tooltip, double size = 16, string? name = null)
    {
        var button = new Avalonia.Controls.Primitives.ToggleButton { Content = Glyph(glyph, "TextDim", size) };
        if (name is not null) button.Name = name;
        button.Classes.Add("icon");
        ToolTip.SetTip(button, tooltip);
        return button;
    }

    public static Button TextButton(string text, Action onClick, string? kind = null, string? name = null)
    {
        var button = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center };
        if (kind is not null) button.Classes.Add(kind);
        if (name is not null) button.Name = name;
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>A stroke drawing on a 24-unit canvas, scaled to <paramref name="size"/>.</summary>
    public static Control Glyph(string data, string brushKey, double size = 16, double thickness = 1.8)
    {
        var path = new Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
        };
        path.Res(Shape.StrokeProperty, brushKey);
        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Canvas { Width = 24, Height = 24, Children = { path } },
        };
    }

    public static Border Dot(string brushKey, double size = 8) => new Border
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size / 2),
        VerticalAlignment = VerticalAlignment.Center,
    }.Res(Border.BackgroundProperty, brushKey);

    /// <summary>An item template that also copes with the empty content a list hands its templates while it recycles items.</summary>
    public static Avalonia.Controls.Templates.FuncDataTemplate<T> Template<T>(Func<T, Control> build, bool recycle = false)
        where T : class => new((item, _) => item is null ? new Panel() : build(item), recycle);

    public static Border Divider() => new Border { Height = 1 }.Res(Border.BackgroundProperty, "Divider");

    // Stroke glyphs on a 24-unit canvas.
    public const string SearchGlyph = "M16.5,10.5 A6,6 0 1 1 4.5,10.5 A6,6 0 1 1 16.5,10.5 M15,15 L20,20";
    public const string FunnelGlyph = "M4,5 L20,5 L14,12.5 L14,18.5 L10,20.5 L10,12.5 Z";
    public const string PaletteGlyph =
        "M12,3 C7,3 3,7 3,12 C3,17 7,21 12,21 C13.4,21 14,20.2 14,19.2 C14,17.8 13,17.4 13,16.2 C13,15 14,14.2 15.4,14.2 " +
        "L17.5,14.2 C19.5,14.2 21,12.8 21,10.8 C21,6.5 17,3 12,3 Z M7.6,11.2 L7.6,11.3 M10,7.4 L10,7.5 M14.6,7.4 L14.6,7.5";
    public const string GearGlyph =
        "M10.3,5.0 L10.4,2.1 L13.6,2.1 L13.7,5.0 A7.2,7.2 0 0 1 15.7,5.8 L17.9,3.9 L20.1,6.1 L18.2,8.3 " +
        "A7.2,7.2 0 0 1 19.0,10.3 L21.9,10.4 L21.9,13.6 L19.0,13.7 A7.2,7.2 0 0 1 18.2,15.7 L20.1,17.9 L17.9,20.1 " +
        "L15.7,18.2 A7.2,7.2 0 0 1 13.7,19.0 L13.6,21.9 L10.4,21.9 L10.3,19.0 A7.2,7.2 0 0 1 8.3,18.2 L6.1,20.1 " +
        "L3.9,17.9 L5.8,15.7 A7.2,7.2 0 0 1 5.0,13.7 L2.1,13.6 L2.1,10.4 L5.0,10.3 A7.2,7.2 0 0 1 5.8,8.3 " +
        "L3.9,6.1 L6.1,3.9 L8.3,5.8 A7.2,7.2 0 0 1 10.3,5.0 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12";
    public const string ExternalGlyph = "M14,4 L20,4 L20,10 M20,4 L11,13 M18,14 L18,20 L4,20 L4,6 L10,6";
    public const string FolderGlyph = "M3,6.5 L9.5,6.5 L11.5,9 L21,9 L21,19 L3,19 Z";
    public const string CopyGlyph = "M9,9 L20,9 L20,20 L9,20 Z M5,15 L4,15 L4,4 L15,4 L15,5";
    public const string FileGlyph = "M6,3 L14,3 L19,8 L19,21 L6,21 Z M14,3 L14,8 L19,8 M9,12.5 L16,12.5 M9,16 L16,16";
    public const string CheckGlyph = "M5,12.5 L10,17.5 L19,7";
    public const string FullScreenGlyph = "M4,9 L4,4 L9,4 M15,4 L20,4 L20,9 M20,15 L20,20 L15,20 M9,20 L4,20 L4,15";
    public const string ExitFullScreenGlyph = "M9,4 L9,9 L4,9 M15,4 L15,9 L20,9 M20,15 L15,15 L15,20 M4,15 L9,15 L9,20";
    public const string MenuGlyph = "M6,8 L18,8 M6,12 L18,12 M6,16 L18,16";
    public const string TrashGlyph = "M4,7 L20,7 M9,7 L9,4 L15,4 L15,7 M6,7 L7,20 L17,20 L18,7 M10,11 L10,16 M14,11 L14,16";
    public const string CloseGlyph = "M7,7 L17,17 M17,7 L7,17";
    public const string ChevronUpGlyph = "M6,15 L12,9 L18,15";
    public const string ChevronDownGlyph = "M6,9 L12,15 L18,9";
    public const string ArchiveGlyph = "M4,5 L20,5 L20,9 L4,9 Z M5.5,9 L5.5,19 L18.5,19 L18.5,9 M10,13 L14,13";
    public const string BackGlyph = "M19,12 L5,12 M11,6 L5,12 L11,18";
    public const string PlusGlyph = "M12,5 L12,19 M5,12 L19,12";
    public const string ShieldGlyph = "M12,3 L19,6 L19,11 C19,15.5 16,19 12,21 C8,19 5,15.5 5,11 L5,6 Z";
}
