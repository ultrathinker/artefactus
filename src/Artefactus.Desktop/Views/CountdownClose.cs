using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace Artefactus.Desktop;

/// <summary>
/// A small round close button whose rim fills clockwise from twelve o'clock while a notice is shown; when the rim is
/// full the notice closes by itself. A click closes it at once. Drawn for the slate header panels.
/// </summary>
internal sealed class CountdownClose : Control
{
    public const double Size = 18;

    static readonly IPen Track = new Pen(new SolidColorBrush(Color.Parse("#4DA29E96")), 1.5);
    static readonly IPen Rim = new Pen(new SolidColorBrush(Color.Parse("#FF8CC4A2")), 1.5, lineCap: PenLineCap.Round);
    static readonly IPen Cross = new Pen(new SolidColorBrush(Color.Parse("#FFCBC7BF")), 1.3, lineCap: PenLineCap.Round);
    static readonly IBrush HoverFill = new SolidColorBrush(Color.Parse("#24FFFFFF"));

    readonly Stopwatch _clock = new();
    DispatcherTimer? _timer;
    TimeSpan _duration;
    bool _hover;

    public CountdownClose()
    {
        Width = Size;
        Height = Size;
        Cursor = new Cursor(StandardCursorType.Hand);
        PointerEntered += (_, _) =>
        {
            _hover = true;
            InvalidateVisual();
        };
        PointerExited += (_, _) =>
        {
            _hover = false;
            InvalidateVisual();
        };
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            Finish();
        };
        DetachedFromVisualTree += (_, _) => Stop();
    }

    /// <summary>How much of the rim is filled, 0 to 1.</summary>
    public double Progress { get; private set; }

    /// <summary>The countdown ran out or the button was clicked.</summary>
    public event EventHandler? Closed;

    /// <summary>Starts the countdown again from twelve o'clock.</summary>
    public void Start(TimeSpan duration)
    {
        _duration = duration;
        Progress = 0;
        _clock.Restart();
        // About thirty frames a second, only while a notice is shown.
        _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Tick());
        _timer.Start();
        InvalidateVisual();
    }

    public void Stop()
    {
        _timer?.Stop();
        _clock.Reset();
    }

    internal void Tick()
    {
        Progress = _duration <= TimeSpan.Zero ? 1 : Math.Min(1, _clock.Elapsed / _duration);
        InvalidateVisual();
        if (Progress >= 1) Finish();
    }

    void Finish()
    {
        Stop();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public override void Render(DrawingContext context)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = Math.Min(Bounds.Width, Bounds.Height) / 2 - 1;
        if (_hover) context.DrawEllipse(HoverFill, null, center, radius, radius);
        context.DrawEllipse(null, Track, center, radius, radius);

        if (Progress > 0.001)
        {
            if (Progress >= 0.999)
            {
                context.DrawEllipse(null, Rim, center, radius, radius);
            }
            else
            {
                // From twelve o'clock, clockwise.
                var end = -Math.PI / 2 + Progress * 2 * Math.PI;
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(new Point(center.X, center.Y - radius), false);
                    g.ArcTo(new Point(center.X + radius * Math.Cos(end), center.Y + radius * Math.Sin(end)), new Size(radius, radius), 0,
                        Progress > 0.5, SweepDirection.Clockwise);
                    g.EndFigure(false);
                }

                context.DrawGeometry(null, Rim, geometry);
            }
        }

        var arm = radius * 0.38;
        context.DrawLine(Cross, new Point(center.X - arm, center.Y - arm), new Point(center.X + arm, center.Y + arm));
        context.DrawLine(Cross, new Point(center.X + arm, center.Y - arm), new Point(center.X - arm, center.Y + arm));
    }
}
