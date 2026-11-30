# HTML reports (style pack)

- What it is: six ready-made, single-file report templates (blank base, status report, incident report, plan,
  explainer, slide deck) with a fixed warm-earth design system: ivory paper, clay accent, serif headings, mono labels, and a
  built-in light/dark toggle. Everything is inline: no CDN, no fonts, no libraries.
- Origin: https://github.com/andrewkobzev/html-reports (based on "The unreasonable effectiveness of HTML" by Thariq Shihipar)
- License: MIT, Copyright (c) 2026 Andrew Ko. Full text in `LICENSE`. The rules below are condensed from `SKILL.md` and
  `universal-prompt.md` of that repository; code blocks and the palette are verbatim.
- Changes made by Artefactus: this condensed GUIDE; the six templates are verbatim copies with a `<meta name="description">`
  line added after `<title>`, plus one CSS fix in `status-report` (the throughput bars had no height in Chromium because their
  percentage heights had no definite parent; `.chart-bar` now stretches and `.b` is `flex: none`). The sample content of the
  templates ("AI agent sandbox", names, ticket numbers) is placeholder text: replace all of it.

## Core idea

> Markdown flattens spatial information. HTML restores it.

A one-page HTML file is a document you would actually read, not skim. Use layout, colour and interaction where the content
has spatial structure (KPI cards, timelines, charts, tabs, collapsibles); keep linear prose in markdown.

Minimum bar for every artifact: a single self-contained file; inline `<style>` and `<script>` only; mobile-responsive
(viewport meta plus media queries on key grids); vanilla JS only (no React, Vue, jQuery, Tailwind, Bootstrap, Chart.js);
inline SVG for diagrams and charts, no `<img>` pointing at files; system fonts only.

## Design system: warm earth plus a clay accent

The palette is fixed unless the user overrides it. Paste this at the top of `<style>`:

```css
:root {
  /* Surfaces */
  --ivory:  #FAF9F5;   /* page background */
  --paper:  #FFFFFF;   /* card / panel background */
  --g100:   #F0EEE6;   /* subtle fill */
  --g200:   #E6E3DA;   /* hover fill */
  --g300:   #D1CFC5;   /* hairline borders */
  --g500:   #87867F;   /* secondary text, captions */
  --g700:   #3D3D3A;   /* body text */
  --slate:  #141413;   /* headings */
  /* Accents */
  --clay:   #D97757;   /* primary accent: links, key numbers, italic emphasis */
  --clay-d: #B85C3E;   /* hover state for clay */
  --oat:    #E3DACC;   /* warm fill: soft callouts */
  --olive:  #788C5D;   /* positive / shipped / OK */
  --rust:   #B04A3F;   /* alert / incident / red status */
  /* Type */
  --serif: ui-serif, Georgia, "Times New Roman", Times, serif;
  --sans:  system-ui, -apple-system, "Segoe UI", Roboto, Helvetica, Arial, sans-serif;
  --mono:  ui-monospace, "SF Mono", Menlo, Monaco, Consolas, monospace;
  /* Geometry */
  --radius-panel: 12px;  --radius-pill: 999px;  --border: 1.5px solid var(--g300);
}
```

Typography: body in `--sans`, 15 px, line height 1.55 to 1.6, `--g700` on `--ivory`. Headings in `--serif`, weight 500 (not
bold), `letter-spacing: -0.01em`; H1 `clamp(38px, 5.4vw, 62px)` / 1.06, H2 24 to 27 px, H3 18 to 19 px. Eyebrows, labels, paths,
numbers and pills in `--mono`, 11 to 12.5 px, uppercase, letter spacing 0.08 to 0.12em, colour `--g500`. The emphasis trick: one
word of the H1 in italic clay (`h1 em { font-style: italic; color: var(--clay); }`).

Links must have a global baseline, even when the page has none today, or they fall back to browser blue:
`a { color: var(--clay); text-decoration-color: var(--oat); text-underline-offset: 3px; }  a:hover { text-decoration-color: var(--clay); }`

Layout: content 860 to 1120 px wide, centred; 52 to 72 px between major sections; cards 20 to 22 px padding, 12 px radius, 1.5 px
border (1.5 reads better than 1 against ivory); pills `5px 11px`, 999px radius. Interactive card hover:
`transform: translateY(-3px); box-shadow: 0 10px 30px rgba(20,20,19,.10); border-color: var(--slate);`.

Status colours: shipped / on track / OK = `--olive`; at risk / warning / soft callout = `--oat` fill with `--clay` (or `--clay-d`) text;
incident / red / blocked = `--rust`; primary number or emphasis = `--clay`.

Don't: emojis in content; purple, blue or teal accents; bold headings; 1 px borders; 8 px panel radius; external fonts; JS
libraries; several files.

## Dark mode (always include, three pieces)

1. A no-flash init script in `<head>` right after `<title>`:
```html
<script>
  (function () {
    var saved = null;
    try { saved = localStorage.getItem('html-doc-theme'); } catch (e) {}
    var prefers = window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
    document.documentElement.setAttribute('data-theme', saved || (prefers ? 'dark' : 'light'));
  })();
</script>
```
2. A dark palette override directly after `:root`:
```css
[data-theme="dark"] {
  --ivory:#1A1917; --paper:#232220; --slate:#FAF9F5; --clay:#E08A6D; --clay-d:#D97757; --oat:#3A3329; --olive:#92A878;
  --rust:#C4604F; --g100:#2A2826; --g200:#302E2C; --g300:#393937; --g500:#87867F; --g700:#D1CFC5;
}
```
3. A toggle button fixed at `top: 18px; right: 18px` (36 px round, sun and moon SVG icons, an inline `onclick` that flips
   `data-theme` and stores it in `localStorage` inside `try/catch`). Copy the button and its CSS from `base.html`.

