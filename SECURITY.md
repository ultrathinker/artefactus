# Security Policy

## Reporting a vulnerability

If you discover a security vulnerability in Artefactus, **please report it privately** rather than opening a
public issue.

- Use GitHub's **Report a vulnerability** button (Security tab of the repository), or
- email **universeissilent42@gmail.com**.

Please include a description of the issue, steps to reproduce and the impact you observed. You should receive an
acknowledgement within a few days. Please do not disclose the issue publicly until a fix has been released.

## Supported versions

Artefactus is pre-1.0 and moving quickly. Only the **latest release** receives security fixes.

## Trust boundary

Artefactus is a local tool for one person: the owner of the machine. Knowing where its boundaries are helps to
report and assess issues accurately.

### The MCP server (port 39300)

- **Callers on the same machine are trusted** and need no token. Any local process can publish, change and read
  artifacts. A request is treated as local only when it comes from a loopback address *and* names the host
  `127.0.0.1` or `localhost` with the server's port, which stops DNS rebinding.
- **Requests with an `Origin` header are refused**, so a web page open in a browser cannot call the server.
- **Callers on the local network need a token.** By default the server listens on all interfaces, so that agents on
  your other machines can publish; every non-loopback request must send `Authorization: Bearer <token>`. The token
  is generated on the machine, stored encrypted with Windows DPAPI for the current user, compared in constant time
  and can be regenerated in Settings > Network. Turning "Let agents on other machines of the local network connect" off in the same place makes the
  server listen on loopback only.
- **The traffic is plain HTTP.** On a network you do not trust, turn the network access off: the token travels
  unencrypted.
- **Agents cannot delete.** No tool removes an artifact or a version; that is done by the owner in the window.
  `import_path`, which reads files of the machine, answers local callers only. Network callers never learn local
  paths.

### The content server (port 39301)

- Listens on loopback only and serves artifacts to the viewer, each from its own origin
  (`http://<id>.localhost:39301/`), so one artifact cannot read another.

### Artifact pages

An artifact is HTML and JavaScript written by an AI agent: treat it like any web page you did not write.

- In the window a page runs in a hardened WebView2: it cannot navigate away from its own origin (also not inside a
  frame), download files, open dialogs, or get camera, microphone, location, notification or clipboard permissions.
  A stopped navigation is shown as a quiet line with an "open in the browser" button; nothing on the page decides
  what happens to it.
- A page **can** load scripts, styles, fonts and images from the internet and send requests there. Publishing
  warns about scripts from hosts outside a short list of well-known CDNs, but does not block them.
- "Open in the browser" shows the same page in your default browser, with that browser's rules instead.
- Thumbnails are taken by a hidden, headless Microsoft Edge with a profile of its own inside the data folder.

### Data on disk

- Everything lives in `%LOCALAPPDATA%\Artefactus`: the artifacts, a SQLite database, settings and logs. The files
  are not encrypted; they are protected by your Windows account.
- The logs record tool calls (caller address, tool name, artifact id, result), never the content of an artifact.
- Artefactus sends nothing to any server of its own: there is no telemetry and no update check in the background.

### Updates

- The program looks for a new version only when the owner asks: the button in Settings > About, or
  `Artefactus.exe --update`. It then reads the public releases of `github.com/ultrathinker/artefactus` over HTTPS,
  without an account or a token, and sends nothing but that request.
- The update package is downloaded from the release and checked against the checksum in the list of versions of
  the same release before it is used (Velopack). The packages are not code-signed: the trust is in HTTPS and in the
  GitHub account that publishes the releases.

## Out of scope

- An attacker who already runs code as your Windows user.
- Content of an artifact that an agent you connected chose to publish.
