# HTML Artifacts (style pack)

- What it is: a rulebook (originally a Claude skill) for deciding when a self-contained HTML page beats markdown and
  for building it well: restrained typography, SVG charts without a library, accessibility and print rules, and a
  verification step before delivery. Nine example pages are included as templates.
- Origin: https://github.com/dogum/html-artifacts (builds on "The Unreasonable Effectiveness of HTML" by Thariq Shihipar)
- License: Apache-2.0, Copyright 2026 Greg (dogum). Full text in `LICENSE`. The text below is condensed from `SKILL.md` and
  the files in `skills/html-artifacts/references/` (data-and-charts, reports-and-research, accessibility-and-print,
  verify-before-delivering, matching-your-style, custom-editors, diagrams, code-review, exploration and others); long
  passages are quoted or lightly shortened.
- Changes made by Artefactus: this condensed GUIDE; the template files are the original examples (`docs/examples`) with a
  `<meta name="description">` line added after `<title>`.

## The judgment call

Markdown is a poor format for anything longer than a handful of sentences: it cannot put two options side by side, draw
a real diagram, be interactive, or be shared as a page. When the artifact *is* the deliverable and the reader will do
something with it (read carefully, share it, hand it to an implementer, paste edits back), make it HTML. Most of the
work is deciding well and then checking the result, because you already know how to write HTML.

Reach for HTML when: two or more options must be weighed side by side; the information is spatial (diffs, call graphs,
flowcharts, timelines, before/after); interaction matters (easing curves, parameters, simulations); the reader navigates
non-linearly (tabs, collapsibles, glossary); colour or hierarchy carries meaning (severity, status, series); there is data
(more than a dozen numbers: table with sort and filter, or a chart); the reader manipulates something and needs the result as
text (one-off editor); it will be shared; or it is longer than about 100 lines of markdown.

Stay in markdown for conversational replies, code or config the user will apply, disposable summaries, content that will
live in git and be diffed. If unsure ask: *will the reader do anything with this beyond reading it once?* HTML costs two
to four times the tokens; do not manufacture a use case. (In Artefactus the user asked for a published page, so
this decision is already made; use the rest of the rulebook.)

## Universal rules (every artifact)

1. **One self-contained page.** CSS in `<style>`, JS in `<script>`, images as inline SVG or data URIs. No build step. An
   external script only when a library genuinely earns its place.
2. **Readable in five seconds.** A `<title>`, a heading, and a one-paragraph framing sentence or TL;DR before any substance.
3. **Real layout, not translated markdown.** A comparison gets columns. A timeline gets drawn. A diff renders as a diff.
   If the page is headings and paragraphs, it should have been markdown.
4. **Tasteful by default.** Calm typography, 60 to 75 characters per line, restrained colour that carries meaning. No
   gradient heroes, no emoji headings, no card grids for their own sake.
5. **Phone width and both themes.** Viewport meta, relative units, layouts that wrap. Light tokens on `:root`, redefined
   under `prefers-color-scheme: dark` and under `[data-theme="dark"]` so system preference and a manual toggle both work.
6. **Accessible baseline** (see below).
7. **Editors export back to text.** Anything with manipulable state ends with "copy as markdown / JSON / prompt".
8. **Verify before delivering** (see below).

Workflow: decide (one line on what you make and why), pick the matching section below, match the user's style if a design
system exists, draft layout first then content then interaction (pre-fill the data the user gave you), verify, deliver with
one sentence on what it is.

## Style: the safe default

Bad-looking HTML is worse than good markdown. Three rules: restraint over decoration (calm typographic layout, one or two
accent colours, no gradients); use real type (serif for documents and explainers, sans for tools and editors; 16 to 18 px
body, 60 to 75ch measure, 1.5 to 1.6 line height); colour carries meaning, not mood.

Baseline CSS when there is no design system to follow:

