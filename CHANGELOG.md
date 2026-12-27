# Changelog

All notable changes to Artefactus are written down here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), the versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.42] - 2026-12-27

### Fixed
- An artifact that an agent created and showed at once could stand in the feed twice: the upper card selected and with
  its picture, the lower one without a picture and marked unread, until the feed was loaded again. The feed asked the
  store for the artifact to show, the publication was applied while that read was under way, and a second card was
  put in. The card that is there by then is selected now, and the feed cannot hold two cards of one artifact at all.

## [0.1.41] - 2026-11-30

### Added
- The program can update itself. Settings > About has "Check for updates": it reads the releases of the project on
  GitHub and, when there is a newer version, "Download and install" fetches the package, checks it, puts it in place
  and starts the program again as it was (with its window or in the tray, on the same data folder). Nothing is asked
  of the network before the button is pressed. `Artefactus.exe --update` does the same from the command line; a
  running copy does the update and starts again. A copy that was not set up by the installer says so.
- LICENSE and NOTICE are installed with the program (folder licenses).

## [0.1.40] - 2026-11-27

### Added
- The question before an old version is deleted has a tick box, "Delete all N old versions, keep only the current vM":
  ticked, every version but the current one goes at once (also the lines of versions retention had emptied). It is
  offered when the artifact has more than one old version; the current version and the working folder are not touched.

### Changed
- The small delete-version button hangs on the lower right corner of the version picker, not on the lower left one.

## [0.1.39] - 2026-11-27

### Added
- The big word and the short text of a card are written by the author of the artifact. `create_artifact` and
  `import_path` require `headline` (1-2 words, 2-16 characters: the subject) and `description` (2 or 3 sentences,
  90-160 characters); `update_artifact` changes them. A text the card would cut is refused with a hint how to write
  it (CardCopy). The limits are measured with the fonts of the window: docs/card-text.md. `get_artifact` and
  `list_artifacts` return `headline`, the search looks into it. Before, the card took the first word of the title
  ("How" for "How to connect payments"); it still does for an artifact without a headline.
- The owner can delete one version: a small button on the lower left corner of the version picker, after a question.
  An older version simply goes (its zip and thumbnails); deleting the current version takes the artifact back to the
  version before it (its files, its place in the feed), keeping changes in the working folder nobody published. The
  only stored version cannot be deleted. The number of a deleted version is never used again.

### Changed
- The question before the whole artifact goes to the trash says so: "Do you really want to delete the artifact ...?".
- Database schema 2: `artifacts.headline`, `versions.deleted_at`. The file is copied to backups\ before the upgrade.

### Fixed
- The field that renames an artifact had no left edge: it reached 8 px out of the box of the title, and that box cuts
  off what reaches out of it. Now the title and the field fill the same box; renaming does not change the height of
  the header either, so the page under it stays where it is.
- The feed took a card with a lower version for an outdated answer and ignored it; a version going back is news now.

## [0.1.38] - 2026-11-27

### Fixed
- The program ended when its window was brought back from the taskbar after the owner had used the keyboard inside a
  page (a game). Root cause: the browser of a page (WebView2) refuses the keyboard while the window is minimized
  (0x80070057), the web view control of Avalonia hands the keyboard over without a guard in two places, and an exception
  inside a window procedure called by Windows ends the process. Now the web view is not focusable for Avalonia and the
  application hands the keyboard over itself (PageKeyboard) with a call that answers with a result code: the page keeps
  the keyboard across Alt+Tab and across minimizing, and gets it when the window is back.

### Added
- The program does not end because of an error any more; the error is written to the log and the program goes on
  (CrashGuard): a firewall around every window procedure, the queue of the window thread, a message loop that is
  entered again, errors on other threads (.NET unhandled exception handler). For what no code can catch inside the
  process (a crash in native code, a stack overflow) Windows is asked to start the program again as it was, and the
  place of the owner (artifact, scroll) is saved while the window is open, not only when it closes.
