namespace Artefactus.Server;

/// <summary>Every text an agent reads from the MCP server: instructions, tool and field descriptions, common style rules.</summary>
internal static class McpText
{
    public const string ServerName = "artefactus";

    public const string Instructions = """
        Artefactus is the owner's local gallery of HTML artifacts (reports, dashboards, explainers) shown in a desktop window.
        Publish here when the user asks to publish, show or save a page "in Artefactus" (or "publish it for me").
        1. Call get_style_guide first and follow its rules and the main style; get_template returns complete examples.
        2. Call list_facets and reuse existing project, category and tag names.
        3. create_artifact with title, headline and description: the headline (1-2 words, the subject) and the description
           (2-3 short sentences) are what the owner reads on the artifact's card, so both are required and have limits.
           On this machine: write index.html and its assets into the returned path, then call publish_artifact.
           Over the network: pass html or files and the artifact is published at once.
        4. Fix the warnings you get back and publish again. Later changes: edit_artifact + publish_artifact, or update_artifact.
        5. To show the owner what you made, call show_artifact: the window comes to the front on the artifact, and can
           scroll its page to the part you changed (selector or text).
        Build one self-contained index.html (or a folder with relative links) with a <title>; no file:// links or absolute paths.
        """;

    public const string GeneralRules = """
        - One self-contained index.html, or a folder whose files link each other with relative paths.
        - Give the page a <title> and a <meta name="description">.
        - No file:// links and no absolute paths (C:\..., /home/...): copy images and data into the artifact.
        - External scripts only from cdnjs.cloudflare.com, cdn.jsdelivr.net or unpkg.com, or the style kit under /_kit/ (works offline).
        - Support a dark theme (prefers-color-scheme) when you can.
        - Keep the data inside the artifact (inline or a JSON file next to the page); no calls to private servers.
        - The card of the artifact shows two texts you give: headline - the subject in 1-2 words, 2-16 characters in all
          ('Payments', not 'How'); description - 2 or 3 short sentences, 90-160 characters in all, saying what is inside.
          Longer ones would be cut on the card, so they are refused. Write both in the language of the page.
        - Limits: 50 MB and 2000 files per artifact; title up to 200 characters.
        """;

    public const string GetStyleGuideDescription =
        "Read this before making an artifact. Returns the owner's main style (or the one named): the rules every artifact follows, " +
        "the style guide (Markdown), its templates (fetch one with get_template), the /_kit/ files you may link, and the other styles.";

    public const string GetTemplateDescription =
        "Returns the complete HTML of one template of a style, ready to copy and adapt. Template names come from get_style_guide.";

    public const string CreateArtifactDescription =
        "Creates an artifact in the owner's Artefactus gallery. Without html/files it is a draft: on this machine the result has `path`; " +
        "write index.html (and assets) there, then call publish_artifact. With html or files it is published at once (the way to go " +
        "over the network). title is the full name; headline (1-2 words) and description (2-3 short sentences, 90-160 characters) " +
        "are the big word and the text on the artifact's card. Reuse project, category and tag names from list_facets; an unknown " +
        "category is created. Returns id, state, version, url and warnings to fix.";

    public const string PublishArtifactDescription =
        "Publishes the artifact's working folder as a new version (v1, v2, ...). If nothing changed, no version is made. Returns version, " +
        "url and warnings (no <title>, broken links, scripts from unknown hosts...): fix them and publish again.";

    public const string EditArtifactDescription =
        "Opens an existing artifact for changes on this machine: returns the absolute path of its working folder (unpacked if archived). " +
        "Edit the files there, then call publish_artifact. Over the network use update_artifact instead.";

    public const string UpdateArtifactDescription =
        "Changes an artifact from any machine. Metadata fields change in place. html or files are written into the artifact (added or " +
        "overwritten; replace_all=true removes every other file first) and a new version is published.";