```css
:root {
  --bg:#fafaf7; --surface:#ffffff; --ink:#1a1a1f; --ink-soft:#555560; --rule:#e7e5df;
  --accent:#8b5cf6; --warn:#d97706; --danger:#b91c1c; --ok:#15803d;       /* one accent only */
  --serif: Charter, "Iowan Old Style", "Source Serif 4", ui-serif, Georgia, serif;
  --sans:  Inter, ui-sans-serif, system-ui, -apple-system, sans-serif;
  --mono:  ui-monospace, "JetBrains Mono", "SF Mono", Menlo, monospace;
}
@media (prefers-color-scheme: dark) {
  :root:not([data-theme="light"]) { --bg:#0e0e12; --surface:#16161c; --ink:#f1f1f4; --ink-soft:#a8a8b3; --rule:#2a2a32; --accent:#a78bfa; }
}
:root[data-theme="dark"] { --bg:#0e0e12; --surface:#16161c; --ink:#f1f1f4; --ink-soft:#a8a8b3; --rule:#2a2a32; --accent:#a78bfa; }
html { background: var(--bg); color: var(--ink); }
body { font: 17px/1.55 var(--serif); max-width: 70ch; margin: 4rem auto; padding: 0 1.25rem; background: var(--bg); }
:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
h1 { font-size: 2.2rem; line-height: 1.15; letter-spacing: -.01em; }  h2 { font-size: 1.4rem; margin-top: 2.4em; }
code, pre { font-family: var(--mono); font-size: .92em; }
pre { background: var(--surface); border: 1px solid var(--rule); padding: 1rem; border-radius: 4px; overflow-x: auto; }
table { border-collapse: collapse; width: 100%; }  th, td { padding: .5rem .75rem; border-bottom: 1px solid var(--rule); text-align: left; vertical-align: top; }
```

Tools and editors get a denser default: `body { font: 14px/1.4 var(--sans); max-width: none; margin: 0; padding: 1rem; }`.

The default-AI look to avoid: cards with shadows on a grey background everywhere, a full-bleed gradient hero, emoji section
headers, four shades of indigo doing nothing, glass morphism, everything centred, a logo-placeholder header, a hero row of
four giant numbers on a page that is not a dashboard, decorative icon dividers. Three of these on one page: restart.

If the user has an existing design (codebase, brand), build a one-time `design-system.html` from its tokens and reuse it.

## Choosing and building by kind

- **Option comparison.** One column per option (cards in a grid for four or more), identical internal structure in each: a
  framing sentence, the actual artifact (code, mockup), a pro/con *table* (not bullets), a row of hard metrics. End with a
  recommendation that actually picks. Mistakes: all the code in one block above the comparison; refusing to recommend;
  three variants that are one approach with parameters.
- **Implementation plan.** Problem statement, a milestone strip (a drawn timeline), a data-flow diagram in inline SVG,
  inline mockups, the two or three load-bearing code snippets with annotations, a risk table (risk, likelihood, mitigation),
  a "not doing" section. Print-friendly.
- **Annotated diff / code review.** The diff is the spine: `+`/`-` styling, syntax colour, numbered margin notes pinned to
  lines, severity tags worded and coloured (`blocking`, `nit`, `question`, `praise`), jump links, collapsible files when more
  than three. State where to focus the review. PR write-up: short imperative title, motivation, a real before/after, a tour
  grouped by theme (plumbing, core logic, tests), risks and how it was tested.
- **Module map / "explain this code".** One-sentence summary, a boxes-and-arrows SVG with the hot path highlighted, entry
  points by use case ("if you want X start at Y"), per-module cards, one traced example. Do not draw every edge.
- **Concept explainer.** Title, subtitle, a one-paragraph TL;DR that gives away the answer, the core insight in one
  sentence, a live demo when the concept is spatial or stateful, a comparison against the naive approach with numbers, where
  you will meet it, a margin glossary with hover cross-references, tabbed code samples.
- **Feature explainer (code in a repo).** TL;DR box (what, where, key files), collapsible sections per phase (overview open,
  deep parts closed), tabbed snippets, annotated code, an FAQ, "where to look next".
