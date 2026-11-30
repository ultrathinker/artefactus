using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Artefactus.Desktop;

/// <summary>
/// The shadows the feed cards cast on the wall, drawn as one layer under the whole list. A card that drew its own soft
/// shadow would smear it over the faces of its neighbours, and the list would cut it off at its right edge; here every
/// shadow lies under every card and runs on to the right, under the splitter and the page.
/// </summary>
public sealed class FeedShadowLayer : Control
{
    /// <summary>The layer that draws the shadows for the cards of a list; set on the list.</summary>
    public static readonly AttachedProperty<FeedShadowLayer?> LayerProperty =
        AvaloniaProperty.RegisterAttached<FeedShadowLayer, ListBox, FeedShadowLayer?>("Layer");

    /// <summary>How far past the right edge of the list the shadows may run.</summary>
    internal const double Overhang = 260;

    readonly HashSet<CardView> _cards = [];

    public FeedShadowLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = false;
    }

    /// <summary>The list with its shadow layer under it, as one control.</summary>
    public static Panel Host(ListBox list, params Control[] above)
    {
        var layer = new FeedShadowLayer();
        list.SetValue(LayerProperty, layer);
        var panel = new Panel { Children = { layer, list } };
        panel.Children.AddRange(above);
        return panel;
    }

    internal static FeedShadowLayer? For(ListBox? list) => list?.GetValue(LayerProperty);

    internal void Add(CardView card)
    {
        if (_cards.Add(card)) InvalidateVisual();
    }

    internal void Remove(CardView card)
    {
        if (_cards.Remove(card)) InvalidateVisual();
    }

    internal int Count => _cards.Count;

    public override void Render(DrawingContext context)
    {
        if (_cards.Count == 0 || Bounds.Width < 1 || Bounds.Height < 1) return;
        // Cut where the list cuts its cards at the top and the bottom; free to the right.
        using (context.PushClip(new Rect(-40, 0, Bounds.Width + 40 + Overhang, Bounds.Height)))
        {
            foreach (var card in _cards)
            {
                if (card.TileRect(this) is not { } tile) continue;
                if (tile.Bottom < -200 || tile.Top > Bounds.Height + 200) continue;
                context.DrawRectangle(null, null, new RoundedRect(tile, CardView.FaceRadius), new BoxShadows(card.CastShadow));
            }
        }
    }
}