Critical rule: text on solid-coloured chips (pills, severity badges on `--olive`, `--rust`, `--clay`) must be a literal
`#FFFFFF`, never `var(--paper)`, because `--paper` turns dark in dark mode. The same applies to SVG `<text>` over solid shapes.
Things that correctly swap with the theme: `background: var(--paper)` on cards, `color: var(--slate)` on headings,
`color: var(--g700)` on body text, SVG fills of `var(--paper)` for blank boxes.

## Pick a template

| name | for |
|---|---|
| `status-report` | weekly or monthly status, KPI cards, shipped vs slipped, throughput chart |
| `incident-report` | post-mortem with minute-by-minute timeline, five whys, action items |
| `plan` | implementation plan, milestone roadmap, data-flow SVG, risk register |
| `explainer` | feature or concept explainer: collapsible steps, tabbed code, glossary sidebar, FAQ |
| `slide-deck` | arrow-key presentation (Left/Right, Space, Home/End, click) |
| `base` | anything else: a clean canvas with the tokens and a layout skeleton |

Read the closest template in full, keep the `:root` block intact, replace headings, content and example rows, swap pill colours
per status, add or remove sections. SVG helper classes shipped in the templates: `.cl` clay, `.ol` olive, `.oa` oat, `.sl` slate,
`.fl` g300, `.wh` paper with g500 stroke, `.ln` g500 stroke, `.lc` clay stroke.

## Structure by document type

- **Status report.** Eyebrow, H1 with one italic clay word, an "auto-drafted" mono pill and the date range. A summary band of four
  stat cards (mono label, big serif number, delta line). "What shipped" rows with olive pills (title, then a meta line with
  PR link, owner, date). "At risk / slipped" rows with oat+clay pills, blocked ones in rust. A small bar chart (past weeks
  olive, current week clay). "Focus next week" rows. Footer with drafted-by and last-updated.
- **Incident / post-mortem.** Severity pills (`P0`, `Resolved`), H1 with one italic rust word, an impact subtitle. A summary box
  with a 4 px rust left border (impact, trigger, resolution, detection, time to detect, time to repair, each with a mono label).
  A vertical timeline with coloured dots (g300 context, rust critical, clay action, olive recovery); each entry has a time,
  a title and a body with optional `<pre>` log excerpts. A counted "five whys" list. A checklist of action items. Footer with owner and review date.
- **Implementation plan.** Eyebrow, H1, subtitle. One panel with Goals (olive) and Non-goals (rust). Milestone rows with the
  week on the left and a card on the right, 4 px left border by status (olive done, clay in flight, g300 next). An inline SVG
  data-flow diagram. A risk register table with severity pills.
- **Explainer.** Two columns: main content and a sticky 260 px glossary sidebar. A TL;DR box (oat background, clay-d border).
  Numbered `<details>` steps with a mono step pill, the first one open. Tabbed code samples. A FAQ in `<details>` on a g100 fill.
- **Slide deck.** Full-viewport sections, one visible at a time (`data-active`), centred, big type (`clamp(48px, 7vw, 88px)` for
  H1). Patterns: title, quote, big stat, numbered bullets, two-column compare, closing. Footer with counter (`01 / 06`), dots and a key hint.
- **Generic.** Eyebrow, H1 and subtitle; sections 52 to 72 px apart, each starting with `<h2>` and `<hr class="rule">`; a card grid
  (`repeat(auto-fill, minmax(240px, 1fr))`); pills for status; inline SVG; a serif italic "drafted by" footer.

Charts: small bar or line charts as inline SVG (or CSS bars) in palette colours; for more than about 50 points use a `<canvas>`
with vanilla JS. Editors always get an export button that converts the UI state back to markdown, JSON or pasteable text.

## Common mistakes

| Mistake | Fix |
|---|---|
| `font-weight: 700` on headings | 500 plus `--serif` |
| 1 px borders | 1.5 px |
| Purple or blue accent | `var(--clay)` |
| External font or CDN | system stacks only; inline everything |
| Missing viewport meta | always `<meta name="viewport" content="width=device-width, initial-scale=1">` |
| Editor without export | add "Copy as markdown / JSON" |
| Chart library | inline SVG, or canvas plus vanilla JS for many points |
| Status pill coloured ad hoc | use the olive / oat+clay / rust mapping |
| Dark-mode toggle removed "to keep it small" | always keep init script, palette and button (about 50 lines) |
| Pill text `color: var(--paper)` | literal `#FFFFFF` |
| No global `a {}` rule | always include the clay link baseline |
| Toggle placed elsewhere | keep it fixed top-right |

## Using this style in Artefactus

- Publish one self-contained `index.html` with a `<title>` and a `<meta name="description">`; this style never needs a
  folder or the network.
- No `file://` links or absolute disk paths. If you do use a script from the network it must come from `cdnjs.cloudflare.com`,
  `cdn.jsdelivr.net`, `unpkg.com`, or `/_kit/`; this style asks you not to.
- Embed all data in the page. The dark-mode choice is stored in `localStorage` of the artifact's own origin, which is fine.
- Replace every placeholder (titles saying "replace", sample names, ticket numbers) before publishing, and check the page at
  phone width and in both themes.
