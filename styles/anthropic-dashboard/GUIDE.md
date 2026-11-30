# Anthropic dashboard (style pack)

- What it is: the `build-dashboard` skill of the Anthropic `data` plugin: a recipe for a self-contained interactive HTML
  dashboard with KPI cards, Chart.js charts, filters and a sortable table. Classic BI look: light grey canvas, white cards
  with a soft shadow, a dark header bar that carries the filters, system fonts.
- Origin: https://github.com/anthropics/knowledge-work-plugins (data/skills/build-dashboard/SKILL.md)
- License: Apache-2.0 (full text in `LICENSE`, taken from the plugin's own `data/LICENSE`; the upstream licence file names no
  copyright holder). The text and code below are condensed from `SKILL.md`; code blocks are verbatim or lightly shortened.
- Changes made by Artefactus: this condensed GUIDE; the template `dashboard.html` assembles the skill's own code
  (base template, KPI pattern, line/bar/doughnut charts, dropdown and date filters, sortable table, CSS system) into one runnable
  page with sample data. Added: embedded sample data, CSS variables for lines/hover plus a dark theme, a prior-period KPI
  comparison, a rebuild of the charts when the system theme changes.

## What to build

A self-contained interactive HTML dashboard with charts, filters, tables and professional styling that opens directly in a
browser: no server, no dependencies beyond Chart.js. Good for an executive overview with KPI cards, a shareable report
made from query results, a team monitoring snapshot, or several charts with filters in one file.

Workflow:

1. **Understand the requirements.** Purpose (executive overview, operational monitoring, deep dive, team reporting), audience, key
   metrics, dimensions to filter or slice by, data source (live query, pasted data, CSV, or sample data).
2. **Gather the data.** From a query or pasted data: parse, clean, embed as JSON in the page. With only a description: make a
   realistic sample dataset that matches the described schema, say so on the dashboard, and explain how to swap in real data.
3. **Design the layout.** Title and filters on top; 2 to 4 KPI cards; 1 to 3 charts for trends and breakdowns; an optional detail
   table (sortable, scrollable) at the bottom.
   ```
   +--------------------------------------------------+
   |  Dashboard Title                    [Filters v]  |
   +------------+------------+------------+-----------+
   |  KPI Card  |  KPI Card  |  KPI Card  | KPI Card  |
   +------------+------------+------------+-----------+
   |    Primary Chart        |   Secondary Chart      |
   +-------------------------+------------------------+
   |    Detail Table (sortable, scrollable)           |
   +--------------------------------------------------+
   ```
   Adapt it to the content; put filters in the header or a sidebar depending on complexity.
4. **Build it** as one HTML file: semantic HTML5, responsive CSS grid, filter controls (dropdowns, date pickers, toggles), KPI
   cards, chart containers, a table with sortable headers; system fonts; print-friendly CSS; Chart.js for charts; all data embedded
   as JavaScript variables (no fetches), so it works offline.
5. **Chart types** (Chart.js for all): line for time series; bar for category comparison; doughnut for composition with fewer
   than six categories; stacked bar for composition over time; mixed bar plus line for volume with a rate overlay.
6. **Add interactivity**: filters that update every chart, KPI and table at once; sortable columns; hover tooltips; number formatting
   (thousands separators, currency, percentages).
7. **Deliver** with a descriptive name and a note on how to update the data or customise the look (in Artefactus: publish the page).

## Page structure

```html
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8"><meta name="viewport" content="width=device-width, initial-scale=1.0">
  <title>Dashboard Title</title>
  <script src="https://cdn.jsdelivr.net/npm/chart.js@4.5.1" integrity="sha384-jb8JQMbMoBUzgWatfe6COACi2ljcDdZQ2OxczGA3bGNeWe+6DChMTBJemed7ZnvJ" crossorigin="anonymous"></script>
  <style>/* dashboard styles */</style>
</head>
<body>
  <div class="dashboard-container">
    <header class="dashboard-header"><h1>Dashboard Title</h1><div class="filters"><!-- filter controls --></div></header>
    <section class="kpi-row"><!-- KPI cards --></section>
    <section class="chart-row"><!-- chart containers --></section>
    <section class="table-section"><!-- data table --></section>
    <footer class="dashboard-footer"><span>Data as of: <span id="data-date"></span></span></footer>
  </div>
  <script>
    const DATA = [];                       // embedded data
    class Dashboard {                      // constructor: rawData, filteredData, charts; init() = filters, KPIs, charts, table
      applyFilters() { /* filter rawData, then renderKPIs(), updateCharts(), renderTable() */ }
    }
    const dashboard = new Dashboard(DATA);
  </script>
</body>
</html>
```

