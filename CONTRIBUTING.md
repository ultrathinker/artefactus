# Contributing to Artefactus

Thanks for your interest in Artefactus! It is a Windows tray application written in C# (.NET 10, Avalonia) with an
MCP server inside.

## Reporting issues

- Open a [GitHub issue](https://github.com/ultrathinker/artefactus/issues) for bugs and feature requests.
- **Security vulnerabilities must be reported privately**: see [SECURITY.md](SECURITY.md). Do **not** open a public
  issue for a security problem.
- Include your Windows version, the Artefactus version (Settings > About, or `Artefactus.exe --version`) and the
  relevant lines of the logs in `%LOCALAPPDATA%\Artefactus\logs`. Remove anything private before pasting.

## Development setup

Prerequisites: Windows 10 or 11 (x64) and the [.NET 10 SDK](https://dotnet.microsoft.com/download). Packages are
restored from nuget.org only (`nuget.config`).

```powershell
dotnet build Artefactus.sln
dotnet test Artefactus.sln
dotnet run --project src/Artefactus.Desktop -- --data <a folder for test data>
```

`--data` keeps a development copy away from the data of an installed Artefactus. Two copies cannot share the ports
39300 and 39301: quit the installed one first, or change the ports of the development copy in its `settings.json`.

The window tests run headless (Avalonia.Headless with Skia), so they need no screen. Setting the environment variable
`ARTEFACTUS_SHOTS` to a folder makes them save pictures of the windows there.

## Code style

- Match the style of the surrounding code; `.editorconfig` holds the basics. Warnings are errors.
- Source files, comments, commit messages and documentation are in English and ASCII (a character outside ASCII is
  written as a `\uXXXX` escape in code).
- A behaviour change comes with a test. A test for a bug should fail on the old code for the reason the bug names.
- Texts an agent reads (tool and field descriptions, refusals) live in `src/Artefactus.Server/McpText.cs` and in
  `src/Artefactus.Core`; a refusal says what is wrong and how to fix it.
- No secrets, tokens or personal data in source, tests, templates or logs.

## Pull requests

- Keep a pull request to one subject, with a clear description of what changes and why.
- `dotnet build` and `dotnet test` pass.
- Changes a user can see are added to `CHANGELOG.md`.

## License

By contributing you agree that your contribution is licensed under the [MIT License](LICENSE).
