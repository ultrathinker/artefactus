using Avalonia;
using Avalonia.Controls;

namespace Artefactus.Desktop;

/// <summary>Gives its child the full width it is offered and a height of width / <see cref="Ratio"/> (16:10 by default).</summary>
public sealed class AspectBox : Decorator
{
    public double Ratio { get; set; } = 1.6;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 320 : availableSize.Width;
        var size = new Size(width, Math.Round(width / Ratio));
        Child?.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = new Size(finalSize.Width, Math.Round(finalSize.Width / Ratio));
        Child?.Arrange(new Rect(size));
        return size;
    }
}