KPI card:

```html
<div class="kpi-card">
  <div class="kpi-label">Total Revenue</div>
  <div class="kpi-value" id="kpi-revenue">$0</div>
  <div class="kpi-change positive" id="kpi-revenue-change">+0%</div>
</div>
```
```javascript
function renderKPI(elementId, value, previousValue, format = 'number') {
  const el = document.getElementById(elementId), changeEl = document.getElementById(elementId + '-change');
  el.textContent = formatValue(value, format);
  if (previousValue && previousValue !== 0) {
    const pct = ((value - previousValue) / previousValue) * 100;
    changeEl.textContent = `${pct >= 0 ? '+' : ''}${pct.toFixed(1)}% vs prior period`;
    changeEl.className = `kpi-change ${pct >= 0 ? 'positive' : 'negative'}`;
  }
}
function formatValue(value, format) {
  switch (format) {
    case 'currency': return value >= 1e6 ? `$${(value / 1e6).toFixed(1)}M` : value >= 1e3 ? `$${(value / 1e3).toFixed(1)}K` : `$${value.toFixed(0)}`;
    case 'percent':  return `${value.toFixed(1)}%`;
    case 'number':   return value >= 1e6 ? `${(value / 1e6).toFixed(1)}M` : value >= 1e3 ? `${(value / 1e3).toFixed(1)}K` : value.toLocaleString();
    default:         return value.toString();
  }
}
```

## Chart.js patterns

Container: `<div class="chart-container"><h3 class="chart-title">Monthly Revenue Trend</h3><canvas id="revenue-chart"></canvas></div>`.
Define `const COLORS = ['#4C72B0', '#DD8452', '#55A868', '#C44E52', '#8172B3', '#937860']` and use them in order. All three charts
below are written out in full in `templates/dashboard.html`; the options that matter:

- **Line** (`createLineChart(canvasId, labels, datasets)`): `borderColor` and `backgroundColor: color + '20'`, `borderWidth: 2`,
  `tension: 0.3`, `pointRadius: 3`, `pointHoverRadius: 6`; `responsive: true`, `maintainAspectRatio: false`;
  `interaction: { mode: 'index', intersect: false }`; legend on top with `usePointStyle`; tooltip label formatted with
  `formatValue`; x grid hidden; y starts at zero with formatted ticks.
- **Bar** (`createBarChart(canvasId, labels, data, options)`): horizontal when `options.horizontal` or more than 8 labels
  (`indexAxis: 'y'`); `backgroundColor: color + 'CC'`, `borderRadius: 4`; legend hidden; grid only on the value axis; the
  value axis starts at zero with formatted ticks.
- **Doughnut** (`createDoughnutChart(canvasId, labels, data)`): `cutout: '60%'`, white (card-coloured) 2 px borders, legend on the
  right, tooltip showing value and percentage of the total.
- **Update on filter change**: replace `chart.data.labels` and each `datasets[i].data`, then call `chart.update('none')` (no animation).

## Filters and interactivity

```html
<div class="filter-group">
  <label for="filter-region">Region</label>
  <select id="filter-region" onchange="dashboard.applyFilters()"><option value="all">All Regions</option></select>
</div>
<div class="filter-group">
  <label>Date Range</label>
  <input type="date" id="filter-date-start" onchange="dashboard.applyFilters()"> <span>to</span>
  <input type="date" id="filter-date-end" onchange="dashboard.applyFilters()">
</div>
```
```javascript
function populateFilter(selectId, data, field) {          // unique sorted values after the "All" option
  const select = document.getElementById(selectId);
  [...new Set(data.map(d => d[field]))].sort().forEach(val => {
    const o = document.createElement('option'); o.value = val; o.textContent = val; select.appendChild(o);
  });
}
function getFilterValue(selectId) { const v = document.getElementById(selectId).value; return v === 'all' ? null : v; }

applyFilters() {                                          // one pass for all active filters, then refresh everything
  const region = getFilterValue('filter-region'), category = getFilterValue('filter-category');
  const start = document.getElementById('filter-date-start').value, end = document.getElementById('filter-date-end').value;
  this.filteredData = this.rawData.filter(row => {
    if (region && row.region !== region) return false;
    if (category && row.category !== category) return false;
    if (start && row.date < start) return false;
    if (end && row.date > end) return false;
    return true;
  });
  this.renderKPIs(); this.updateCharts(); this.renderTable();
}
```

Sortable table: header cells carry `onclick="sortTable('field')"` and a ▲ or ▼ marker on the active column; the first click on
a column sorts descending, the next toggles; sort a copy of the data with `a[field] < b[field]` comparisons, then re-render. Format
cell values with `formatValue(row[field], col.format)`.