- **Status report.** Title with week, team, author; shipped / in flight / blocked as three distinct colour-coded groups; one line
  per item with its link; a small chart; "asks" separated visually; timestamp. A status report is read in 90 seconds or not at all.
- **Incident post-mortem.** Header with name, severity, duration and a concise customer-impact summary; a real vertical
  timeline with a clock on every event; log excerpts at the timestamps where they matter; root cause written for readers who
  skipped the timeline; what worked and what did not; follow-up checklist with owners and deadlines.
- **Design tokens / component sheet.** Render tokens as themselves (swatches, specimens at real scale, visible spacing), with
  copy buttons; one component per sheet with every state, including loading, empty and error.
- **Diagrams.** Inline SVG with `viewBox`, `currentColor` or tokens for ink, round coordinates, grouped and labelled `<g>`,
  real `<text>`. Highlight the happy path; use shape *and* colour; hand-place nodes instead of auto-layout; a flowchart with
  40 nodes is unreadable. Flowchart nodes are focusable and open a detail panel on click or Enter.
- **Slide deck.** One `<section>` per slide, one idea each, big type (32 to 48 px body), arrow-key and space navigation, a
  slide counter, fullscreen hint, 16:9 with letterboxing. Print: one slide per page.
- **Custom editor.** A throwaway tool for this task only: data pre-filled, the work area dominant, live counts and validation,
  keyboard shortcuts listed on the page, a keyboard path for every drag, state kept in memory (storage inside try/catch), and
  an export that copies *and* reveals the text in a `<textarea>`. No settings, no backend, no download links.

## Data and charts

| The data is | Make |
|---|---|
| Under a dozen numbers the reader compares | A short table, or stat tiles with label, value, delta |
| A trend over time | A line or area chart; a sparkline in a report |
| Categories compared | A horizontal bar chart, sorted, labels at the bar ends |
| Part-to-whole with fewer than five parts | A stacked bar, not a pie |
| A distribution | A histogram or dot strip |
| Two variables | A scatter plot |
| Many rows the reader will search | A data table with sort, filter and count |
| A cross-tab of two dimensions | A heatmap with a legible scale |

If a chart's message cannot be stated in one sentence the chart is not ready; put that sentence in the caption.

Draw charts in SVG; no library for fewer than a few hundred points. Hand-drawn SVG is smaller, works offline and uses the
page tokens. Load-bearing: labelled ticks in round numbers; bars start at zero; a stated unit; direct labels instead of a
legend; at most six series from a small palette that survives grayscale and colour blindness (vary lightness, not just hue);
a `<title>` on the SVG and a caption saying what to take away; ink in `currentColor` or tokens; a `<table>` with the same data
(hidden or in `<details>`) for screen readers. Mistakes: truncated bar axes, rainbow palettes, gradients, 3D, shadows, tooltips as the
only way to read a value, grid lines darker than the data. If a library is warranted (thousands of points, zoom) pin one
version and keep the fallback table.

```html
<figure class="chart">
  <svg viewBox="0 0 480 200" role="img" aria-labelledby="t1">
    <title id="t1">p95 latency by endpoint, ms, last 7 days</title>
    <g stroke="currentColor" opacity=".3"><line x1="120" y1="10" x2="120" y2="180"/><line x1="120" y1="180" x2="470" y2="180"/></g>
    <g><text x="112" y="40" text-anchor="end">/search</text><rect x="120" y="28" width="300" height="18" fill="var(--accent)"/><text x="426" y="40">412</text></g>
  </svg>
  <figcaption>/search is the outlier: 1.7x the next endpoint. Bars sorted descending; axis starts at 0.</figcaption>
  <details><summary>Data</summary><table>...</table></details>
</figure>
```

**Tables** past about 15 rows: sortable headers (click toggles direction, an arrow shows which), a text filter matching any
cell, a live count ("38 of 212"), sticky headers, numeric columns right-aligned with `font-variant-numeric: tabular-nums`, rows under 40 px,
zebra stripes only when there are many columns, and "Copy as CSV / markdown" of the filtered and sorted rows. About 40 lines of
vanilla JS cover sort, filter and export.

