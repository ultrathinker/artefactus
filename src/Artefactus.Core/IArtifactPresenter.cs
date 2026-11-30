namespace Artefactus.Core;

/// <summary>
/// What an agent asks the desktop window to show: one artifact, and optionally a place on its page — an element (CSS
/// selector or element id), the first occurrence of a text, or a scroll offset in CSS pixels.
/// </summary>
public sealed record ShowArtifactRequest(string Id, string? Selector = null, string? Text = null, int? Y = null)
{
    public bool HasPlace => !string.IsNullOrWhiteSpace(Selector) || !string.IsNullOrWhiteSpace(Text) || Y is not null;
}

/// <summary>
/// How it went: whether the window shows the artifact, whether the place was found on its page (null when no place was
/// asked for or the page did not load in time) and a sentence for the agent.
/// </summary>
public sealed record ShowArtifactResult(bool Shown, bool? PlaceFound, string Message);

/// <summary>The desktop window, as the MCP server sees it: brings it forward on one artifact.</summary>
public interface IArtifactPresenter
{
    Task<ShowArtifactResult> ShowAsync(ShowArtifactRequest request, CancellationToken ct = default);
}