## CSS system

```css
:root {
  --bg-primary:#f8f9fa; --bg-card:#ffffff; --bg-header:#1a1a2e;                       /* background layers */
  --text-primary:#212529; --text-secondary:#6c757d; --text-on-dark:#ffffff;           /* text */
  --color-1:#4C72B0; --color-2:#DD8452; --color-3:#55A868; --color-4:#C44E52; --color-5:#8172B3; --color-6:#937860;  /* data */
  --positive:#28a745; --negative:#dc3545; --neutral:#6c757d;                          /* status */
  --gap:16px; --radius:8px;
}
body { font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif; background:var(--bg-primary); color:var(--text-primary); line-height:1.5; }
.dashboard-container { max-width:1400px; margin:0 auto; padding:var(--gap); }
.dashboard-header { background:var(--bg-header); color:var(--text-on-dark); padding:20px 24px; border-radius:var(--radius);
  margin-bottom:var(--gap); display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:12px; }
.kpi-row   { display:grid; grid-template-columns:repeat(auto-fit,minmax(200px,1fr)); gap:var(--gap); margin-bottom:var(--gap); }
.kpi-card  { background:var(--bg-card); border-radius:var(--radius); padding:20px 24px; box-shadow:0 1px 3px rgba(0,0,0,.08); }
.kpi-label { font-size:13px; color:var(--text-secondary); text-transform:uppercase; letter-spacing:.5px; }
.kpi-value { font-size:28px; font-weight:700; }   .kpi-change { font-size:13px; font-weight:500; }
.kpi-change.positive { color:var(--positive); }   .kpi-change.negative { color:var(--negative); }
.chart-row { display:grid; grid-template-columns:repeat(auto-fit,minmax(400px,1fr)); gap:var(--gap); margin-bottom:var(--gap); }
.chart-container { background:var(--bg-card); border-radius:var(--radius); padding:20px 24px; box-shadow:0 1px 3px rgba(0,0,0,.08); }
.chart-container canvas { max-height:300px; }
.data-table { width:100%; border-collapse:collapse; font-size:13px; }
.data-table thead th { text-align:left; padding:10px 12px; border-bottom:2px solid #dee2e6; color:var(--text-secondary);
  font-size:12px; text-transform:uppercase; letter-spacing:.5px; white-space:nowrap; user-select:none; }
@media (max-width:768px) { .kpi-row { grid-template-columns:repeat(2,1fr); } .chart-row { grid-template-columns:1fr; } .dashboard-header { flex-direction:column; align-items:flex-start; } }
@media print { body { background:white; } .filters { display:none; } .chart-container { break-inside:avoid; } .kpi-card { border:1px solid #dee2e6; box-shadow:none; } }
```
The header filters are light-on-dark: labels `rgba(255,255,255,.7)`, controls with a translucent white background and a
1 px translucent border. Replace the `--color-N` values only when the user asks for a brand palette; request "dark mode" or
"presentation mode" for different styling (the template already follows the system theme).

## Performance and size

| Data size | Approach |
|---|---|
| under 1,000 rows | embed directly, full interactivity |
| 1,000 to 10,000 | embed; pre-aggregate for charts if needed |
| 10,000 to 100,000 | pre-aggregate before embedding, embed only the aggregates |
| over 100,000 | not suitable for a client-side dashboard |

Do not embed 50,000 raw rows; embed the aggregates (`monthly_revenue`, `top_products`, `kpis`). Keep line charts under 500 points per
series (downsample), bar charts under 50 categories, scatter plots under 1,000 points. Disable animation (`animation: false`)
when there are many charts, use `chart.update('none')` for filter updates, limit tables to 100 to 200 visible rows
(paginate beyond that, "Showing 1-50 of 2,340"), and update only what changed instead of rebuilding the DOM.

## Template

`dashboard`: a complete working page (sample sales data for 2025, region, category and date filters, four KPI cards with
prior-period change, three charts, product table). Replace the embedded `RAW` rows and labels; keep the structure.

## Using this style in Artefactus

- Publish one self-contained `index.html` with `<title>` and `<meta name="description">` (the template has both).
- Chart.js may be loaded from `cdn.jsdelivr.net` (pin the exact version, as the template does), or from your own copy;
  there is also a bundled copy at `/_kit/artefactus/chart.umd.min.js` that works offline.
- No `file://` links, no absolute paths, no data fetches: embed the data in the page.
- Use the dashboard for data overviews; for narrative reports prefer the other styles.
- Check the page at 360 px and 1280 px, in light and dark, and watch the console for errors before publishing.
