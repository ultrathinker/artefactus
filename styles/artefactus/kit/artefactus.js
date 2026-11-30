/*!
 * Artefactus style kit - artefactus.js
 * Vanilla JS helpers for artifacts that use artefactus.css. No build step, no dependencies.
 * Served to artifacts as /_kit/artefactus/artefactus.js
 *
 * Exposes window.Artefactus:
 *   Artefactus.theme    get / set / toggle the colour theme
 *   Artefactus.fmt      number, compact, percent, pct, currency, bytes, duration, delta, date
 *   Artefactus.initTables(root)   sortable + filterable tables (auto-run on DOM ready)
 *   Artefactus.tableToCsv(table)  CSV of the visible rows;  Artefactus.copyText(text)
 *   Artefactus.chart    Chart.js theme helper: apply, create, refresh, palette, axisFormat
 *   Artefactus.spark    inline SVG sparkline
 *
 * Load it in <head> (so the theme is applied before first paint):
 *   <script src="/_kit/artefactus/chart.umd.min.js"></script>   (only when the page draws Chart.js charts)
 *   <script src="/_kit/artefactus/artefactus.js"></script>
 */
(function (global) {
  'use strict';

  var doc = global.document;
  var root = doc.documentElement;
  var A = global.Artefactus = global.Artefactus || {};
  A.version = '1.0.0';
  A.locale = A.locale || 'en-US';

  function all(sel, scope) { return Array.prototype.slice.call((scope || doc).querySelectorAll(sel)); }
  function one(sel, scope) { try { return (scope || doc).querySelector(sel); } catch (e) { return null; } }
  function css(name) { return global.getComputedStyle(root).getPropertyValue(name).trim(); }
  function isNum(n) { return typeof n === 'number' && isFinite(n); }

  /* ------------------------------------------------------------------ */
  /* Theme                                                              */
  /* ------------------------------------------------------------------ */
  var THEME_KEY = 'af-theme';
  var theme = A.theme = {
    /** 'light' or 'dark' - what the page really shows right now. */
    get: function () {
      var forced = root.getAttribute('data-theme');
      if (forced === 'light' || forced === 'dark') { return forced; }
      return global.matchMedia && global.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
    },
    /** mode: 'light' | 'dark' | 'auto'. */
    set: function (mode, remember) {
      if (mode === 'light' || mode === 'dark') { root.setAttribute('data-theme', mode); }
      else { root.removeAttribute('data-theme'); mode = 'auto'; }
      if (remember) { try { global.localStorage.setItem(THEME_KEY, mode); } catch (e) { /* storage may be blocked */ } }
      refreshToggles();
      if (A.chart) { A.chart.refresh(); }
    },
    toggle: function () { theme.set(theme.get() === 'dark' ? 'light' : 'dark', true); }
  };

  function refreshToggles() {
    all('[data-af-theme-toggle]').forEach(function (b) {
      b.textContent = theme.get() === 'dark' ? 'Light theme' : 'Dark theme';
    });
  }

  (function initTheme() {
    var wanted = null;
    try { wanted = /[?&]theme=(light|dark)\b/.exec(global.location.search); wanted = wanted && wanted[1]; } catch (e) { wanted = null; }
    if (!wanted) { try { wanted = global.localStorage.getItem(THEME_KEY); } catch (e) { wanted = null; } }
    if (wanted === 'light' || wanted === 'dark') { root.setAttribute('data-theme', wanted); }
  })();

  /* ------------------------------------------------------------------ */
  /* Number formatting                                                  */
  /* ------------------------------------------------------------------ */
  var MINUS = '\u2212';
  var fmt = A.fmt = {
    number: function (n, digits) {
      if (!isNum(n)) { return '\u2014'; }
      var d = digits == null ? (Math.abs(n) >= 1000 || n % 1 === 0 ? 0 : 2) : digits;
      return new Intl.NumberFormat(A.locale, { minimumFractionDigits: d, maximumFractionDigits: d }).format(n);
    },
    compact: function (n, digits) {
      if (!isNum(n)) { return '\u2014'; }
      return new Intl.NumberFormat(A.locale, { notation: 'compact', maximumFractionDigits: digits == null ? 1 : digits }).format(n);
    },
    /** 0.123 -> "12.3%" (input is a fraction) */
    percent: function (fraction, digits) {
      if (!isNum(fraction)) { return '\u2014'; }
      return new Intl.NumberFormat(A.locale, { style: 'percent', minimumFractionDigits: digits == null ? 1 : digits, maximumFractionDigits: digits == null ? 1 : digits }).format(fraction);
    },
    /** 12.3 -> "12.3%" (input already in percent) */
    pct: function (value, digits) { return isNum(value) ? fmt.percent(value / 100, digits) : '\u2014'; },
    currency: function (n, code, opts) {
      if (!isNum(n)) { return '\u2014'; }
      var o = { style: 'currency', currency: code || 'USD' };
      opts = opts || {};
      if (opts.compact) { o.notation = 'compact'; o.maximumFractionDigits = opts.digits == null ? 1 : opts.digits; }
      else { o.minimumFractionDigits = o.maximumFractionDigits = opts.digits == null ? (Math.abs(n) >= 1000 ? 0 : 2) : opts.digits; }
      return new Intl.NumberFormat(A.locale, o).format(n);
    },
    bytes: function (n) {
      if (!isNum(n)) { return '\u2014'; }
      var units = ['B', 'KB', 'MB', 'GB', 'TB', 'PB'], i = 0, v = Math.abs(n);
      while (v >= 1024 && i < units.length - 1) { v /= 1024; i++; }
      return (n < 0 ? MINUS : '') + (i === 0 || v >= 100 ? Math.round(v) : v.toFixed(1)) + ' ' + units[i];
    },
    /** milliseconds -> "320 ms", "4.2 s", "3m 05s", "2h 10m" */
    duration: function (ms) {
      if (!isNum(ms)) { return '\u2014'; }
      var a = Math.abs(ms), sign = ms < 0 ? MINUS : '';
      if (a < 1000) { return sign + Math.round(a) + ' ms'; }
      if (a < 60000) { return sign + (a / 1000).toFixed(a < 10000 ? 1 : 0) + ' s'; }
      var m = Math.floor(a / 60000), s = Math.round((a % 60000) / 1000);
      if (a < 3600000) { return sign + m + 'm ' + (s < 10 ? '0' : '') + s + 's'; }
      var h = Math.floor(a / 3600000);
      return sign + h + 'h ' + Math.round((a % 3600000) / 60000) + 'm';
    },
    /** signed change: delta(3.2, 1, '%') -> "+3.2%" */
    delta: function (n, digits, suffix) {
      if (!isNum(n)) { return '\u2014'; }
      var d = digits == null ? 1 : digits;
      var body = new Intl.NumberFormat(A.locale, { minimumFractionDigits: d, maximumFractionDigits: d }).format(Math.abs(n));
      return (n > 0 ? '+' : n < 0 ? MINUS : '') + body + (suffix || '');
    },
    date: function (value, opts) {
      var d = value instanceof Date ? value : new Date(value);
      if (isNaN(d.getTime())) { return '\u2014'; }
      return new Intl.DateTimeFormat(A.locale, opts || { year: 'numeric', month: 'short', day: 'numeric' }).format(d);
    }
  };

  /** Fill <span data-af-format="currency" data-value="1234567" data-digits="0" data-currency="USD">. */
  A.formatAll = function (scope) {
    all('[data-af-format]', scope).forEach(function (el) {
      var kind = el.getAttribute('data-af-format');
      var raw = el.getAttribute('data-value');
      if (raw == null) { raw = el.textContent; }
      var n = Number(String(raw).replace(/,/g, ''));
      var digits = el.hasAttribute('data-digits') ? Number(el.getAttribute('data-digits')) : undefined;
      var text;
      if (kind === 'currency') { text = fmt.currency(n, el.getAttribute('data-currency') || 'USD', { digits: digits, compact: el.hasAttribute('data-compact') }); }
      else if (kind === 'date') { text = fmt.date(raw); }
      else if (kind === 'delta') { text = fmt.delta(n, digits, el.getAttribute('data-suffix') || ''); }
      else if (fmt[kind]) { text = fmt[kind](n, digits); }
      if (text != null) { el.textContent = text; }
    });
  };

  /* ------------------------------------------------------------------ */
  /* Sortable / filterable tables                                       */
  /* ------------------------------------------------------------------ */
  var MONTHS = '(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\\.?';
  var DATE_PATTERNS = [
    /^\d{4}-\d{2}(-\d{2})?([ T]\d{2}:\d{2}(:\d{2})?)?/,
    /^\d{1,2}[\/.]\d{1,2}[\/.]\d{2,4}/,
    new RegExp('^' + MONTHS + '\\s+\\d{1,2},?\\s+\\d{4}', 'i'),
    new RegExp('^\\d{1,2}\\s+' + MONTHS + '\\s+\\d{4}', 'i')
  ];
  var SCALE = { k: 1e3, m: 1e6, b: 1e9, bn: 1e9, t: 1e12, kb: 1e3, mb: 1e6, gb: 1e9, tb: 1e12, ms: 1, s: 1e3, sec: 1e3, min: 6e4, h: 36e5, hr: 36e5, d: 864e5 };
  // A cell is a "number" only when the WHOLE text has a numeric shape: $1,234.5  -3.2%  (45)  1.2M  300 ms  2.5 GB
  var NUM_RE = /^(\(?)\s*([+\-\u2212]?)\s*[$\u20ac\u00a3\u00a5\u20b9]?\s*([+\-\u2212]?)\s*(\d{1,3}(?:[ ,]\d{3})+(?:\.\d+)?|\d+(?:[.,]\d+)?|\.\d+)\s*(%|x|\u00d7|bn|ms|min|sec|hr|kb|mb|gb|tb|pts|pt|pp|[kmbtsdh])?\s*(\)?)$/i;

  /** Parse "1,234.5", "$3.2M", "-4%", "(12)", "300 ms" ... into a number; NaN when the text is not numeric. */
  function parseNumber(text, lenient) {
    var s = String(text == null ? '' : text).replace(/ /g, ' ').trim();
    if (!s || /^(\u2014|\u2013|-|n\/a|na|null|none|tbd)$/i.test(s)) { return NaN; }
    var m = NUM_RE.exec(s), digits, v;
    if (m) {
      digits = m[4];
      if (/^\d{1,3}(?:[ ,]\d{3})+/.test(digits)) { digits = digits.replace(/[ ,]/g, ''); } else { digits = digits.replace(',', '.'); }
      v = parseFloat(digits);
      if (isNaN(v)) { return NaN; }
      if (m[5] && SCALE[m[5].toLowerCase()]) { v *= SCALE[m[5].toLowerCase()]; }
      return (m[1] === '(' || m[2] === '-' || m[2] === '\u2212' || m[3] === '-' || m[3] === '\u2212') ? -v : v;
    }
    if (!lenient) { return NaN; }
    m = /([+\-\u2212]?)\s*(\d[\d,]*(?:\.\d+)?)/.exec(s);        // first number inside free text
    if (!m) { return NaN; }
    v = parseFloat(m[2].replace(/,/g, ''));
    return m[1] === '-' || m[1] === '\u2212' ? -v : v;
  }

  function parseDate(text) {
    var s = String(text == null ? '' : text).trim();
    if (!s) { return NaN; }
    var numeric = /^(\d{1,2})([\/.])(\d{1,2})[\/.](\d{2,4})\b/.exec(s);
    if (numeric) {                       // 24.11.2026 (day first), 11/24/2026 (month first)
      var a = +numeric[1], b = +numeric[3], y = +numeric[4], dayFirst = numeric[2] === '.' || a > 12;
      if (y < 100) { y += 2000; }
      var day = dayFirst ? a : b, month = dayFirst ? b : a;
      if (month < 1 || month > 12 || day < 1 || day > 31) { return NaN; }
      return Date.UTC(y, month - 1, day);
    }
    for (var i = 0; i < DATE_PATTERNS.length; i++) {
      if (DATE_PATTERNS[i].test(s)) { var t = Date.parse(s); return isNaN(t) ? NaN : t; }
    }
    return NaN;
  }

  function cellKey(cell) {
    var explicit = cell.getAttribute('data-sort-value');
    return explicit != null ? explicit : cell.textContent.trim();
  }

  function detectType(rows, col) {
    var sample = [], i, key;
    for (i = 0; i < rows.length && sample.length < 60; i++) {
      var cell = rows[i].cells[col];
      if (!cell) { continue; }
      key = cellKey(cell);
      if (key !== '' && !/^(\u2014|\u2013|-|n\/a|na|null|none)$/i.test(key)) { sample.push(key); }
    }
    if (!sample.length) { return 'text'; }
    var nums = 0, dates = 0;
    sample.forEach(function (k) { if (!isNaN(parseNumber(k, false))) { nums++; } if (!isNaN(parseDate(k))) { dates++; } });
    if (dates / sample.length >= 0.8) { return 'date'; }
    if (nums / sample.length >= 0.8) { return 'number'; }
    return 'text';
  }

  A.parseNumber = parseNumber;   // handy for custom code: Artefactus.parseNumber("$1.2M") -> 1200000
  A.parseDate = parseDate;

  var collator = (typeof Intl !== 'undefined' && Intl.Collator) ? new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' }) : null;

  function sortTable(table, col, dir) {
    var body = table.tBodies[0];
    if (!body) { return; }
    var th = table._afHeads[col];
    var type = th.getAttribute('data-type') || th._afType;
    var rows = Array.prototype.slice.call(body.rows).map(function (row, i) {
      var cell = row.cells[col];
      var key = cell ? cellKey(cell) : '';
      var value = key;
      if (type === 'number') { value = parseNumber(key, true); }
      else if (type === 'date') { value = parseDate(key); }
      var empty = type === 'text' ? key === '' : isNaN(value);
      return { row: row, index: i, value: value, empty: empty };
    });
    var sign = dir === 'asc' ? 1 : -1;
    rows.sort(function (a, b) {
      if (a.empty !== b.empty) { return a.empty ? 1 : -1; }       // empty cells always last
      if (!a.empty) {
        var c = type === 'text' ? (collator ? collator.compare(a.value, b.value) : (a.value < b.value ? -1 : a.value > b.value ? 1 : 0)) : a.value - b.value;
        if (c !== 0) { return c * sign; }
      }
      return a.index - b.index;                                       // stable
    });
    var frag = doc.createDocumentFragment();
    rows.forEach(function (r) { frag.appendChild(r.row); });
    body.appendChild(frag);
    table._afHeads.forEach(function (h, i) {
      var active = i === col;
      h.setAttribute('aria-sort', active ? (dir === 'asc' ? 'ascending' : 'descending') : 'none');
      if (h._afArrow) { h._afArrow.textContent = active ? (dir === 'asc' ? '\u25b2' : '\u25bc') : ''; }
    });
    table._afSort = { col: col, dir: dir };
    restripe(table);
    table.dispatchEvent(new CustomEvent('af:sorted', { detail: { column: col, direction: dir } }));
  }

  function restripe(table) {
    var n = 0;
    Array.prototype.forEach.call(table.tBodies[0] ? table.tBodies[0].rows : [], function (row) {
      if (row.hidden) { row.classList.remove('af-alt'); return; }
      row.classList.toggle('af-alt', n++ % 2 === 1);
    });
  }

  function applyFilters(table) {
    var body = table.tBodies[0];
    if (!body) { return; }
    var shown = 0, total = body.rows.length;
    Array.prototype.forEach.call(body.rows, function (row) {
      var visible = true;
      for (var i = 0; i < table._afFilters.length && visible; i++) { visible = table._afFilters[i](row); }
      row.hidden = !visible;
      if (visible) { shown++; }
    });
    restripe(table);
    var id = table.id;
    if (id) {
      all('[data-af-count="#' + id + '"]').forEach(function (el) { el.textContent = shown + ' of ' + total + ' rows'; });
    }
    table.dispatchEvent(new CustomEvent('af:filtered', { detail: { shown: shown, total: total } }));
  }

  function bindFilters(table) {
    if (!table.id) { return; }
    var sel = '[data-af-filter="#' + table.id + '"]';
    all(sel).forEach(function (control) {
      if (control._afBound) { return; }
      control._afBound = true;
      var colAttr = control.getAttribute('data-af-filter-col');
      var predicate;
      if (colAttr != null && colAttr !== '') {
        var col = Number(colAttr);
        predicate = function (row) {
          var v = control.value;
          if (v === '' || v === '*') { return true; }
          var cell = row.cells[col];
          return !!cell && cellKey(cell).toLowerCase() === v.toLowerCase();
        };
      } else {
        predicate = function (row) {
          var terms = control.value.toLowerCase().split(/\s+/).filter(Boolean);
          if (!terms.length) { return true; }
          var text = row.textContent.toLowerCase();
          return terms.every(function (t) { return text.indexOf(t) >= 0; });
        };
      }
      table._afFilters.push(predicate);
      control.addEventListener('input', function () { applyFilters(table); });
      control.addEventListener('change', function () { applyFilters(table); });
    });
    applyFilters(table);
  }

  function initTable(table) {
    if (table.getAttribute('data-af-ready')) { return; }
    var body = table.tBodies[0];
    var headRow = table.tHead && table.tHead.rows[table.tHead.rows.length - 1];
    table._afFilters = [];
    if (body && body.rows.length) {
      // number/date columns: right-align numbers automatically
      if (headRow) {
        table._afHeads = Array.prototype.slice.call(headRow.cells);
        table._afHeads.forEach(function (th, i) {
          th._afType = detectType(body.rows, i);
          var declared = th.getAttribute('data-type');
          var type = declared || th._afType;
          if (type === 'number') {
            th.classList.add('num');
            Array.prototype.forEach.call(body.rows, function (r) { if (r.cells[i]) { r.cells[i].classList.add('num'); } });
          }
        });
      }
    }
    if (table.hasAttribute('data-sortable') && headRow) {
      table._afHeads.forEach(function (th, col) {
        if (th.hasAttribute('data-nosort') || th.getAttribute('data-sortable') === 'false') { th.setAttribute('data-nosort', ''); return; }
        th.tabIndex = 0;
        th.setAttribute('aria-sort', 'none');
        var arrow = doc.createElement('span');
        arrow.className = 'af-sort';
        arrow.setAttribute('aria-hidden', 'true');
        if ((th.getAttribute('data-type') || th._afType) === 'number') { th.insertBefore(arrow, th.firstChild); }
        else { th.appendChild(arrow); }
        th._afArrow = arrow;
        var handler = function () {
          var cur = table._afSort;
          var type = th.getAttribute('data-type') || th._afType;
          var first = th.getAttribute('data-sort-first') || (type === 'text' ? 'asc' : 'desc');
          var dir = cur && cur.col === col ? (cur.dir === 'asc' ? 'desc' : 'asc') : first;
          sortTable(table, col, dir);
        };
        th.addEventListener('click', handler);
        th.addEventListener('keydown', function (e) { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); handler(); } });
      });
    }
    table.setAttribute('data-af-ready', '1');
    if (body) { restripe(table); }
    bindFilters(table);
    var def = table.getAttribute('data-sort-default');
    if (def && table.hasAttribute('data-sortable') && table._afHeads) {
      var parts = String(def).split(':');
      var col = parseInt(parts[0], 10);
      if (!isNaN(col) && table._afHeads[col] && !table._afHeads[col].hasAttribute('data-nosort')) {
        var type = table._afHeads[col].getAttribute('data-type') || table._afHeads[col]._afType;
        var dir = parts[1] === 'asc' || parts[1] === 'desc' ? parts[1] : (type === 'text' ? 'asc' : 'desc');
        sortTable(table, col, dir);
      }
    }
  }

  /** Make every <table data-sortable> sortable and bind data-af-filter controls. Safe to call again. */
  A.initTables = function (scope) {
    all('table[data-sortable], table[data-af-table]', scope).forEach(initTable);
  };
  A.sortTable = function (table, col, dir) { initTable(table); sortTable(table, col, dir || 'asc'); };

  function csvCell(v) { v = String(v).replace(/\s+/g, ' ').trim(); return /[",\n]/.test(v) ? '"' + v.replace(/"/g, '""') + '"' : v; }
  /** CSV text of the table; visible rows only unless {all:true}. */
  A.tableToCsv = function (table, opts) {
    var lines = [];
    var head = table.tHead && table.tHead.rows[table.tHead.rows.length - 1];
    if (head) { lines.push(Array.prototype.map.call(head.cells, function (c) { return csvCell(c.textContent.replace(/[\u25b2\u25bc]/g, '')); }).join(',')); }
    Array.prototype.forEach.call(table.tBodies[0] ? table.tBodies[0].rows : [], function (row) {
      if (row.hidden && !(opts && opts.all)) { return; }
      lines.push(Array.prototype.map.call(row.cells, function (c) { return csvCell(c.textContent); }).join(','));
    });
    return lines.join('\n');
  };

  /** Copy text to the clipboard (falls back to execCommand in sandboxed frames). Returns a Promise<boolean>. */
  A.copyText = function (text) {
    function fallback() {
      var ta = doc.createElement('textarea');
      ta.value = text; ta.setAttribute('readonly', ''); ta.style.cssText = 'position:fixed;top:-1000px;opacity:0';
      doc.body.appendChild(ta); ta.select();
      var ok = false;
      try { ok = doc.execCommand('copy'); } catch (e) { ok = false; }
      doc.body.removeChild(ta);
      return ok;
    }
    if (global.navigator.clipboard && global.navigator.clipboard.writeText) {
      return global.navigator.clipboard.writeText(text).then(function () { return true; }, function () { return fallback(); });
    }
    return Promise.resolve(fallback());
  };

  function bindCopyButtons() {
    all('[data-af-copy-csv]').forEach(function (btn) {
      if (btn._afBound) { return; }
      btn._afBound = true;
      btn.addEventListener('click', function () {
        var table = one(btn.getAttribute('data-af-copy-csv'));
        if (!table) { return; }
        var label = btn.textContent;
        A.copyText(A.tableToCsv(table)).then(function (ok) {
          btn.textContent = ok ? 'Copied' : 'Copy failed';
          global.setTimeout(function () { btn.textContent = label; }, 1500);
        });
      });
    });
  }

  /* ------------------------------------------------------------------ */
  /* Sparklines (inline SVG, no library)                                */
  /* ------------------------------------------------------------------ */
  /** Artefactus.spark([3,5,4,8], {width:120, height:32, fill:true}) -> SVG string (stroke = currentColor). */
  A.spark = function (values, opts) {
    opts = opts || {};
    var w = opts.width || 120, h = opts.height || 32, pad = 2;
    var v = (values || []).map(Number).filter(isNum);
    if (v.length < 2) { return ''; }
    var min = Math.min.apply(null, v), max = Math.max.apply(null, v), span = max - min || 1;
    var pts = v.map(function (n, i) {
      return [pad + (i * (w - 2 * pad)) / (v.length - 1), pad + (h - 2 * pad) * (1 - (n - min) / span)];
    });
    var line = pts.map(function (p, i) { return (i ? 'L' : 'M') + p[0].toFixed(1) + ' ' + p[1].toFixed(1); }).join(' ');
    var last = pts[pts.length - 1];
    var area = opts.fill === false ? '' : '<path d="' + line + ' L' + last[0].toFixed(1) + ' ' + (h - pad) + ' L' + pts[0][0].toFixed(1) + ' ' + (h - pad) + ' Z" fill="currentColor" opacity="0.12"/>';
    return '<svg viewBox="0 0 ' + w + ' ' + h + '" preserveAspectRatio="none" role="img" aria-label="' + (opts.label || 'trend') + '">' + area +
      '<path d="' + line + '" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" vector-effect="non-scaling-stroke"/>' +
      '<circle cx="' + last[0].toFixed(1) + '" cy="' + last[1].toFixed(1) + '" r="2.4" fill="currentColor"/></svg>';
  };
  function renderSparks(scope) {
    all('[data-af-spark]', scope).forEach(function (el) {
      var values = el.getAttribute('data-af-spark').split(/[\s,;]+/).filter(Boolean);
      el.innerHTML = A.spark(values, { label: el.getAttribute('data-af-label') || 'trend' });
    });
  }

  /* ------------------------------------------------------------------ */
  /* Chart.js theme helper                                              */
  /* ------------------------------------------------------------------ */
  var chart = A.chart = {};
  var AREA_ALPHA = '26'; // hex alpha for area fills

  function toRgba(color, alpha) {
    var m = /^#([0-9a-f]{6})$/i.exec(color);
    if (m) { var n = parseInt(m[1], 16); return 'rgba(' + (n >> 16) + ',' + ((n >> 8) & 255) + ',' + (n & 255) + ',' + alpha + ')'; }
    return color;
  }

  /** The 8 categorical colours of the current theme (read from the --af-c1..8 CSS variables). */
  chart.palette = function () {
    var out = [];
    for (var i = 1; i <= 8; i++) { out.push(css('--af-c' + i) || '#0072b2'); }
    return out;
  };
  chart.colors = function () {
    return { text: css('--af-text'), text2: css('--af-text-2'), muted: css('--af-muted'), grid: css('--af-grid'), surface: css('--af-surface'), border: css('--af-border'), font: css('--af-font') };
  };

  /** Chart.js axis tick callback: ticks: { callback: Artefactus.chart.axisFormat('compact') } */
  chart.axisFormat = function (kind, arg) {
    return function (value) {
      if (kind === 'currency') {
        var big = Math.abs(value) >= 10000;
        return fmt.currency(value, arg || 'USD', { compact: big, digits: big ? 1 : (value % 1 === 0 ? 0 : 2) });
      }
      if (kind === 'percent') { return fmt.percent(value, 0); }
      if (kind === 'pct') { return fmt.pct(value, 0); }
      if (kind === 'bytes') { return fmt.bytes(value); }
      if (kind === 'duration') { return fmt.duration(value); }
      return fmt.compact(value, 1);
    };
  };

  var lastApplied = null;

  /** Set Chart.defaults from the current theme. Called automatically by create() and refresh(). */
  chart.apply = function (C) {
    C = C || global.Chart;
    if (!C) { return false; }
    var c = chart.colors(), d = C.defaults;
    lastApplied = c;
    d.font.family = c.font;
    d.font.size = 12;
    d.color = c.muted;
    d.borderColor = c.grid;
    d.responsive = true;
    d.maintainAspectRatio = false;
    d.animation = global.matchMedia && global.matchMedia('(prefers-reduced-motion: reduce)').matches ? false : { duration: 450 };
    d.interaction = { mode: 'nearest', intersect: false, axis: 'x' };
    d.plugins.legend.position = 'bottom';
    d.plugins.legend.labels.usePointStyle = true;
    d.plugins.legend.labels.boxWidth = 8;
    d.plugins.legend.labels.boxHeight = 8;
    d.plugins.legend.labels.padding = 16;
    d.plugins.legend.labels.color = c.text2;
    d.plugins.tooltip.backgroundColor = c.surface;
    d.plugins.tooltip.titleColor = c.text;
    d.plugins.tooltip.bodyColor = c.text2;
    d.plugins.tooltip.borderColor = c.border;
    d.plugins.tooltip.borderWidth = 1;
    d.plugins.tooltip.padding = 10;
    d.plugins.tooltip.cornerRadius = 8;
    d.plugins.tooltip.usePointStyle = true;
    d.plugins.tooltip.boxPadding = 4;
    d.plugins.title.color = c.text;
    d.elements.line.tension = 0.3;
    d.elements.line.borderWidth = 2.2;
    d.elements.point.radius = 0;
    d.elements.point.hoverRadius = 5;
    d.elements.point.hitRadius = 10;
    d.elements.bar.borderRadius = 4;
    d.elements.bar.borderSkipped = false;
    d.elements.arc.borderWidth = 2;
    d.elements.arc.borderColor = c.surface;
    if (d.scale) {
      // grid, border and tick colours are routed to Chart.defaults.borderColor / .color, so they must NOT be set
      // as literals here: literals are copied into every chart at creation and would not follow a theme change
      d.scale.grid.tickColor = 'transparent';
      d.scale.border.display = false;
      d.scale.ticks.padding = 6;
    }
    return true;
  };

  function colorize(config, pal, surface) {
    var type = config.type;
    var sets = (config.data && config.data.datasets) || [];
    sets.forEach(function (ds, i) {
      var dsType = ds.type || type;
      var color = pal[i % pal.length];
      var auto = ds._afAuto || {};
      var multi = dsType === 'pie' || dsType === 'doughnut' || dsType === 'polarArea';
      if (multi) {
        if (ds.backgroundColor == null || auto.bg) {
          var n = (config.data.labels || ds.data || []).length;
          var arr = [];
          for (var k = 0; k < n; k++) { arr.push(pal[k % pal.length]); }
          ds.backgroundColor = arr; auto.bg = true;
        }
        if (ds.borderColor == null || auto.border) { ds.borderColor = surface; auto.border = true; }
      } else if (dsType === 'line' || dsType === 'radar') {
        if (ds.borderColor == null || auto.border) { ds.borderColor = color; auto.border = true; }
        if (ds.backgroundColor == null || auto.bg) { ds.backgroundColor = toRgba(color, 0.14); auto.bg = true; }
        if (ds.pointBackgroundColor == null || auto.pointBg) { ds.pointBackgroundColor = color; auto.pointBg = true; }
      } else if (dsType === 'scatter' || dsType === 'bubble') {
        if (ds.borderColor == null || auto.border) { ds.borderColor = color; auto.border = true; }
        if (ds.backgroundColor == null || auto.bg) { ds.backgroundColor = toRgba(color, 0.55); auto.bg = true; }
      } else { // bar and others
        if (ds.backgroundColor == null || auto.bg) { ds.backgroundColor = color; auto.bg = true; }
        if (ds.borderColor == null || auto.border) { ds.borderColor = 'transparent'; auto.border = true; }
      }
      ds._afAuto = auto;
    });
  }

  /**
   * Artefactus.chart.create(canvasOrId, type, data, options)  or  create(canvasOrId, {type, data, options})
   * Applies the theme, colours datasets from the palette (unless colours are given) and returns the Chart.
   */
  chart.create = function (target, type, data, options) {
    var C = global.Chart;
    if (!C) { throw new Error('Chart.js is not loaded: add <script src="/_kit/artefactus/chart.umd.min.js"></script> first'); }
    var el = typeof target === 'string' ? doc.getElementById(target.replace(/^#/, '')) : target;
    if (!el) { throw new Error('Canvas not found: ' + target); }
    var config = (type && typeof type === 'object') ? type : { type: type, data: data, options: options || {} };
    chart.apply(C);
    var c = chart.colors();
    colorize(config, chart.palette(), c.surface);
    config.options = config.options || {};
    var inst = new C(el, config);
    inst._afType = config.type;
    return inst;
  };

  /** Re-read the theme and recolour all charts (called automatically when the theme changes). */
  chart.refresh = function () {
    var C = global.Chart;
    if (!C || !C.instances) { return; }
    var prev = lastApplied;
    chart.apply(C);
    var now = lastApplied;
    var pal = chart.palette(), surface = now.surface;
    // scale colours are copied into each chart when it is created, so swap the ones that still hold the old theme colour
    function swap(obj, key, from, to) { if (obj && from && obj[key] === from) { obj[key] = to; } }
    Object.keys(C.instances).forEach(function (id) {
      var inst = C.instances[id];
      if (!inst || !inst.config) { return; }
      colorize({ type: inst.config.type, data: inst.config.data }, pal, surface);
      var scales = inst.options && inst.options.scales;
      if (scales && prev) {
        Object.keys(scales).forEach(function (sid) {
          var s = scales[sid];
          if (!s) { return; }
          swap(s.grid, 'color', prev.grid, now.grid);
          swap(s.border, 'color', prev.grid, now.grid);
          swap(s.ticks, 'color', prev.muted, now.muted);
          swap(s.title, 'color', prev.muted, now.muted);
        });
      }
      try { inst.update('none'); } catch (e) { /* chart may be destroyed */ }
    });
  };

  /* ------------------------------------------------------------------ */
  /* Init                                                               */
  /* ------------------------------------------------------------------ */
  function init() {
    A.formatAll();
    renderSparks();
    A.initTables();
    bindCopyButtons();
    all('[data-af-theme-toggle]').forEach(function (b) {
      b.addEventListener('click', theme.toggle);
    });
    refreshToggles();
  }

  if (global.matchMedia) {
    var mq = global.matchMedia('(prefers-color-scheme: dark)');
    var onChange = function () { if (!root.getAttribute('data-theme')) { refreshToggles(); chart.refresh(); } };
    if (mq.addEventListener) { mq.addEventListener('change', onChange); } else if (mq.addListener) { mq.addListener(onChange); }
  }

  if (doc.readyState === 'loading') { doc.addEventListener('DOMContentLoaded', init); } else { init(); }
})(window);
