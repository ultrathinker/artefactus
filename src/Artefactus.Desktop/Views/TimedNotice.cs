using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Artefactus.Desktop;

/// <summary>
/// A line of text in a panel (the result of an action, an import, a problem) that can be selected and copied with the
/// mouse, with a small round close button right after it whose rim fills in <see cref="Seconds"/>: then the line
/// closes by itself and the panel is back to its height.
/// </summary>
internal sealed class TimedNotice : Grid
{
    /// <summary>How long a line stays before it closes by itself.</summary>
    public const double Seconds = 7;

    const double Gap = 10;

    readonly SelectableTextBlock _text;
    readonly CountdownClose _close;

    public TimedNotice(string name, string brushKey)
    {
        Name = name;
        ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*");
        IsVisible = false;
        _text = new SelectableTextBlock
        {
            Name = name + "Text",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            SelectionBrush = new SolidColorBrush(Color.Parse("#7A5E9A76")),
        };
        _text.Res(TextBlock.ForegroundProperty, brushKey);
        _close = new CountdownClose { Name = name + "Close", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Gap, 0, 0, 0) };
        ToolTip.SetTip(_close, Strings.CloseNoticeTooltip);
        _close.Closed += (_, _) => Closed?.Invoke(this, EventArgs.Empty);
        Children.Add(_text);
        SetColumn(_close, 1);
        Children.Add(_close);
    }

    /// <summary>The owner closed the line, or its time ran out: the caller clears what it shows.</summary>
    public event EventHandler? Closed;

    public string? Text => _text.Text;

    public CountdownClose CloseButton => _close;

    /// <summary>Shows <paramref name="text"/> (a new text starts the countdown again); null or empty hides the line.</summary>
    public void Show(string? text)
    {
        if (text == _text.Text) return;
        _text.Text = text;
        IsVisible = !string.IsNullOrEmpty(text);
        if (IsVisible) _close.Start(TimeSpan.FromSeconds(Seconds));
        else _close.Stop();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // The text wraps before the close button would leave the panel; the button stays right after the text.
        _text.MaxWidth = double.IsFinite(availableSize.Width) ? Math.Max(0, availableSize.Width - CountdownClose.Size - Gap) : double.PositiveInfinity;
        return base.MeasureOverride(availableSize);
    }
}
