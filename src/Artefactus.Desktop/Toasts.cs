using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>What one notice says: "New artefact" (or "New version v3"), the author and the title.</summary>
public sealed record ToastContent(string ArtifactId, string Heading, string Title, string? Author);

/// <summary>When a publication deserves a notice.</summary>
public static class ToastPolicy
{
    /// <summary>
    /// A notice for a publication, or null: notices are on in the settings and not paused from the tray, the artifact is
    /// published by an agent (imports and drops are the owner's own doing) and not in the trash, and the owner is not already
    /// looking at the window.
    /// </summary>
    public static ToastContent? Decide(ArtifactChange change, ArtifactSummary? summary, ArtefactusSettings settings, bool paused,
        bool windowActive)
    {
        if (change.Kind != ArtifactChangeKind.Published || change.Id is null) return null;
        if (!settings.Notifications || paused || windowActive) return null;
        if (summary is null || summary.DeletedAt is not null || summary.State != ArtifactState.Published) return null;
        if (summary.Source != ArtifactSource.Mcp) return null;
        var heading = summary.CurrentVersion <= 1 ? Strings.ToastNew : Strings.ToastUpdated(summary.CurrentVersion);
        var title = string.IsNullOrWhiteSpace(summary.Title) ? Strings.Untitled : summary.Title;
        return new ToastContent(summary.Id, heading, title, string.IsNullOrWhiteSpace(summary.Author) ? null : summary.Author);
    }
}

/// <summary>Draws notices; the real host opens small windows in the corner, a test records them.</summary>
public interface IToastHost : IDisposable
{
    void Show(ToastContent content, Action activate);
}

/// <summary>Turns publications of the store into notices; a click on one brings the window to that artifact.</summary>
public sealed class ToastPresenter : IDisposable
{
    readonly IArtifactStore _store;
    readonly ISettingsStore _settings;
    readonly IToastHost _host;
    readonly IUiDispatcher _ui;
    readonly Func<bool> _windowActive;
    readonly Func<bool> _paused;
    readonly Action<string> _activate;
    bool _disposed;

    public ToastPresenter(IArtifactStore store, ISettingsStore settings, IToastHost host, IUiDispatcher ui, Func<bool> windowActive,
        Func<bool> paused, Action<string> activate)
    {
        _store = store;
        _settings = settings;
        _host = host;
        _ui = ui;
        _windowActive = windowActive;
        _paused = paused;
        _activate = activate;
        _store.Changed += OnChanged;
    }

    /// <summary>The last offer; tests await it.</summary>
    public Task LastOffer { get; private set; } = Task.CompletedTask;

    void OnChanged(object? sender, ArtifactChange change)
    {
        if (_disposed || change.Kind != ArtifactChangeKind.Published || change.Id is null) return;
        if (!_settings.Current.Notifications || _paused()) return;
        LastOffer = OfferAsync(change);
    }

    async Task OfferAsync(ArtifactChange change)
    {
        ArtifactSummary? summary;
        try
        {
            summary = (await _store.GetAsync(change.Id!).ConfigureAwait(false))?.Summary;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Error("A notice could not read its artifact.", e);
            return;
        }

        _ui.Post(() =>
        {
            if (_disposed) return;
            var content = ToastPolicy.Decide(change, summary, _settings.Current, _paused(), _windowActive());
            if (content is not null) _host.Show(content, () => _activate(content.ArtifactId));
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _store.Changed -= OnChanged;
        _host.Dispose();
    }
}