    public const string GetArtifactDescription =
        "Returns an artifact's metadata, versions and file list. include_entry=true adds the start page text (up to 200 KB); path reads " +
        "one file (text up to 200 KB, binary as base64 up to 1 MB); version reads from an older version.";

    public const string ListArtifactsDescription =
        "Lists artifacts newest first, drafts included. Filter by project, category, tag or query (a substring of title, description " +
        "or project). For the next page pass next_cursor as cursor.";

    public const string ListFacetsDescription =
        "Lists the projects, categories and tags in use, with counts. Call it before create_artifact to reuse existing names.";

    public const string ImportPathDescription =
        "On this machine only: copies an existing .html file, or a folder with index.html, into a new artifact and publishes it. " +
        "The source is only read, never changed. headline and description are the texts of the artifact's card, as in create_artifact.";

    public const string ShowArtifactDescription =
        "Brings the owner's Artefactus window to the front on one artifact: selects it in the feed (the feed scrolls to it) " +
        "and shows its page. With selector, text or y the page also scrolls to that place and outlines it for a moment. " +
        "Use it after publishing or when talking about an artifact, so the owner sees it at once.";

    public const string SelectorField = "Optional: a CSS selector or an element id on the page to scroll to, e.g. '#variant-7' or 'h2.results'.";

    public const string FindTextField = "Optional: scroll to the first place on the page with this text (case-insensitive).";

    public const string ScrollYField = "Optional: scroll the page to this offset in CSS pixels from the top (used when no selector or text is given or found).";

    public const string IdField = "Artifact id (26-character ULID) from create_artifact or list_artifacts.";
    public const string TitleField = "Full name of the artifact, shown above its page and in lists (max 200 characters).";

    public const string HeadlineField =
        "The big word on the artifact's card: 1-2 words, 2-16 characters in all, naming the subject, e.g. 'Payments' for " +
        "'How to connect payments on example.org', 'Logo', 'Crypto prices'. Not the first word of the title, no question words, " +
        "no punctuation; in the language of the page.";

    public const string DescriptionField =
        "The text on the artifact's card under the big word: 2 or 3 short sentences, 90-160 characters in all, saying what is " +
        "inside without repeating the title; in the language of the page. A longer text would be cut on the card.";
    public const string ProjectField = "Project name; reuse one from list_facets when it fits.";
    public const string CategoryField = "Category name; reuse one from list_facets; a new name creates a category.";
    public const string TagsField = "Up to 20 short tags (max 40 characters each), stored in lower case.";
    public const string AuthorField = "Who made it, e.g. 'Claude Code' or 'Codex'. Defaults to the name your client sends.";
    public const string HtmlField = "The whole start page (index.html, or entry). A shortcut for files with one HTML file.";
    public const string FilesField = "Files to write: path relative to the artifact folder (forward slashes) and text (UTF-8) or base64 (binary).";
    public const string EntryField = "Path of the start page; default index.html.";
    public const string ClientIdField = "Optional ULID you choose. Repeating the same call with the same id returns the same artifact instead of a duplicate.";
    public const string NoteField = "What changed in this version (max 500 characters).";
    public const string ReplaceAllField = "true removes every other file of the artifact before files are written (default false).";
    public const string IncludeEntryField = "true adds the text of the start page (up to 200 KB).";
    public const string PathField = "A file of the artifact to read, relative path like 'index.html' or 'data/rows.json'.";
    public const string VersionField = "Read from this stored version instead of the working folder.";
    public const string QueryField = "Substring of the title, headline, description or project (case-insensitive).";
    public const string LimitField = "How many items (1-100, default 20).";
    public const string CursorField = "next_cursor of the previous page.";
    public const string StyleField = "Style id from get_style_guide; default the owner's main style.";
    public const string TemplateNameField = "Template name from get_style_guide.";
    public const string ImportPathField = "Full path of an .html file or a folder on this machine.";
}
