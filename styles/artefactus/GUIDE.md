# Artefactus style (default)

The house style of Artefactus. It is original work, made for reports, dashboards, tables, comparisons, status pages
and explainers that sit side by side in one feed. Calm neutral surfaces, one teal accent, system fonts, tight
numeric typography, and a colour-blind-safe chart palette. Light and dark themes come for free.

How to use it: build one `index.html` that links the shared kit (it is served by Artefactus at `/_kit/artefactus/`):

```html
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Short, specific title</title>
<meta name="description" content="One sentence: what this page shows.">
<link rel="stylesheet" href="/_kit/artefactus/artefactus.css">
<script src="/_kit/artefactus/chart.umd.min.js"></script>   <!-- only if the page draws Chart.js charts -->
<script src="/_kit/artefactus/artefactus.js"></script>
</head>
<body>
<main class="af-page">            <!-- af-page--narrow for prose, af-page--wide for big tables -->
  <header class="af-header">
    <p class="af-eyebrow">Report</p>
    <h1>Title that states the finding</h1>
    <p class="af-lede">One or two sentences with the answer. A reader should get the point from this line.</p>
    <ul class="af-meta"><li><strong>Author</strong> Name</li><li><strong>Date</strong> Nov 25, 2026</li></ul>
  </header>
  ... sections ...
  <footer class="af-footer">Sources and caveats.</footer>
</main>
</body>
</html>
```

Start from a template when one fits (call `get_template` with style `artefactus`): `report`, `dashboard`,
`data-table`, `comparison`, `status`, `explainer`. They are complete pages; replace the content, keep the structure.

## Principles

1. Lead with the answer: title, lede, then a summary callout or KPI row. Detail comes after.
2. One accent colour (teal). Use colour only for meaning: status, series, emphasis.
3. Real structure beats decoration: tables for numbers, charts for trends, a diagram for a mechanism.
4. Every number has a unit and a source or a date. Embed the data in the page; never fetch it.
5. Works at 360 px wide, in light and dark, and prints cleanly. Do not hard-code colours; use the tokens.

## Layout

- `.af-page` centres the content (max 1120 px). Modifiers: `.af-page--narrow` (780 px, prose), `.af-page--wide` (1400 px).
- `.af-section` spaces blocks (`<section class="af-section"><h2>...</h2>...</section>`).
- `.af-grid` plus `.af-grid--2`, `--3`, `--4` (auto-fit columns that collapse on narrow screens), `.af-grid--wide-left`
  (2:1 above 900 px), `.af-grid--wide-right`. `.af-stack` adds vertical gaps; `.af-row` / `.af-row--between` is a flex row.
- `.af-prose` limits line length to 72 characters for long text.

## Components

Card: `<div class="af-card"><h3 class="af-card__title">Title</h3><p class="af-card__sub">Sub</p>...</div>`
(`af-card--flat` removes the shadow, `af-card--accent` adds a teal top border).

KPI tiles (3 to 5 per row, never more than 6):
```html
<div class="af-kpis">
  <div class="af-kpi">
    <div class="af-kpi__label">Weekly active users</div>
    <div class="af-kpi__value">48,213</div>
    <div class="af-kpi__delta af-kpi__delta--up">6.4% vs last month</div>
    <div class="af-kpi__spark" data-af-spark="31,33,32,36,38,41"></div>   <!-- optional sparkline -->
  </div>
</div>
```
Delta classes: `--up` (green arrow), `--down` (red arrow), `--flat`. When down is good (latency, cost) add `af-good`:
`af-kpi__delta--down af-good`; when up is bad add `af-bad`. Units go in `<span class="af-kpi__unit"> ms</span>`.

Callouts: `<div class="af-callout af-callout--warn"><p class="af-callout__title">Decision needed</p><p>Text</p></div>`
Variants: default (info), `--accent`, `--ok`, `--warn`, `--danger`. Use one summary callout near the top, not five.

Badges: `<span class="af-badge af-badge--ok">On track</span>` with `--ok`, `--warn`, `--danger`, `--info`, `--accent`,
or plain. Status is always a word, never colour alone. `.af-tag` is a quiet label for categories.