- The page's browser is looked after: a page process that ended or hangs is loaded again, a browser that ended is
  replaced by a new one showing the same page.
- Full screen for the shown page: F11 (also while the page has the keyboard) or the button in the header; no title
  bar, feed, panels or margins, over the taskbar. A faint round button at the top right, F11 or Esc lead back.

### Changed
- The window is restored from the taskbar as it was (maximized stays maximized) when it is shown from the tray.
- A press on the title bar (moving, minimizing, maximizing the window) no longer takes the keyboard from the page; a
  press on the window's own content still does.
- One failed request of a second start or one failed file event no longer stops the listener behind it.

## [0.1.37] - 2026-11-27

### Changed
- A simpler logo (variant 18): the app window with its dark title bar and two dark header panels, a pink and a yellow
  card on the left and a teal page on the right, as plain shapes without small details. Same files and sizes as 0.1.35.

## [0.1.36] - 2026-11-27

### Fixed
- A card's thumbnail could be dark while the page itself is light: the window always shows pages in the light theme,
  but the hidden Edge that takes thumbnails followed the dark Windows theme (pages on the house style kit switch with
  prefers-color-scheme). Thumbnails are now taken in the light theme too, and the ones taken before are taken again
  over the old files (thumbs/look.txt keeps when the new look began).

## [0.1.35] - 2026-11-27

### Changed
- New logo (variant 11): the tile is the app window in miniature - its dark title bar, the two dark header panels, two
  identical grey-framed cards on the left and the shown page with a growing bar chart on the right. Used for the
  program file, the installer, the taskbar, the window, the title bar and the tray; 20 to 32 pixels use a simpler
  drawing (assets/icon/artefactus-small.svg) and 16 pixels its own pixel-grid drawing (artefactus-16.svg).

## [0.1.34] - 2026-11-27

### Fixed
- show_artifact scrolls the page also when the window was in the tray: the place waits for the browser to come back
  and the page to load, instead of giving up at once.

## [0.1.33] - 2026-11-27

### Added
- MCP tool show_artifact: an agent brings the Artefactus window to the front on one artifact (selected in the feed, the
  feed scrolled to it, its page shown) and can scroll the page to an element (CSS selector or id), a text or an offset;
  the place is outlined in moss for a moment. The server instructions ask agents to use it to show their work.

## [0.1.32] - 2026-11-27

### Fixed
- 0.1.31 did not start: the guard for window errors touched the UI dispatcher before the platform was set up. It
  is hooked after setup now.

## [0.1.31] - 2026-11-27

### Fixed
- The program ended when an agent published a new version of the selected artifact while the feed was scrolled far
  down: the card moved to the top and the list scrolled to it in the same layout pass, which made the virtualizing panel
  throw "Invalid Arrange rectangle". The list now scrolls to the card after the layout has caught up.
- An error while drawing the window or handling a click is logged and the program goes on, instead of ending it.
- Restoring the feed's scroll at start gives up after 15 seconds or when the whole feed is loaded, instead of pulling
  the feed down for as long as the saved place is out of reach.

## [0.1.30] - 2026-11-27

### Changed
- The round buttons over the feed (back to the top, show the panels) have a thin white ring just inside their edge,
  so they show on a dark card too.

## [0.1.29] - 2026-11-27

### Fixed
- The rename field no longer slides under the copy-id button: the title keeps room for the field's frame.

## [0.1.28] - 2026-11-27

### Added
- A double click on an empty place of either header panel hides both: the cards and the page move up to the margin the
  page keeps at the bottom, so there is more room to look at an artifact. A round slate menu button at the top left of
  the feed brings the panels back (so does Ctrl+F); the back-to-top ball moves up level with it, at the top right. The choice is remembered for the next start.

## [0.1.27] - 2026-11-27

