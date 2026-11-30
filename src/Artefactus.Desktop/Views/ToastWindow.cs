using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Artefactus.Desktop;

/// <summary>
/// A dark notice above the tray. It never takes the focus away from what the owner is doing (<c>ShowActivated</c> is
/// false); a click opens the window on the artifact, the close mark only closes the notice.
/// </summary>
public sealed class ToastWindow : Window
{
    public const double ShadowMargin = 12;
    public const double CardWidth = 340;

    readonly Action _activate;
    bool _closed;

    public ToastWindow(ToastContent content, Action activate)
    {
        _activate = activate;
        ArtifactId = content.ArtifactId;
        Title = Strings.AppName;
        Width = CardWidth + 2 * ShadowMargin;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var close = Ui.IconButton(Ui.CloseGlyph, Strings.ToastCloseTooltip, Dismiss, 12);
        close.Margin = new Thickness(8, -2, -4, 0);
        var heading = new TextBlock
        {
            Text = content.Author is null ? content.Heading : content.Heading + " · " + content.Author,
            FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        }.Res(TextBlock.ForegroundProperty, "ToastDim");
        var dot = Ui.Dot("ToastAccent", 7);
        dot.Margin = new Thickness(0, 0, 7, 0);
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        top.Children.Add(dot);
        Grid.SetColumn(heading, 1);
        top.Children.Add(heading);
        Grid.SetColumn(close, 2);
        top.Children.Add(close);

        var title = new TextBlock
        {
            Name = "ToastTitle",
            Text = content.Title,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 3, 0, 0),
        }.Res(TextBlock.ForegroundProperty, "ToastText");

        var card = new Border
        {
            Margin = new Thickness(ShadowMargin),
            Padding = new Thickness(16, 12, 14, 14),
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            BoxShadow = BoxShadows.Parse("0 4 16 0 #50000000"),
            Child = new StackPanel { Children = { top, title } },
        }.Res(Border.BackgroundProperty, "ToastBg").Res(Border.BorderBrushProperty, "ToastBorder");
        card.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
            _activate();
            Dismiss();
        };
        Content = card;
        Opened += (_, _) => ToastStack.Add(this);
        Closed += (_, _) =>
        {
            _closed = true;
            ToastStack.Remove(this);
        };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == ClientSizeProperty) ToastStack.Relayout();
        };
    }

    public string ArtifactId { get; }

    public void Dismiss()
    {
        if (!_closed) Close();
    }
}

/// <summary>The real notices: at most three windows stacked above the taskbar; a newer notice for the same artifact replaces the old.</summary>
public sealed class WindowToastHost : IToastHost
{
    const int MaxOpen = 3;
    readonly List<ToastWindow> _open = [];

    public void Show(ToastContent content, Action activate)
    {
        foreach (var same in _open.Where(t => t.ArtifactId == content.ArtifactId).ToList()) same.Dismiss();
        var toast = new ToastWindow(content, activate);
        _open.Add(toast);
        toast.Closed += (_, _) => _open.Remove(toast);
        toast.Show();
        DispatcherTimer.RunOnce(toast.Dismiss, TimeSpan.FromSeconds(8));
        while (_open.Count > MaxOpen) _open[0].Dismiss();
    }

    public void Dispose()
    {
        foreach (var toast in _open.ToList()) toast.Dismiss();
        _open.Clear();
    }
}

/// <summary>Keeps the notices stacked upwards from the bottom-right corner of the working area.</summary>
internal static class ToastStack
{
    static readonly List<ToastWindow> Open = [];

    public static void Add(ToastWindow window)
    {
        if (!Open.Contains(window)) Open.Add(window);
        Relayout();
    }

    public static void Remove(ToastWindow window)
    {
        Open.Remove(window);
        Relayout();
    }

    public static void Relayout()
    {
        if (Open.Count == 0) return;
        var screen = Open[0].Screens.Primary ?? Open[0].Screens.ScreenFromWindow(Open[0]);
        if (screen is null) return;
        var area = screen.WorkingArea;
        var scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
        var y = area.Bottom;
        for (var i = Open.Count - 1; i >= 0; i--)
        {
            var window = Open[i];
            var width = (int)Math.Ceiling(window.Width * scale);
            var height = (int)Math.Ceiling(window.ClientSize.Height * scale);
            if (height <= 0) continue;
            y -= height;
            window.Position = new PixelPoint(Math.Max(area.X, area.Right - width), Math.Max(area.Y, y));
            y += (int)Math.Round(4 * scale);
        }
    }
}