Progress: `<div class="af-progress" style="--value:68%" role="progressbar" aria-valuenow="68" aria-valuemin="0" aria-valuemax="100"><span></span></div>`
(`--ok`, `--warn`, `--danger`, `--lg`).

Timeline: `<ol class="af-timeline"><li class="af-timeline__item af-timeline__item--done"><span class="af-timeline__when">Oct 28</span><h3 class="af-timeline__title">Title</h3><p>Text</p></li></ol>`
States: `--done`, `--active`, `--risk`, or none (planned).

Numbered steps: `<ol class="af-steps"><li><strong>Step title.</strong> Explanation.</li></ol>`.

Comparison: `<div class="af-options">` with `<article class="af-option">` per option (`af-option--recommended` plus
`<span class="af-option__tag">Recommended</span>`). Inside: `af-option__title`, `af-pros`, `af-cons`, and a `<dl class="af-metrics">`.
Yes/no cells in matrices: `<span class="af-yes">Yes</span>`, `af-no`, `af-partial` (symbol plus word).

Other: `<dl class="af-glossary">`, `<details>` (styled), `<pre><code>`, `<kbd>`, `.af-btn`, `.af-input`, `.af-toolbar`,
`.af-muted`, `.af-small`, `.af-no-print`.

## Tables

Plain `<table>` is styled. Wrap it: `<div class="af-table-wrap">` (rounded border, horizontal scroll). Add
`af-table-wrap--scroll` for tall tables (sticky header, max 70 vh). Table classes: `af-zebra`, `af-compact`.

Align numbers right with `class="num"` on `th` and `td`; sortable tables detect numeric columns and do it for you.
Use `&minus;` for negative numbers, keep units in the header, and keep cells short.

Sortable table:
```html
<table id="deals" class="af-zebra" data-sortable data-sort-default="3:desc">
  <thead><tr><th>Account</th><th>Region</th><th>MRR</th><th>Renewal</th><th data-nosort>Notes</th></tr></thead>
  <tbody>...</tbody>
</table>
```
- Click a header to sort; the active column shows ▲ or ▼. First click is ascending for text, descending for numbers
  and dates (`data-sort-first="asc|desc"` on a `th` overrides).
- Column type is detected (number, date, text). Numbers understand `$1,234.5`, `-3.2%`, `(45)`, `1.2M`, `300 ms`, `2.5 GB`.
  Force a type with `data-type="number|date|text"` on the `th`; give a cell a sort key with `data-sort-value="92"`
  (use it for cells that hold bars, badges or mixed units).
- `data-sort-default="<column index>[:asc|:desc]"` sorts on load. Empty cells always go last. Sorting is stable.
- Filters: `<input type="search" data-af-filter="#deals">` matches any cell (all words); `<select data-af-filter="#deals" data-af-filter-col="1">`
  matches column 1 exactly (empty value = all). Row count: `<span data-af-count="#deals"></span>` shows "12 of 120 rows".
- `<button data-af-copy-csv="#deals">Copy as CSV</button>` copies the visible rows.
- Rows built by script: call `Artefactus.initTables()` after filling the `<tbody>`.

## Charts

Pick the form first: trend is a line, categories are sorted horizontal bars, part-to-whole with fewer than five parts is a
stacked bar or a doughnut, two variables are a scatter, a mechanism is an inline SVG diagram. Bars start at zero.

Chart.js 4 ships in the kit (`/_kit/artefactus/chart.umd.min.js`). Use the helper, which applies fonts, grid, tooltip and
legend styling, colours the series from the palette, and re-themes on light/dark change:
```html
<div class="af-chart"><canvas id="trend" aria-label="Weekly active users by platform"></canvas></div>
<script>
  Artefactus.chart.create('trend', 'line', {
    labels: ['W1', 'W2', 'W3'],
    datasets: [{ label: 'Web', data: [19, 20, 21] }, { label: 'Mobile', data: [12, 14, 16] }]
  }, {
    scales: { y: { beginAtZero: true, ticks: { callback: Artefactus.chart.axisFormat('compact') } } }
  });
</script>
```
- Heights: `.af-chart` (300 px), `.af-chart--sm` (220), `.af-chart--lg` (400). Always put the canvas in one of these.
- Dataset colours are set automatically; pass `borderColor`/`backgroundColor` only to override (use `Artefactus.chart.palette()`).
- `axisFormat('compact' | 'currency' | 'percent' | 'pct' | 'bytes' | 'duration')` returns an axis tick callback.
- Doughnut and pie get one palette colour per label. Prefer at most six slices; group the rest as "Other".
- Give each chart a title (`.af-card__title`) that states what it shows, with the unit in the subtitle.
- Without Chart.js: `data-af-spark="1,3,2,5"` on an element renders a sparkline; hand-drawn inline SVG is fine for
  simple bars and diagrams.