**Dashboards**: three to five stat tiles (label, value, delta with direction and colour, sparkline if there is history), one or
two main charts that answer the question in the title, a table for the detail, a timestamp and the data source. Resist the
twelve-widget grid: if the reader cannot say what the page tells them in ten seconds, remove widgets.

## Accessibility and print

- Landmarks (`header`, `main`, `nav`, `aside`, `footer`), one `<h1>`, headings in order, `lang` set.
- Every button has text or `aria-label`; every input a `<label>`. Clickable things are `button`, `a[href]` or `tabindex="0"`
  with Enter and Space handling. Drag and drop has a keyboard alternative. Focus is always visible.
- Colour is never the only signal: severity gets an icon or word, series get direct labels or shapes. Body and muted text
  reach 4.5:1 in both themes. Animations respect `prefers-reduced-motion`.
- SVG: `role="img"` with `<title>`; `aria-hidden` for decoration; text as `<text>`. Tables: `<th scope="col">` and a `<caption>`.
  Use `<details>`/`<summary>` for collapsibles. Editors announce counts with `aria-live="polite"`.

```css
@media print {
  :root { --bg:#fff; --ink:#000; --ink-soft:#333; --rule:#bbb; }
  body { max-width:none; margin:0; font-size:11pt; }
  nav, .toolbar, .export, button, .no-print { display:none; }
  a[href^="http"]::after { content:" (" attr(href) ")"; font-size:.85em; }
  pre, table, figure, article { break-inside:avoid; }  h1, h2, h3 { break-after:avoid; }
}
```
Open collapsed sections for print: `addEventListener('beforeprint', () => document.querySelectorAll('details').forEach(d => d.open = true));`.

## Verify before delivering

Unverified HTML is the most common way to produce a bad result: a layout that overflows on a phone, a script error that
leaves an editor dead, a dark theme with invisible text. If a browser is available, render the page headless at 1280 px
(light and dark) and at about 400 px, screenshot it, **look at the screenshots**, and read the console. Check in order:
nothing overflows or clips at 400 px; dark mode is readable everywhere (inside `<pre>`, tables, SVG); title, framing line and
the shape of the content are visible above the fold; interactive parts respond (click the first control, trigger the export);
the console is clean. If no browser is available run a read-through instead: `<title>` and viewport set, one `<h1>` and a framing
sentence, every grid can wrap, tables and code in `overflow-x:auto` containers, colours are tokens (no hard-coded `#fff`/`#000`), every
`getElementById` matches an id, no storage access outside `try/catch`, no external URL outside the allowlist, data pre-filled
(nothing says "lorem" or "TODO"), fewer than three default-AI tells. If you find something you cannot fix, say it in one sentence and
deliver anyway.

## Templates

`comparison` (three approaches side by side), `concept-explainer` (interactive quarter-car demo), `triage-editor` (Now / Next /
Later / Cut with markdown export), `status-report`, `flowchart` (clickable deploy pipeline), `deck` (arrow-key slides),
`code-review` (annotated diff), `design-tokens` (token sheet), `postmortem` (timeline and owned follow-ups). All nine pass the
rules above and were rendered headless by the author.

## Using this style in Artefactus

- Publish one self-contained `index.html` (or a folder with `index.html` and relative paths) with a `<title>` and a
  `<meta name="description">`. No `file://` links, no absolute disk paths.
- External scripts only from `cdnjs.cloudflare.com`, `cdn.jsdelivr.net`, `unpkg.com` (exact version) or `/_kit/`; prefer none,
  as the rules above recommend. Data lives inside the page.
- The page is served from its own origin, so it cannot reach other artifacts. "Downloads" started by script are not
  reliable: export means copy to clipboard plus a visible `<textarea>`.
- Verify with headless Edge or Chromium at desktop and phone width in both themes before publishing.
