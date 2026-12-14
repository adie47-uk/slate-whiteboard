# Slate Whiteboard

A quiet place for your ideas. **A native, offline Windows 11 whiteboard** with an infinite canvas, mouse/stylus drawing, editable local files, and PDF export.

[![CI](https://github.com/adie47-uk/slate-whiteboard/actions/workflows/ci.yml/badge.svg)](https://github.com/adie47-uk/slate-whiteboard/actions/workflows/ci.yml)

No browser, account, subscription, or collaboration service. Built with C# and WPF, and shared under the [MIT licence](LICENSE).

## Download

| Windows 11 computer | Installer | Portable ZIP |
| --- | --- | --- |
| Intel / AMD | [Download setup](https://github.com/adie47-uk/slate-whiteboard/releases/download/v1.2.1/Slate-1.2.1-win-x64-setup.exe) | [Download ZIP](https://github.com/adie47-uk/slate-whiteboard/releases/download/v1.2.1/Slate-1.2.1-win-x64.zip) |
| ARM / Snapdragon | [Download setup](https://github.com/adie47-uk/slate-whiteboard/releases/download/v1.2.1/Slate-1.2.1-win-arm64-setup.exe) | [Download ZIP](https://github.com/adie47-uk/slate-whiteboard/releases/download/v1.2.1/Slate-1.2.1-win-arm64.zip) |

The installer adds a **Start menu entry**, offers a **desktop shortcut**, and registers Slate in **Settings → Apps → Installed apps**. It installs for your Windows user without administrator access. Portable users can extract the ZIP and run `Slate.exe`. Both include .NET; no separate runtime download is needed.

Close Slate before installing an update. Your boards and settings remain in place when updating or uninstalling. Builds are currently **unsigned**, so Windows SmartScreen may warn about an unknown publisher; an installer does not remove that warning. See [signing notes](SIGNING.md).

[All releases and checksums](https://github.com/adie47-uk/slate-whiteboard/releases) · [User guide](docs/USER_GUIDE.md) · [Build story](docs/SHOWCASE.md)

## What it does

- Infinite canvases with pan, zoom, visible navigation hints, and expanding edge scrollbars.
- Mouse/stylus pen, highlighter and object eraser; shapes, arrows, text and pasted images.
- Separate fill/outline colours, 0–100% fill opacity, selection, moving, resizing, duplication and undo/redo.
- Multiple canvases, light/dark themes, and plain, dotted, grid or ruled backgrounds.
- Automatic local saving to `Documents\Slate Boards`, reopening the last board, and backups before old-format conversion.
- Stroke-by-stroke replay with pause, speed and timeline controls.
- PDF/PNG export that scales the whole drawing to A4 or Letter, plus Windows printing.

**Move around:** right-mouse drag pans; right-button + wheel moves left/right; wheel alone moves up/down; Ctrl+wheel zooms; Ctrl+0 finds the whole drawing.

## A vibe-coding showcase

Slate was built iteratively in conversation with **OpenAI Codex**, from an initial request for a simple Windows whiteboard through feedback on autosaving, replay, infinite space, fills and navigation. The project author chose the requirements and tried the Windows builds; Codex generated and revised the implementation, tests, packaging and documentation.

The repository keeps that process inspectable: ordinary C#/WPF code, an editable document format, focused test programs, and reproducible release tooling. See [the short development story](docs/SHOWCASE.md). This is a personal app and a learning/showcase project; contributions and bug reports are welcome.

## Build and test

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). From the repository root:

```powershell
dotnet build Slate.sln -c Release
dotnet run --project tests/Slate.Tests -c Release
dotnet run --project tests/Slate.Windows.Tests -c Release
```

The core tests run on Linux or Windows. WPF rendering tests require Windows. Physical stylus, native dialog and everyday interaction still need hands-on Windows testing; [validation notes](VALIDATION.md) distinguish these checks.

To create a self-contained portable build and installer, install [NSIS 3.08+](https://nsis.sourceforge.io/) and run:

```powershell
./scripts/Publish.ps1 -Runtime win-x64 -BuildInstaller
# For Windows on ARM:
./scripts/Publish.ps1 -Runtime win-arm64 -BuildInstaller
```

Outputs are placed under `artifacts/`. An optional `-MakensisPath` selects the NSIS compiler. Signing with an existing trusted identity is supported separately; private keys are never part of this repository.

CI checks core logic and native Windows rendering, builds an installer, and tests silent install/uninstall, shortcut targets, registration and saved-data preservation on a disposable Windows runner. Pushing a version tag such as `v1.2.0` runs the release workflow, builds both architectures, and publishes the tested downloads and SHA-256 checksums.

## Under the hood

`Slate.Core` holds the document model, bounded undo history, atomic file storage, viewport/export geometry, and a lossless PDF writer. `Slate.App` provides the native WPF window, stylus rendering, local clipboard/images, colour picker, and Windows dialogs. A `.slate` file is a ZIP containing JSON and embedded image data. PDF/PNG exports are flattened at 192 dpi; keep the `.slate` original to edit later.

See [CONTRIBUTING.md](CONTRIBUTING.md) to help with the project. Slate's source is MIT-licensed; bundled Microsoft runtimes and installer components retain their own notices in [`licenses/`](licenses/).
