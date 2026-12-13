# A small vibe-coding showcase

Slate started with a request for an offline Windows replacement for a familiar whiteboard app: draw with a mouse or stylus, add shapes and images, reopen editable files, and share a PDF.

The project was built in conversation with OpenAI Codex. The project author chose the requirements, tried the Windows builds, and supplied feedback; Codex generated and revised the implementation, build tooling, tests, and documentation.

The iterations were concrete:

1. A native C#/WPF application with fixed paper, ink, shapes, images, local files, and PDF export.
2. Automatic saving and stroke-by-stroke replay.
3. An infinite canvas with a camera for pan/zoom, while exports scale the complete drawing onto a chosen sheet.
4. Independent fill colours and opacity, right-mouse navigation, edge scrollbars, and persistent instructions after user feedback.
5. An MIT-licensed repository, reproducible builds, portable downloads, and a per-user Windows installer with shortcuts and an uninstaller.

The code makes several choices visible: WPF supplies native stylus rendering, a viewport keeps canvas size separate from bitmap size, editable boards are ZIP-contained JSON with embedded images, saves use atomic file replacement, and a small lossless PDF writer produces sharing copies without requiring a PDF printer.

This is a useful personal app and an example of iterative AI-assisted development. It is not a claim that generated code is automatically production-ready. Core logic has automated checks; Windows rendering and installer checks are included in CI, while physical stylus behaviour and everyday Windows use still need human testing. See [validation notes](../VALIDATION.md).
