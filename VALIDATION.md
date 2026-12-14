# Slate 1.2.1 validation

The native Windows application is cross-compiled in a Linux workspace with .NET SDK 10.0.405. Windows x64 and ARM64 releases are self-contained single-file builds including the Windows desktop runtime. Prior release ZIPs are retained separately.

Completed here:

- Release build of all projects with warnings treated as errors: zero warnings and zero errors.
- 26 automated core tests, including existing autosave/undo/export/infinite-canvas checks, independent fill colour and opacity persistence, shape copying, fill-only undo/redo, rejection of invalid fills, version 1/2 migration with identical original-format backups, continuously expanding scrollbar ranges, and navigation step sizes across zoom levels and distant coordinates.
- Independent PDF validation with pypdf and MuPDF: strict parsing, page dimensions, lossless RGB bytes, and rendered colours.
- Compilation of the Windows-specific rendering and interaction suite.
- Executable architecture, version 1.2, embedded desktop runtime configuration, new control resources, and release ZIP integrity checks.
- Download responses, resumable byte ranges, and full file hashes verified through the local HTTP download service.

Windows-specific tests also cover stable freehand ink while extending a box, save/reopen rendering, inconsistent tablet-packet coordinates, pressure preservation, panned/zoomed pen input, coalesced samples, taps, hover rejection, final pen-up samples, device ownership and interrupted contacts. These are simulated sample tests; the reported One by Wacom hardware issue needs verification on the actual device.

Windows-specific tests cover fill pixel colours at transparent/partial/solid opacity, grouped fill editing of selected shapes, separation from outlines and other object types, scrollbar arrow commands, XAML/resource loading, visible navigation instructions, distant ink, long strokes, replay isolation, and PDF inclusion in all quadrants.

Windows-specific tests run in the Windows GitHub Actions job; the initial Linux workspace cannot execute them. Consult the workflow result for the commit you are building. Physical right-button drag/wheel input, native colour/file dialogs, stylus, clipboard, printing and high-DPI display behaviour still require hands-on Windows testing.

The repository adds a per-user NSIS installer and a disposable-runner smoke test for installation, shortcut targets, Installed apps registration, uninstall, and preservation of saved boards/settings. The source and compiler are checked locally; the Windows CI result records actual execution. ARM64 installers can be built on x64 runners but still need testing on a Windows on ARM device.

No trusted signing identity was supplied or used. The release remains unsigned. Signing support is documented; no signature or SmartScreen reputation validation is claimed.
