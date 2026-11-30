using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>
/// Shows an artifact for an agent (MCP show_artifact): brings the window to the front, selects the artifact in the feed
/// (the feed scrolls to its card) and, when asked, scrolls its page to a place and outlines it for a moment.
/// </summary>
public sealed class WindowPresenter : IArtifactPresenter
{
    /// <summary>How long the page may take to load before the place is given up.</summary>
    internal static readonly TimeSpan PageWait = TimeSpan.FromSeconds(10);

    readonly Func<MainWindow> _window;
    readonly MainViewModel _model;
    readonly IArtifactViewer _viewer;
    readonly IUiDispatcher _ui;

    public WindowPresenter(Func<MainWindow> window, MainViewModel model, IArtifactViewer viewer, IUiDispatcher ui)
    {
        _window = window;
        _model = model;
        _viewer = viewer;
        _ui = ui;
    }

    public Task<ShowArtifactResult> ShowAsync(ShowArtifactRequest request, CancellationToken ct = default)
    {
        var done = new TaskCompletionSource<ShowArtifactResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(async () =>
        {
            try
            {
                done.TrySetResult(await ShowOnUiAsync(request, ct));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                AppLog.Error("An artifact could not be shown for an agent.", e);
                done.TrySetResult(new ShowArtifactResult(false, null, "The window could not show the artifact: " + e.Message));
            }
        });
        return done.Task;
    }

    async Task<ShowArtifactResult> ShowOnUiAsync(ShowArtifactRequest request, CancellationToken ct)
    {
        AppLog.Debug("An agent shows " + request.Id + (request.HasPlace ? " at " + (request.Selector ?? request.Text ?? request.Y?.ToString()) : ""));
        var window = _window();
        window.BringToFront();
        await _model.ShowArtifactAsync(request.Id);
        if (_model.Feed.Selected?.Id != request.Id)
            return new ShowArtifactResult(false, null, "The window is open, but the artifact could not be selected in the feed.");
        if (!request.HasPlace) return new ShowArtifactResult(true, null, "The window is in front with the artifact selected and shown.");

        bool? found;
        try
        {
            found = await _viewer.ShowPlaceAsync(request.Id, request.Selector, request.Text, request.Y).WaitAsync(PageWait, ct);
        }
        catch (TimeoutException)
        {
            found = null;
        }

        return new ShowArtifactResult(true, found, found switch
        {
            true => "The window is in front with the artifact shown and its page scrolled to the place (outlined for a moment).",
            false => "The window is in front with the artifact shown, but the place was not found on its page.",
            null => "The window is in front with the artifact shown; its page did not finish loading in time to scroll.",
        });
    }
}
