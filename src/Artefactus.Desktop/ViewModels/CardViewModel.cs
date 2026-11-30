using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>One card of the feed: the summary of an artifact as the list draws it.</summary>
public sealed class CardViewModel : ObservableObject
{
    readonly IClock _clock;
    ArtifactSummary _summary;
    string _metaLine = "";
    string? _thumbnailPath;
    bool _thumbnailFailed;

    public CardViewModel(ArtifactSummary summary, IClock clock)
    {
        _summary = summary;
        _clock = clock;
        Placeholder = PlaceholderArt.For(summary.Project, summary.Title);
        _metaLine = BuildMetaLine();
    }

    public string Id => _summary.Id;

    public ArtifactSummary Summary => _summary;

    public string Title => string.IsNullOrWhiteSpace(_summary.Title) ? Strings.Untitled : _summary.Title;

    public string MetaLine => _metaLine;

    /// <summary>
    /// The big word on the card: the one its author gave (<see cref="ArtifactSummary.Headline"/>); an artifact without one
    /// (dropped by the owner, made before headlines) gets one or two words taken from the title (see <see cref="CardText"/>).
    /// </summary>
    public string Headline => string.IsNullOrWhiteSpace(_summary.Headline) ? CardText.Headline(Title) : _summary.Headline.Trim();

    /// <summary>
    /// The short text under the big word: the description the author gave, or else what the title says beyond the big word.
    /// </summary>
    public string Blurb => CardText.Blurb(Title, _summary.Description, _summary.Headline);

    /// <summary>Not looked at since its last publication.</summary>
    public bool IsUnread => !_summary.Seen;

    public bool IsDraft => _summary.State == ArtifactState.Draft;

    /// <summary>Its working folder is packed away; opening it unpacks the last version.</summary>
    public bool IsArchived => !_summary.Hot;

    public int Version => _summary.CurrentVersion;

    /// <summary>"v3" for an artifact with more than one version, otherwise null.</summary>
    public string? VersionBadge => _summary.CurrentVersion > 1 ? "v" + _summary.CurrentVersion : null;

    /// <summary>The time the feed sorts by: the last publication, or the creation of a draft.</summary>
    public DateTimeOffset SortTime => _summary.PublishedAt ?? _summary.CreatedAt;

    public PlaceholderArt Placeholder { get; private set; }

    /// <summary>The PNG of the current version once it exists; null shows the placeholder.</summary>
    public string? ThumbnailPath
    {
        get => _thumbnailPath;
        set => Set(ref _thumbnailPath, value);
    }

    /// <summary>The thumbnail could not be made (no Edge, a blank page, a timeout): the placeholder stays.</summary>
    public bool ThumbnailFailed
    {
        get => _thumbnailFailed;
        set => Set(ref _thumbnailFailed, value);
    }

    /// <summary>Raised by the card view when it is realized, so thumbnails are made for visible cards first.</summary>
    public event EventHandler? ThumbnailWanted;

    public void RequestThumbnail()
    {
        if (_thumbnailPath is null && !_thumbnailFailed && !IsDraft) ThumbnailWanted?.Invoke(this, EventArgs.Empty);
    }

    public void Update(ArtifactSummary summary)
    {
        var versionChanged = summary.CurrentVersion != _summary.CurrentVersion;
        _summary = summary;
        Placeholder = PlaceholderArt.For(summary.Project, summary.Title);
        if (versionChanged)
        {
            ThumbnailPath = null;
            ThumbnailFailed = false;
        }

        Raise(nameof(Summary));
        Raise(nameof(Title));
        Raise(nameof(Headline));
        Raise(nameof(Blurb));
        Raise(nameof(IsUnread));
        Raise(nameof(IsDraft));
        Raise(nameof(IsArchived));
        Raise(nameof(Version));
        Raise(nameof(VersionBadge));
        Raise(nameof(Placeholder));
        RefreshTime();
    }

    public void MarkSeenLocally()
    {
        if (_summary.Seen) return;
        _summary = _summary with { Seen = true, OpenedAt = _clock.UtcNow };
        Raise(nameof(Summary));
        Raise(nameof(IsUnread));
    }

    public void RefreshTime()
    {
        var line = BuildMetaLine();
        if (line == _metaLine) return;
        _metaLine = line;
        Raise(nameof(MetaLine));
    }

    string BuildMetaLine()
    {
        var parts = new List<string>(3) { RelativeTime.Format(_clock.UtcNow, SortTime) };
        if (!string.IsNullOrWhiteSpace(_summary.Author)) parts.Add(_summary.Author!);
        if (!string.IsNullOrWhiteSpace(_summary.Project)) parts.Add(_summary.Project!);
        return string.Join(" · ", parts);
    }
}

/// <summary>The big word and the short text of a card, made from the title and the description of an artifact.</summary>
public static class CardText
{
    static readonly string[] Separators = [":", " — ", " – ", " - ", " | ", " / "];

    /// <summary>
    /// The part of the title before the first separator (a colon or a dash) when it has one or two words, otherwise the first
    /// word: "Logo: blue title bars" gives "Logo", "Release readiness" stays, "Latency per jack" gives "Latency".
    /// </summary>
    public static string Headline(string title)
    {
        var head = Head(title, out _).Trim();
        var words = head.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = words.Length switch
        {
            0 => title.Trim(),
            <= 2 => string.Join(' ', words),
            _ => words[0],
        };
        return result.Trim('«', '»', '"', '\'', ',', '.', ';', '!', '?', '(', ')');
    }

    /// <summary>
    /// The description when there is one; otherwise the title when the big word does not already say all of it. With a big
    /// word given by the author (<paramref name="given"/>) that is the whole title, unless the two are the same.
    /// </summary>
    public static string Blurb(string title, string? description, string? given = null)
    {
        if (!string.IsNullOrWhiteSpace(description)) return description.Trim();
        var trimmed = title.Trim();
        if (!string.IsNullOrWhiteSpace(given))
            return string.Equals(given.Trim(), trimmed, StringComparison.CurrentCultureIgnoreCase) ? "" : trimmed;
        var headline = Headline(title);
        if (string.Equals(headline, trimmed, StringComparison.Ordinal)) return "";
        Head(trimmed, out var rest);
        return rest is { Length: > 0 } && trimmed.StartsWith(headline, StringComparison.Ordinal) && Head(trimmed, out _).Trim() == headline
            ? Capitalize(rest)
            : trimmed;
    }

    static string Head(string title, out string rest)
    {
        var cut = -1;
        var length = 0;
        foreach (var separator in Separators)
        {
            var at = title.IndexOf(separator, StringComparison.Ordinal);
            if (at > 0 && (cut < 0 || at < cut))
            {
                cut = at;
                length = separator.Length;
            }
        }

        if (cut < 0)
        {
            rest = "";
            return title;
        }

        rest = title[(cut + length)..].Trim();
        return title[..cut];
    }

    static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], System.Globalization.CultureInfo.CurrentCulture) + text[1..];
}
