namespace Artefactus.Desktop.Tests;

/// <summary>
/// Who has the keyboard, the window or the page, and when the page gets it back: the rules of PageKeyboardState, fed with
/// the window messages Windows sends in each case.
/// </summary>
public class PageKeyboardTests
{
    const uint WmSize = 0x0005;
    const uint WmActivate = 0x0006;
    const uint WmSetFocus = 0x0007;
    const uint WmKillFocus = 0x0008;
    const nint Page = 0x1234;
    const nint Inactive = 0;
    const nint Active = 1;
    const nint ClickActive = 2;
    const nint ActiveWhileMinimized = 1 | (1 << 16);
    const nint SizeRestored = 0;
    const nint SizeMinimized = 1;
    const nint SizeMaximized = 2;

    static bool Send(PageKeyboardState state, uint message, nint wParam, bool focusInPage = false) =>
        state.OnWindowMessage(message, wParam, window => window == Page, () => focusInPage);

    /// <summary>The window is in front and the owner clicked into the page (a game takes the keys).</summary>
    static PageKeyboardState Playing()
    {
        var state = new PageKeyboardState();
        Assert.False(Send(state, WmActivate, Active));
        Assert.False(Send(state, WmSetFocus, 0));
        Assert.False(Send(state, WmKillFocus, Page));
        Assert.True(state.PageHasKeyboard);
        return state;
    }

    [Fact]
    public void Leaving_for_another_program_and_coming_back_gives_the_keyboard_back_to_the_page()
    {
        var state = Playing();
        Assert.False(Send(state, WmActivate, Inactive));
        Assert.True(state.Owed);

        // Back by Alt+Tab or the taskbar: Windows first gives the keyboard to the window, then the page gets it.
        Assert.True(Send(state, WmActivate, Active));
        Assert.False(Send(state, WmSetFocus, 0));
        Assert.True(state.CanGive);
        state.Gave(accepted: true);
        Assert.False(state.Owed);
        Assert.True(state.PageHasKeyboard);
    }

    [Fact]
    public void A_minimized_window_does_not_give_the_keyboard_until_it_is_restored()
    {
        var state = Playing();
        Assert.False(Send(state, WmActivate, Inactive));
        Assert.False(Send(state, WmSize, SizeMinimized));

        // Restoring: the activation comes while the window is still minimized - the browser refuses the keyboard then
        // (this is where the program ended before). Nothing is given yet.
        Assert.False(Send(state, WmActivate, ActiveWhileMinimized));
        Assert.True(state.Owed);
        Assert.False(state.CanGive);

        // Then the window gets its size back: now.
        Assert.True(Send(state, WmSize, SizeMaximized));
        state.Gave(accepted: true);
        Assert.False(state.Owed);
    }

    [Fact]
    public void A_refused_keyboard_stays_owed_for_the_next_chance()
    {
        var state = Playing();
        Send(state, WmActivate, Inactive);
        Assert.True(Send(state, WmActivate, Active));
        state.Gave(accepted: false);
        Assert.True(state.Owed);
        Assert.True(Send(state, WmSize, SizeRestored));
    }

    [Fact]
    public void Coming_back_by_a_click_on_the_windows_content_puts_the_keyboard_where_the_click_is()
    {
        var state = Playing();
        Send(state, WmActivate, Inactive);
        // The activation comes first and asks for the hand-over; the click itself comes next and takes it back before
        // the hand-over happens.
        Assert.True(Send(state, WmActivate, ClickActive));
        state.Forget();
        Assert.False(state.Owed);
        Assert.False(state.CanGive);
    }

    [Fact]
    public void Coming_back_by_a_click_on_the_title_bar_gives_the_keyboard_back_to_the_page()
    {
        var state = Playing();
        Send(state, WmActivate, Inactive);
        // The title bar is the frame: nothing forgets the debt.
        Assert.True(Send(state, WmActivate, ClickActive));
        Assert.True(state.CanGive);
    }

    [Fact]
    public void Nothing_is_owed_when_the_window_itself_had_the_keyboard()
    {
        var state = new PageKeyboardState();
        Send(state, WmActivate, Active);
        Send(state, WmSetFocus, 0);
        // The keyboard goes to another program, not into the page.
        Send(state, WmKillFocus, 0x9999);
        Assert.False(Send(state, WmActivate, Inactive));
        Assert.False(state.Owed);
        Assert.False(Send(state, WmActivate, Active));
    }

    [Fact]
    public void Clicking_the_feed_takes_the_keyboard_back_from_the_page()
    {
        var state = Playing();
        Send(state, WmSetFocus, 0);
        Assert.False(state.PageHasKeyboard);
        Send(state, WmActivate, Inactive);
        Assert.False(state.Owed);
    }

    [Fact]
    public void The_focus_itself_is_asked_when_the_message_did_not_say_who_got_the_keyboard()
    {
        var state = new PageKeyboardState();
        Send(state, WmActivate, Active);
        Send(state, WmSetFocus, 0);
        Send(state, WmKillFocus, 0);
        Assert.False(state.PageHasKeyboard);
        Assert.False(Send(state, WmActivate, Inactive, focusInPage: true));
        Assert.True(state.Owed);
    }

    [Fact]
    public void A_reset_forgets_everything()
    {
        var state = Playing();
        Send(state, WmActivate, Inactive);
        state.Reset();
        Assert.False(state.Owed);
        Assert.False(state.PageHasKeyboard);
        Assert.False(Send(state, WmActivate, Active));
    }
}
