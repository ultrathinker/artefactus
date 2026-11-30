# The palette of Artefactus

The window is a warm grey wall lit from the upper left. White tiles stand off the wall and cast soft shadows to the right.
Every colour of the application belongs to one of the groups below; the resource keys live in
`src/Artefactus.Desktop/App.axaml`.

## Groups

| Group | Colours | Resource keys | Use it for | Do not use it for |
|---|---|---|---|---|
| Wall | `#DDDCD7` (lit) → `#D2D0CA` → `#BBB7AF` (far edge) | `WindowBg`, `PaneBg` | The background of every window. | Panels, fields or text blocks. |
| Paper | `#E8E6E1` | `SurfaceBg` | Panels that hold controls: the empty page panel, sections of the settings. | The feed cards (they are brighter). |
| Slate | `#262522` (nearly black); inside: text `#F4F2EE` / `#CBC7BF` / `#A29E96`, chips and fields `#3A3834`, moss `#8CC4A2` | the `Dark` dictionary of `App.axaml` | The two header panels (the search panel on the left, the header of the shown artifact and of the styles gallery on the right): they ask for the dark variant, so every colour inside them comes from the dark side. | Large areas or the wall. |
| Card | `#FFFFFF` → `#F3F2EE`; fields `#FAF9F7` | `CardBg`, `CardHover`, `CardSelected`, `InputBg`, `IconChecked` | The feed tiles and the fields that stand directly on the wall (the search pill, the filter pickers). The brightest things in the window. | Large areas: white is kept for what the eye should find first. |
| Stone | `#DAD7D0`, hover `#CDC9C1`, soft `#DFDCD6`, line `#D4D1CA`, border `#CFCBC4` | `ChipBg`, `ChipHover`, `FieldBg`, `AccentSoft`, `Divider`, `InputBorder` | Chips, plain buttons and soft fields that sit on paper; dividers. | Anything on the wall without a shadow: the contrast is too low. |
| Ink | `#1B1A18` main, `#66635D` dim, `#98948B` faint | `TextMain`, `TextDim`, `TextFaint`, `Accent`, `BadgeBg`, `ChipText`, `DraftText` | Text. The main button and the version badge are ink with white text (`AccentText`, `BadgeText`). | Selection and focus (that is moss). |
| Moss | `#6FA886` (a 1.5 ring with a soft grey glow), soft `#E1ECE4` | `Select`, `SelectSoft`, `CardSelectedBorder`, the accent of the Fluent theme | The selected card, the focused field, check boxes, switches and other switched-on states. | Text on paper smaller than 12 points; decoration. |
| Shade | `#3E3327` with alpha `0x4A`–`0x8A`; contact shadows black with alpha `0x1F`–`0x33` | written in the styles and in `CardView` | Every shadow. Shadows fall to the right and down, because the light is at the upper left. | Borders or text. |
| Signal | danger `#B3261E`, ok `#2F7D4F`, notice `#F2E6C4` with text `#6B4A00` | `DangerText`, `OkText`, `NoticeBg`, `NoticeText` | Errors, confirmations and the notice line. | Decoration. |

The toast is separate: a near-black card (`ToastBg` `#141415`) with a green mark (`ToastAccent` `#30D158`), because it appears
over other applications, not on the wall.

## Rules

1. Three levels of brightness, from the back to the front: wall, paper, card. A thing closer to the viewer is brighter.
2. One light, at the upper left. Shadows go to the right and down; the lower a card stands in the feed, the longer its shadow.
3. Ink is for reading and for the one main action; moss is for "this one is chosen" and "this is on". They do not swap.
4. Greys are warm (a little yellow-brown), never blue-grey: `#D2D0CA`, not `#D0D2D6`.
5. Signal colours appear only with a meaning: an error, a success, a notice.

## Shadows

| Where | Shadow |
|---|---|
| Feed card on the wall | Drawn by `FeedShadowLayer` under the whole list: offset 16–54 to the right and 9–24 down, blur 44–80, spread 3, `#3E3327` at alpha `0x8A`; longer for cards lower in the feed and for the card under the pointer. A small contact shadow (2, 2, blur 6) stays on the card. |
| Header panel (slate, a little higher than the cards) | `34 12 48 -2 #8A3E3327, 2 2 6 0 #33241C14` (set off to the right, so the left end, towards the light, has no shadow) |
| Paper panel | `12 14 40 0 #4A3E3327, 1 2 4 0 #1F000000` |
| Search pill | `6 7 18 0 #4A3E3327, 1 1 3 0 #26000000` |
| Filter pickers | `4 5 14 0 #403E3327, 0 1 2 0 #1F000000` |

## Scroll bars

One scroll bar everywhere, in the window (`ScrollBar` styles in `App.axaml`) and in the pages (`WebView2Hardening.ScrollBarCss`):
10 wide, a thumb of 6 with round ends on a clear track, no arrows, no widening under the pointer. Thumb `#BBB7AF`
(`ScrollThumb`), under the pointer `#98948B` (`ScrollThumbHover`), dragged `#66635D` (`ScrollThumbPressed`).
