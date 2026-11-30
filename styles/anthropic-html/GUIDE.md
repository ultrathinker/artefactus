# Anthropic HTML examples (style pack)

- What it is: twelve of the twenty example pages from "The unreasonable effectiveness of HTML", a gallery of standalone
  HTML pages an agent produced instead of a wall of markdown. Warm paper-and-ink look: ivory background, slate text,
  clay accent, serif headings, monospace labels, thin rounded panels.
- Origin: https://github.com/anthropics/html-effectiveness (companion site: https://thariqs.github.io/html-effectiveness/)
- License: MIT, Copyright (c) 2026 Anthropic PBC (full text in `LICENSE`). All sample products, people and figures in the
  pages are fictional ("Acme").
- Changes made by Artefactus: the template files are verbatim copies except that a `<meta name="description">` line was
  added after `<title>`. Eight further examples (animation sandbox, clickable flow, slide deck, SVG figure sheet, component
  variants, visual-design directions, feature-flag editor, prompt tuner) were left out; see the source repository.

## What the original says

Each example is a single, self-contained `.html` file: no build step, no dependencies. Every example must stay a
**single, self-contained file with no external runtime dependencies**, and all sample data must be fictional and obviously
illustrative. The pages are grouped by the kind of work they replace, and the principle behind all of them is that a
document you would skim becomes one you actually read when it uses layout, colour and interaction.

Per category (from the gallery index):

- **Exploration and planning.** When you are not sure what you want yet, lay several directions next to each other so
  the reader can point at one, instead of three sequential walls of text. Once a direction is picked, turn it into a plan
  the implementer can actually read: milestones on a timeline, a data-flow diagram, inline mockups, the risky code, and a
  risk table.
- **Code review and understanding.** Diffs and call graphs are spatial information; markdown flattens them. Render the
  change as an annotated diff (margin notes, severity tags, jump links), draw the module as boxes and arrows with the hot
  path highlighted, and write the PR description reviewers actually want: motivation, before and after, a file-by-file
  tour with the why, and where to focus the review.
- **Design.** HTML is the medium a design system ships in. Tokens become swatches, components become contact sheets, and
  the artifact can be fed straight back into the next prompt.
- **Diagrams.** Inline SVG gives the agent a real pen. Draw the process as a real flowchart where clicking a step shows
  what runs, timings and failure paths.
- **Research and learning.** An explainer with collapsible sections, tabbed code samples and a glossary in the margin reads
  very differently from the same words dumped linearly. Open with a TL;DR box; add a live demo when the concept is
  spatial or stateful (a ring you can add nodes to teaches more than five paragraphs).
- **Reports.** Recurring documents (status updates, post-mortems) benefit most from a bit of structure and colour. A small
  chart and a coloured timeline turn something people skim into something they read.
- **Custom editing interfaces.** For things that are hard to describe in a text box (triage 30 tickets, toggle flags), build
  a throwaway editor and always end with an export button that turns whatever you did in the UI back into text you can
  paste into the agent or commit.

## The shared look (copy it when you adapt a template)

Tokens used by every page (defined on `:root`):

```css
--ivory:#FAF9F5; --slate:#141413; --clay:#D97757; --oat:#E3DACC; --olive:#788C5D; --rust:#B04A3F;
--gray-100:#F0EEE6; --gray-300:#D1CFC5; --gray-500:#87867F; --gray-700:#3D3D3A; --white:#FFFFFF;
--serif: ui-serif, Georgia, serif;  --sans: system-ui, -apple-system, sans-serif;
--mono: ui-monospace, 'SF Mono', Menlo, monospace;
--radius-panel: 12px;  --border: 1.5px solid var(--gray-300);
```

- Page: `max-width` about 860 px (wider for side-by-side layouts), body 15 px / 1.6 in the sans stack, generous top padding.
- Headings in the serif face at regular weight; small labels, file paths and numbers in the monospace face, uppercase with
  letter spacing; secondary text in `--gray-500`.
- Panels: white, `1.5px` gray border, 12 px radius. Accent only where it carries meaning (clay for the point, olive for
  good or done, rust for bad or blocked, oat for soft callouts).
- Dark code blocks (slate background) for snippets; diff lines coloured add/remove with severity tags worded as well as coloured.
- The pages ship in light only. When you adapt one for Artefactus, add a dark variant: redefine the tokens inside
  `@media (prefers-color-scheme: dark) { :root { ... } }` (ivory and slate swap roles, clay lifts slightly).

## Templates

| name | what it is |
|---|---|
| `code-approaches` | three approaches side by side with pro/con tables and metrics, ends with a recommendation |
| `code-review` | annotated diff with margin notes and severity tags |
| `module-map` | boxes-and-arrows map of a module with the hot path, entry points and a call-stack walkthrough |
| `design-system` | colour, type and spacing tokens as copyable swatches |
| `status-report` | weekly status: stat tiles, shipped, at risk, throughput chart |
| `incident-report` | post-mortem with minute-by-minute timeline, log excerpts and action items |
| `flowchart` | clickable deploy-pipeline flowchart in inline SVG |
| `feature-explainer` | how a feature works: TL;DR, collapsible steps, tabbed config, FAQ |
| `concept-explainer` | interactive explainer with a live ring, comparison table and margin glossary |
| `implementation-plan` | milestones, data flow, mockups, risky code and a risk table |
| `pr-writeup` | author-side PR description with before/after and a file tour |
| `triage-board` | drag-and-drop ticket board with markdown export |

Pick the closest template, read it fully, replace the content, keep the structure and the export buttons.

## Using this style in Artefactus

- Publish one self-contained `index.html` (or a folder with `index.html` and relative paths). Keep `<title>` and add
  `<meta name="description" content="...">` (the templates already have one).
- No `file://` links and no absolute disk paths. Scripts only from `cdnjs.cloudflare.com`, `cdn.jsdelivr.net`,
  `unpkg.com` or `/_kit/`; these pages need none, which is part of their charm.
- Data goes inside the page. Editors export to clipboard text; also reveal the text in a `<textarea>` in case the
  clipboard is blocked.
- Replace the fictional content completely: no "Acme", no lorem text, real numbers only.
