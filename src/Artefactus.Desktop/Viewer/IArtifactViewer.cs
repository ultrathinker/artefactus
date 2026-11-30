using Avalonia.Controls;

namespace Artefactus.Desktop;

/// <summary>A key pressed inside the page that belongs to the window instead.</summary>
public enum ViewerCommand
{
    /// <summary>Ctrl+F: the search box of the feed.</summary>
    Search,

    /// <summary>F6: the keyboard goes back to the feed.</summary>
    FocusFeed,

    /// <summary>Alt+Up: the newer artifact.</summary>
    Previous,

    /// <summary>Alt+Down: the older artifact.</summary>
    Next,

    /// <summary>F11: the page on the whole screen, and back.</summary>
    FullScreen,
}

/// <summary>
/// The area that shows a page. The application uses a WebView2 web view; tests use a plain control, because a native web
/// view cannot render in a headless test.
/// </summary>
public interface IArtifactViewer
{
    Control View { get; }

    /// <summary>False when the web engine is missing; the window then explains it and offers the browser.</summary>
    bool IsAvailable { get; }

    /// <summary>Shows an address. Navigations the policy does not allow are stopped and reported by <see cref="NavigationBlocked"/>.</summary>
    void Navigate(Uri url, NavigationPolicy policy);

    /// <summary>Shows a document from a string (a style template).</summary>
    void ShowHtml(string html, Uri baseUri, NavigationPolicy policy);

    void Reload();

    /// <summary>Shows an empty page.</summary>
    void Clear();

    /// <summary>How far the shown page is scrolled down, in CSS pixels; null when it cannot be read.</summary>
    Task<double?> ReadScrollAsync() => Task.FromResult<double?>(null);

    /// <summary>Scrolls the page of artifact <paramref name="artifactId"/> to <paramref name="offset"/> once it has loaded.</summary>
    void ScrollWhenLoaded(string artifactId, double offset)
    {
    }

    /// <summary>
    /// Scrolls the page of artifact <paramref name="artifactId"/> (now, or once it has loaded) to an element (selector or
    /// element id), the first occurrence of a text, or an offset, and outlines the element for a moment. True when the
    /// place was found, false when not, null when the page cannot be reached.
    /// </summary>
    Task<bool?> ShowPlaceAsync(string artifactId, string? selector, string? text, int? y) => Task.FromResult<bool?>(null);

    /// <summary>
    /// The page fills the whole screen (true): its corners are square and nothing of the window shows around it; false
    /// brings the rounded corners back.
    /// </summary>
    void SetFullPage(bool full)
    {
    }

    /// <summary>Gives the keyboard to the page, as a click into it would.</summary>
    void FocusPage()
    {
    }

    /// <summary>
    /// The window took the keyboard on purpose (a press on its own content, a shortcut): the page does not get it back
    /// by itself when the owner returns to the window.
    /// </summary>
    void KeyboardTaken()
    {
    }

    /// <summary>The page tried to go somewhere else or open a window.</summary>
    event EventHandler<Uri>? NavigationBlocked;

    /// <summary>A window shortcut was pressed while the page had the keyboard.</summary>
    event EventHandler<ViewerCommand>? CommandRequested;
}
