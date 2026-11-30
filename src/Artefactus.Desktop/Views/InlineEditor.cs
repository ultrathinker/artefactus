using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace Artefactus.Desktop;

/// <summary>
/// A small text field that replaces a label or a chip while it is edited: Enter or leaving the field saves, Esc cancels.
/// Suggestions (existing projects, categories, tags) drop down in a popup window of their own, so they show over the web view.
/// </summary>
public sealed class InlineEditor : AutoCompleteBox
{
    readonly Action<string> _commit;
    readonly Action _close;
    bool _done;

    public InlineEditor(string initial, IEnumerable<string> suggestions, Action<string> commit, Action close, double minWidth = 140)
    {
        _commit = commit;
        _close = close;
        Text = initial;
        ItemsSource = suggestions.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        FilterMode = AutoCompleteFilterMode.ContainsOrdinal;
        MinimumPrefixLength = 0;
        MinWidth = minWidth;
        MaxWidth = 420;
        VerticalAlignment = VerticalAlignment.Center;
        Classes.Add("inline");
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        // Focus moving into the suggestion list is not leaving the field.
        LostFocus += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!IsKeyboardFocusWithin && !IsDropDownOpen) Finish(save: true);
        });
        AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Focus();
            if (this.FindDescendantOfType<TextBox>() is { } box) box.SelectAll();
        });
    }

    protected override Type StyleKeyOverride => typeof(AutoCompleteBox);

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !IsDropDownOpen)
        {
            e.Handled = true;
            Finish(save: true);
        }
        else if (e.Key == Key.Escape && !IsDropDownOpen)
        {
            e.Handled = true;
            Finish(save: false);
        }
    }

    void Finish(bool save)
    {
        if (_done) return;
        _done = true;
        if (save) _commit(Text ?? "");
        _close();
    }
}
