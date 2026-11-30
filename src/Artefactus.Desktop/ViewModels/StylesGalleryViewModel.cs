using System.Text.RegularExpressions;
using Artefactus.Core;

namespace Artefactus.Desktop;

/// <summary>A template shown from a string, with a base address so that its /_kit/ links reach the content server.</summary>
public sealed record TemplatePreview(string PackId, string TemplateName, string Html, Uri BaseUri);

/// <summary>A row of the gallery: a pack header or one of its templates.</summary>
public sealed record StyleGalleryItem(StylePack Pack, StyleTemplate? Template, bool IsMain)
{
    public bool IsHeader => Template is null;

    public string Label => Template is null ? Pack.Name : Template.Title;
}

/// <summary>
/// The styles gallery of the main window: the packs and their templates on the left, the chosen template in the web view,
/// and the switch that makes a pack the main style agents are told to use.
/// </summary>
public sealed partial class StylesGalleryViewModel : ObservableObject
{
    /// <summary>A syntactically valid artifact host that no artifact has; the content server serves /_kit/ on any artifact host.</summary>
    public const string PreviewHostId = "00000000000000000000000000";

    readonly IStyleRegistry _styles;
    readonly ISettingsStore _settings;
    IReadOnlyList<StyleGalleryItem> _items = [];
    StyleGalleryItem? _selected;
    TemplatePreview? _preview;
    string? _error;

    public StylesGalleryViewModel(IStyleRegistry styles, ISettingsStore settings)
    {
        _styles = styles;
        _settings = settings;
    }

    public IReadOnlyList<StyleGalleryItem> Items
    {
        get => _items;
        private set => Set(ref _items, value);
    }

    public StyleGalleryItem? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            BuildPreview();
            Raise(nameof(SelectedPack));
            Raise(nameof(SelectedIsMain));
        }
    }

    public StylePack? SelectedPack => _selected?.Pack;

    public bool SelectedIsMain => _selected is not null && SafeMainId() == _selected.Pack.Id;

    public string MainStyleId => SafeMainId() ?? "";

    public TemplatePreview? Preview
    {
        get => _preview;
        private set => Set(ref _preview, value);
    }

    public string? Error
    {
        get => _error;
        private set => Set(ref _error, value);
    }

    /// <summary>Reads the packs again; the main pack's first template is chosen when nothing was.</summary>
    public void Reload()
    {
        IReadOnlyList<StylePack> packs;
        try
        {
            packs = _styles.Packs;
            Error = null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            packs = [];
            Error = Strings.StylesUnavailable(e.Message);
            AppLog.Error("The style packs could not be read.", e);
        }

        var main = SafeMainId();
        var items = new List<StyleGalleryItem>();
        foreach (var pack in packs.OrderByDescending(p => p.Id == main).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            items.Add(new StyleGalleryItem(pack, null, pack.Id == main));
            foreach (var template in pack.Templates) items.Add(new StyleGalleryItem(pack, template, pack.Id == main));
        }

        var keep = _selected;
        Items = items;
        _selected = null;
        Selected = items.FirstOrDefault(i => keep is not null && i.Pack.Id == keep.Pack.Id && i.Template?.Name == keep.Template?.Name)
                   ?? items.FirstOrDefault(i => i.Template is not null && i.Pack.Id == main)
                   ?? items.FirstOrDefault(i => i.Template is not null);
        Raise(nameof(MainStyleId));
    }

    /// <summary>Makes the selected pack the main style: what get_style_guide gives agents from now on.</summary>
    public void MakeMain()
    {
        if (_selected is null) return;
        try
        {
            _styles.SetMainStyle(_selected.Pack.Id);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Error = Strings.ActionFailed(e.Message);
            AppLog.Error("The main style could not be changed.", e);
            return;
        }

        Reload();
    }

    string? SafeMainId()
    {
        try
        {
            return _styles.MainStyleId;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return _settings.Current.MainStyle;
        }
    }

    void BuildPreview()
    {
        if (_selected?.Template is not { } template)
        {
            Preview = null;
            return;
        }

        string? html;
        try
        {
            html = _styles.ReadTemplate(_selected.Pack.Id, template.Name);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            html = null;
            AppLog.Error("A style template could not be read.", e);
        }

        if (html is null)
        {
            Preview = null;
            return;
        }

        var baseUri = new Uri($"http://{PreviewHostId}.localhost:{_settings.Current.ContentPort}/");
        Preview = new TemplatePreview(_selected.Pack.Id, template.Name, WithBase(html, baseUri), baseUri);
    }

    /// <summary>Puts a &lt;base&gt; first in the head, so root-relative links such as /_kit/... resolve on the content server.</summary>
    internal static string WithBase(string html, Uri baseUri)
    {
        var tag = "<base href=\"" + baseUri.AbsoluteUri + "\">";
        var head = HeadTag().Match(html);
        if (head.Success) return html.Insert(head.Index + head.Length, tag);
        var htmlTag = HtmlTag().Match(html);
        if (htmlTag.Success) return html.Insert(htmlTag.Index + htmlTag.Length, "<head>" + tag + "</head>");
        return tag + html;
    }

    [GeneratedRegex("<head(\\s[^>]*)?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeadTag();

    [GeneratedRegex("<html(\\s[^>]*)?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTag();
}
