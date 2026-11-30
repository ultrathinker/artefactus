# Artefactus

> One local place for the HTML artifacts your AI agents make.

[![CI](https://github.com/ultrathinker/artefactus/actions/workflows/ci.yml/badge.svg)](https://github.com/ultrathinker/artefactus/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Platform: Windows](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D4)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)

Coding agents are good at building HTML: reports, dashboards, explainers, small games. Each agent leaves them
somewhere else: a temp folder, a vendor's cloud, a chat that scrolls away. Artefactus is a Windows tray application
with its own MCP server that gives all of them one home on your machine. Agents publish the pages and small sites
they build into it, and you browse them in one window: an endless feed of thumbnails on the left, newest first, and
the artifact itself on the right.

Everything stays local: the files, the database, the server. Nothing is uploaded anywhere.

## Features

- **One gallery for every agent.** Claude Code, Codex and any other MCP client publish through the same eleven tools.
- **Agents write the original into Artefactus.** `create_artifact` returns a folder; the agent writes `index.html`
  (and its assets) there and calls `publish_artifact`. Agents on other machines of your network send the content
  inline instead.
- **Cards that say what is inside.** The author of an artifact gives the big word and a two-or-three-sentence text
  of its card; the server refuses texts the card would cut ([docs/card-text.md](docs/card-text.md)).
- **Versions.** Every publish is kept as a version. Older versions are pruned by count and age, and you can delete
  one version or all the old ones yourself.
- **Archive and trash.** Artifacts you have not opened for a while are kept compressed and unpacked on demand;
  deleted ones wait in the trash before they go for good.
- **Style packs.** The MCP server hands agents the rules and templates of your main style, so artifacts from
  different agents look alike. Five packs ship with the app; you pick the main one.
- **Project, category, tags** and a search, as quiet filters on top of the feed.
- **A viewer that keeps pages in their place.** Each artifact gets its own origin; a page cannot navigate away,
  download files, ask for the camera or open dialogs. Full screen with F11.
- **Stays up.** An error is written to the log and the program goes on.

## Install

1. Download `ArtefactusApp-win-Setup.exe` from the [latest release](https://github.com/ultrathinker/artefactus/releases/latest)
   and run it. The installer is not code-signed, so Windows SmartScreen may ask for a confirmation.
2. Artefactus starts in the tray. A click on the tray icon opens the window.

Requirements: Windows 10 or 11 (x64) and the Microsoft Edge WebView2 runtime, which Windows 11 and current Windows 10
already have. Thumbnails are taken with the Microsoft Edge that ships with Windows. The .NET runtime is included in
the installer.

The program is installed per user into `%LOCALAPPDATA%\ArtefactusApp` and keeps its data (artifacts, database,
settings, logs) in `%LOCALAPPDATA%\Artefactus`.

### Update

Settings > About > **Check for updates** looks at the releases of this repository; when there is a newer version,
**Download and install** fetches it, puts it in place and starts Artefactus again. Your artifacts and settings stay
as they are. Artefactus never looks for updates on its own: it asks GitHub only when you press the button (or run
`Artefactus.exe --update`). A copy from the portable zip does not update itself.

## Connect an agent

The MCP server speaks streamable HTTP on `http://127.0.0.1:39300/mcp`. On the same machine no token is needed.

Claude Code:

```bash
claude mcp add --transport http artefactus http://127.0.0.1:39300/mcp
```

Any other client that reads an `mcpServers` block:

```json
{
  "mcpServers": {
    "artefactus": { "type": "http", "url": "http://127.0.0.1:39300/mcp" }
  }
}
```

Then ask the agent to "publish it in Artefactus". The server's own instructions tell it the rest: read the style
guide, reuse existing project and tag names, write the page, publish, show it.

**Agents on other machines of your network** use the address and the token from Settings > Network and send
`Authorization: Bearer <token>`. They pass the page inline (`html` or `files`), because they cannot write into a
folder of your machine. See [SECURITY.md](SECURITY.md) for what is exposed and how to turn it off.

### MCP tools

| Tool | What it does |
|---|---|
| `get_style_guide` | The rules and the templates of the main style (or of a named one). |
| `get_template` | The complete HTML of one template. |
| `create_artifact` | Creates an artifact: a draft with a folder to write into, or published at once from `html`/`files`. |
| `publish_artifact` | Publishes the working folder as a new version and returns warnings to fix. |
| `edit_artifact` | Opens an existing artifact for changes: returns its working folder. |
| `update_artifact` | Changes metadata or files from any machine; new files publish a new version. |
| `get_artifact` | Metadata, versions and files of an artifact; can read one file. |
| `list_artifacts` | The feed, newest first, with filters and a search. |
| `list_facets` | The projects, categories and tags in use. |
| `import_path` | Copies an existing `.html` file or folder of this machine into a new artifact. |
| `show_artifact` | Brings the window to the front on one artifact and can scroll its page to a place. |

Agents never delete: removing an artifact or a version is done by you, in the window.

### Command line

```text
Artefactus.exe                       open the window (or bring the running copy to the front)
Artefactus.exe --background          start in the tray without a window
Artefactus.exe --import <path> [--title <text>] [--project <name>] [--category <name>] [--tags a,b]
                                     copy an .html file or a folder into a new artifact
Artefactus.exe --data <folder>       keep the data in another folder
Artefactus.exe --update              look for a newer version and install it (the same as the button in the settings)
Artefactus.exe --version             print the version
```

You can also drop `.html` files and folders onto the window.

## Build from source

Prerequisites: Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build Artefactus.sln
dotnet test Artefactus.sln
dotnet run --project src/Artefactus.Desktop
```

The installer is built with [Velopack](https://velopack.io) (`vpk` 1.2.0 on PATH) into a folder outside the
repository:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\make-package.ps1 -OutDir <folder>
```

## How it is built

| Project | What it holds |
|---|---|
| `src/Artefactus.Core` | The artifact store: SQLite metadata plus a folder per artifact (`current/` and `versions/*.zip`), retention, archive, trash, style packs, settings. |
| `src/Artefactus.Server` | The MCP server (JSON-RPC over HTTP, written against the specification without an SDK) and the loopback content server that gives every artifact its own origin, `http://<id>.localhost:39301/`. |
| `src/Artefactus.Desktop` | The tray application: [Avalonia](https://avaloniaui.net) window, WebView2 viewer, thumbnails, settings. |
| `styles/` | The style packs: a guide, templates and an optional kit of CSS and scripts each. |
| `tests/` | Unit and headless window tests for the three projects. |

More: [docs/card-text.md](docs/card-text.md) (the texts of a card and where their limits come from),
[docs/palette.md](docs/palette.md) (the colours of the application), [CHANGELOG.md](CHANGELOG.md).

## Status

Early development: the version is 0.1.x, things still move, and only Windows is supported.

## Contributing

Issues and pull requests are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md). Report security problems privately:
see [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE). The bundled style packs, the Manrope typeface and the libraries keep their own licenses:
see [NOTICE](NOTICE).
