using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Artefactus.Desktop;

/// <summary>
/// A small modal question with a cancel and a confirm button, and a tick box between the question and the buttons when
/// the question has an option. It is a window of its own, so it shows over the web view.
/// </summary>
public sealed class ConfirmWindow : Window
{
    readonly CheckBox? _option;

    public ConfirmWindow(string title, string message, string confirmLabel, string? option = null)
    {
        Title = title;
        Name = "ConfirmWindow";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Res(BackgroundProperty, "WindowBg");

        var heading = Ui.Text(title, 15, "TextMain", FontWeight.SemiBold);
        var text = Ui.Wrap(message, 13, "TextDim");
        var cancel = Ui.TextButton(Strings.Cancel, () => Close(false), name: "CancelButton");
        var confirm = Ui.TextButton(confirmLabel, () => Close(true), "accent", "ConfirmButton");
        cancel.IsCancel = true;
        confirm.IsDefault = true;
        var buttons = Ui.Row(8, cancel, confirm);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(0, 8, 0, 0);
        var content = new StackPanel { Spacing = 10, Margin = new Thickness(20, 18, 20, 16), Children = { heading, text } };
        if (option is not null)
        {
            _option = new CheckBox { Name = "ConfirmOption", Content = Ui.Wrap(option, 13, "TextMain"), Margin = new Thickness(0, 2, 0, 0) };
            content.Children.Add(_option);
        }

        content.Children.Add(buttons);
        Content = content;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close(false);
        };
        TitleBar.Slate(this);
        Opened += (_, _) => confirm.Focus();
    }

    /// <summary>The tick box under the question is ticked; false for a question without one.</summary>
    public bool OptionChecked => _option?.IsChecked == true;
}

/// <summary>Asks with a <see cref="ConfirmWindow"/> owned by the window in front.</summary>
public sealed class WindowConfirmer : IConfirmer
{
    readonly Func<Window?> _owner;

    public WindowConfirmer(Func<Window?> owner) => _owner = owner;

    public async Task<bool> ConfirmAsync(string title, string message, string confirmLabel)
    {
        var owner = _owner();
        // A question needs a window to belong to; without a visible one the answer is no.
        if (owner is null || !owner.IsVisible) return false;
        var dialog = new ConfirmWindow(title, message, confirmLabel);
        return await dialog.ShowDialog<bool>(owner);
    }

    public async Task<ConfirmAnswer> ConfirmAsync(string title, string message, string confirmLabel, string option)
    {
        var owner = _owner();
        if (owner is null || !owner.IsVisible) return default;
        var dialog = new ConfirmWindow(title, message, confirmLabel, option);
        var confirmed = await dialog.ShowDialog<bool>(owner);
        return new ConfirmAnswer(confirmed, confirmed && dialog.OptionChecked);
    }
}