Inline SVG diagrams: wrap in `<div class="af-diagram-wrap">` (scrolls sideways on phones) and use `<svg class="af-diagram" viewBox="...">` and the classes `box` (`accent`, `ok`, `warn`, `danger`),
`edge` (`accent`, `dashed`), `arrow` (marker fill), `label`, `tiny`, `muted`. They follow the theme automatically. Give the
SVG a `<title>` and a `<desc>`.

## Colour tokens and palette

Never hard-code colours; use CSS variables: surfaces `--af-bg`, `--af-surface`, `--af-surface-2`, `--af-surface-3`;
text `--af-text`, `--af-text-2`, `--af-muted`; lines `--af-border`, `--af-border-strong`; accent `--af-accent`,
`--af-accent-strong`, `--af-accent-soft`; status `--af-ok`, `--af-warn`, `--af-danger`, `--af-info` (and `-soft` fills).

Categorical palette (8 colours, Okabe-Ito based, distinguishable for colour-blind viewers, tuned per theme):
`--af-c1` blue, `--af-c2` amber, `--af-c3` green, `--af-c4` pink, `--af-c5` vermillion, `--af-c6` sky, `--af-c7` olive, `--af-c8` grey.
Use them in order. Never more than six series on one chart. Legend swatches: `<ul class="af-legend"><li class="af-swatch-1">Web</li>...</ul>`.

Typography: system font stack, 16 px body, headings 1.4 rem / 1.125 rem, tabular numerals in tables and KPI tiles.

## Dark mode

Automatic through `prefers-color-scheme`. The kit also honours `<html data-theme="light|dark">` and `?theme=dark` in the
URL (handy for previews). Optional toggle: `<button class="af-theme-toggle" data-af-theme-toggle type="button">Dark theme</button>`.
Do not add your own dark rules; if you need an extra colour, define it from the tokens with `color-mix()`.

## Number formatting helpers

`Artefactus.fmt.number(1234.5)`, `.compact(412800)` gives "412.8K", `.percent(0.123)` gives "12.3%" (fraction),
`.pct(12.3)` gives "12.3%", `.currency(1234.5, 'USD', {compact:true})`, `.bytes(1536)`, `.duration(185000)` gives "3m 05s",
`.delta(3.2, 1, '%')` gives "+3.2%", `.date('2026-11-25')`. Or mark elements:
`<span data-af-format="currency" data-value="412800" data-compact data-digits="1">$412.8K</span>`. Keep a readable
fallback text inside the element.

## Do and don't

Do: state the finding in the title; put the summary first; embed all data; keep tables under about 200 rows (use a
scrolling wrapper for more); label units; add `aria-label` to every canvas; put table headers in `<thead>`.

Don't: use emoji as icons or headings; stack many cards that say nothing; use gradients, glass effects or shadows beyond
the kit; use more than one accent colour; show colour as the only status signal; truncate bar axes; use pie charts for
many categories; load fonts, CSS frameworks or analytics from the network.

## Using this style in Artefactus

- Deliver a single `index.html` (or a folder with `index.html` and relative paths). The `<title>` and
  `<meta name="description">` are required; the feed shows them.
- Link the kit with the root-relative paths shown above. Never use `file://` or absolute disk paths.
- Other scripts may come only from `cdnjs.cloudflare.com`, `cdn.jsdelivr.net`, `unpkg.com` (pin an exact version) or
  `/_kit/`. Prefer the bundled Chart.js: it works offline.
- Embed data in the page (a JS array or table markup). Do not fetch it at view time; the page is its own origin.
- Do not call the Artefactus MCP server from the page, and do not rely on `localStorage` for anything important.
- Check the result at 360 px and 1280 px, in light and dark, and look at the browser console before publishing.