### Added
- Every line that shows up in the panels (the result of an action under the header, for example "Artifact ID copied
  ...: <id>" with the ID itself, the blocked-page notice, the import line and the store problem line on the left) can
  be selected and copied with the mouse and has a small round close button whose rim fills clockwise in 7 seconds;
  then the line closes by itself and the panel is back to its height.

## [0.1.26] - 2026-11-27

### Added
- A button before the title of the shown artifact copies its ID, to tell an AI agent which artifact to work on (a tick
  shows for a moment). The button that copies the folder path has a file icon now.

### Changed
- Renaming an artifact happens in place: the field has the size and weight of the title and its text stays where the
  title was, as wide as the title area, in a lighter slate with a moss ring.
- The title in the window's own title bar is half as large again and the icon a little larger, both centred in the bar.

## [0.1.25] - 2026-11-27

### Changed
- The main window draws its own title bar, a third taller than the one of Windows (like a browser's), in the slate of
  the header panels, with the icon, the title and the minimize, maximize and close buttons.

## [0.1.24] - 2026-11-27

### Added
- A debug log (debug-*.log) of the window, the keyboard focus, the selection, the page, the scroll and the corners. All
  logs together stay under 50 MB and none is kept longer than 7 days.

### Fixed
- The program no longer ends when the window is brought back after being minimized while the page had the keyboard:
  the feed takes the keyboard when the window is deactivated or minimized.
- The back-to-top ball has room for its shadow (no square corners) and shows whenever the pointer is on the feed and
  the feed is scrolled down; it hides a moment after the pointer leaves.
- Nothing of the window is drawn under the page any more, so no block of another colour shows by its corners; the
  shadow laid over the page matches the shadow of the header exactly.

## [0.1.23] - 2026-11-27

### Changed
- The window opens where it was left: the shown artifact is selected again, the feed and the page are scrolled back to
  where they were (saved when the window is closed or hidden to the tray).
- The title bar of the windows is slate like the header panels, with light text (Windows 11).
- The shadow of the header panels starts a little in from their left end, towards the light, like the shadow of a card.

### Fixed
- The shadow of the header on the right falls over the page, not under it: the page is a native window, so a
  translucent click-through window lays the same shadow over the top of the page, clear outside its rounded corners.

## [0.1.22] - 2026-11-27

### Changed
- The header panels are nearly black (#262522), their chips and fields a step lighter.

## [0.1.21] - 2026-11-27

### Changed
- The two header panels (the search panel on the left, the header of the shown artifact on the right) are slate dark
  grey with light text, chips and buttons: the dark side of the palette, now in warm greys like the light side.
- The button back to the top of the feed is only a translucent round ball with the arrow; nothing square around it.
- The two header panels cast the same warm shadow as the feed cards, a little wider and softer, as they hang higher.

## [0.1.20] - 2026-11-27

### Fixed
- The smoothing of the page corners works in all four corners and leaves no light rim (see the entry below, finished here).

## [0.1.19] - 2026-11-27

### Changed
- Three times the room between the header panels and what is under them: the first card on the left and the page on the
  right start 24 below their headers, still level with each other.
- The scroll bar of the feed starts at the middle of the rounded corner of the first card, not above it.

### Fixed
- The windows that smooth the corners of the page touch only a thin band along the arc; before, they painted a whole
  square in a colour taken from a rendering of the window, which differed a little from the screen and showed as a
  square. The page is cut a little outside the arc in every corner (Windows cuts the left and top corners tighter), and
  the wall colour is read just outside the arc, so no light rim shows.

## [0.1.18] - 2026-11-27

### Changed
- The first card of the feed starts level with the page on the right.
- The scroll bar of a page keeps clear of its rounded corners.
- The pictures on the cards are scaled once, in high quality, to the exact pixels the card shows them at (and again when
  the feed changes its width), so the small text of a page stays clean instead of breaking up.
- The ring of the chosen card is thinner and a lighter moss green, with a soft grey glow; the palette follows.
- Small translucent windows over the corners of the page smooth the edge of its rounded corners.

## [0.1.17] - 2026-11-27

### Fixed
- The corners of a shown page are clean: what the window draws under the page (the background of the web view) is cut
  round like the page, so the corners show the wall instead of a square of that background. The translucent corner
  windows of 0.1.14 are gone.
- The header over a page has only a thin contact shadow: its soft shadow could not fall on the page and only darkened
  the wall in the corners of the page.

## [0.1.15] - 2026-11-27

### Changed
- The corners of a shown page are as round as the corners of the header above it (22 instead of 14).

## [0.1.14] - 2026-11-27

### Changed
- A shown page has smoothly rounded corners: every native window of the page is cut round, and small translucent
  windows over the corners smooth the edge; nothing square shows behind the page.
- The scroll bar of a page is the same slim one as in the feed, from the first page on.
- The splitter is the whole gap between the panes, with a small grip in its middle.
- The search panel is wider (6 from the edges) and as tall as the header on the right: the search field on top, the
  three buttons centred under it.
- A translucent button takes the feed back to its top; it shows once the feed is scrolled down.
- Thumbnails are sharp: 1280x800 from a screenshot at twice the pixel density. Every artifact gets a new thumbnail once;
  the old small ones stay in the thumbs folder until their version is removed.

## [0.1.13] - 2026-11-27

### Changed
- One slim scroll bar everywhere, in the colours of the palette: in the feed it keeps one width (no widening under the
  pointer) and its own place beside the cards, starting below the search panel; the pages draw the same one instead of
  a black one, and are shown in the light colour scheme.
- The search bar floats over the feed in a rounded panel like the header on the right: the feed runs the whole height of
  the pane, the cards pass under the panel and show again above it, and the panel casts its shadow on them.
- The cards have the same room on the left and on the right (18, a quarter less than before).
- A shown page has rounded corners again, the page itself included.

## [0.1.12] - 2026-11-27

### Changed
- A shown page is a plain rectangle under the rounded header, like a site in a browser; the rounded frame around it is
  gone. With no artifact selected, the empty panel keeps a margin at the top.

## [0.1.11] - 2026-11-27

### Changed
- A palette for the whole application (docs/palette.md): wall, paper, card, stone, ink, moss, shade, signal. The panels on
  the right are paper grey instead of white; the selected card and the focused field have a moss green ring instead of a
  black one; check boxes and switches are moss green.
- The shadows of the feed cards are about twice as large, softer and darker. They are drawn as one layer under the list,
  so they no longer fall on neighbouring cards and are not cut off at the edge of the feed.
- The search field is a pill of its own with a soft shadow and a clean focus ring.
- The tiles are half as thick; the room to the right of the cards is half as wide.
- The feed pane can be made as narrow as 300; narrow cards show two lines of the short text and a smaller big word, and
  stay wider than tall.

## [0.1.10] - 2026-11-27

### Changed
- The window background is a warm grey wall under a soft light from the upper left.
- The cards stand off the wall and cast their shadows to the right; the lower a card is in the feed, the longer its
  shadow, and the shadows change as the feed scrolls. The header and the page frame cast the same kind of shadow.
- The feed has twice the room on the left (the search field lines up with the cards) and much more room on the right,
  so the shadows show and the scroll bar no longer covers the cards; the feed pane is at least 440 wide.
- A short text on a card sits in the middle of its room.

## [0.1.9] - 2026-11-27

### Changed
- The feed cards take nearly the whole width of the pane, all have the same size and are wider than tall; the thumbnail
  is larger (twice as wide as tall, the page shown from its top) with smooth rounded corners that follow the card.
- The side of the tiles is darker, as if lit from the top left, and the cards stand closer together.
- Text that does not fit on a card ends in an ellipsis; the short text always takes the room of three lines.
- The feed pane is at least 360 wide.

## [0.1.8] - 2026-11-27

### Changed
- The feed cards are thick white tiles facing the viewer, without perspective: the side of the tile shows on the right and
  at the bottom, and a soft shadow falls down and to the right. Under the pointer a tile rises a little.
- On the card: the thumbnail, one big word in capitals (from the title: the part before a colon or a dash when it has
  one or two words, otherwise the first word), the description in up to three centred lines (or the rest of the title)
  and, centred at the bottom, the time, the author and the project.

## [0.1.7] - 2026-11-27

### Fixed
- The cards turn the other way: the right edge goes away from the viewer, the left edge comes towards it.
- The whole card is drawn in one plane: the edges of the thumbnail stay parallel to the edges of the card, and the text is
  in perspective too, not only slanted.

## [0.1.6] - 2026-11-27

### Changed
- The feed cards are drawn in perspective: smaller (about 72 % of the pane width), turned with the left edge towards the
  viewer and the right edge away, floating over a small dark shadow with air between them.
- Under the pointer a card turns flat to the viewer, rises and grows a little, and turns back when the pointer leaves.

## [0.1.5] - 2026-11-25

### Changed
- The title bars of the logo windows are blue, like Windows XP: the front one is the bright blue of an active window,
  the back one the pale blue of an inactive window.

## [0.1.4] - 2026-11-25

### Changed
- A new logo: two light windows with thick dark edges, the front one with a black title bar and coloured bars.
- The tray shows a picture drawn for its size (16 points at the display scale, 28 pixels at 175 %) instead of a scaled
  down large icon; the bars stay coloured in the tray.
- The unread mark in the tray is a small red dot in the top-right corner, so it no longer covers the logo.
- The full logo (SVG and a 1024 px PNG) ships in the logo folder of the application; the repository keeps the whole set
  of sizes in assets/icon/set.

## [0.1.3] - 2026-11-25

### Fixed
- The window no longer saves the size of the screen as its own size after it was maximized. Such a size made the window
  larger than the screen: its edges could not be grabbed, maximizing seemed to shrink it and dragging the title bar resized it.
- A window that would not fit its screen comes back smaller and centred; one that sticks out is moved onto the screen.

### Changed
- A new application icon: four light windows stacked with an offset, the front one with a ring chart, and a simpler
  drawing for 16-32 px.

## [0.1.2] - 2026-11-25

### Changed
- A new light look: a soft grey desk with white cards that have large rounded corners and soft shadows, grey pill fields,
  black pills for the selection and the main actions. The window is always light.
- The header of an artifact and the page itself sit on floating white cards; the feed cards lift on hover.
- The windows use the Manrope typeface (SIL Open Font License 1.1), bundled with the application.

## [0.1.1] - 2026-11-25

### Fixed
- The viewer applies its navigation policy to frames inside an artifact too, so a page cannot embed a foreign site.
- The browser context menu and browser shortcuts (print, save) are off in the viewer.
- Feed updates from the store are applied in order; an older snapshot no longer overwrites a newer one.
- A card that no longer matches the active filters leaves the feed when it changes.
- The unread badge in the tray counts every unread artifact, not only the loaded ones.
- Retrying `create_artifact` with the same id after the owner trashed the artifact reports `in_trash` instead of success.
- Changing the start page in `update_artifact` happens together with the publish; a failed publish keeps the old page.
- Folder import without a page title cuts the folder-name fallback to 200 characters.

## [0.1.0] - 2026-11-25

### Added
- Tray application with a feed of artifact thumbnails (newest first) and the artifact viewer (WebView2).
- MCP server with ten tools: style guide, templates, create, publish, edit, update, get, list, facets, import.
- Local network access to the MCP server with a bearer token; per-artifact origins for the viewer.
- Versions with retention by count and age; archiving of artifacts that were not opened for a while.
- Projects, categories and tags with quiet filters; trash; settings window; toasts; drag and drop import.
- Five style packs (Artefactus, Anthropic HTML examples, html-artifacts, Anthropic dashboard, html-reports).
- Velopack installer.
