# Slate

A quiet place for your ideas. A native, offline Windows 11 whiteboard with an infinite canvas, built with C# and WPF. No browser, account, server, subscription, or integrations.

## Start

Download the installer for your computer to add Start menu and optional desktop shortcuts. It installs for your Windows user without administrator access and appears in Settings → Apps → Installed apps. Updates and uninstalling preserve saved boards and settings. Alternatively, download the portable Windows ZIP, extract it into a folder, and double-click **Slate.exe**. The download includes .NET; no separate runtime or administrator access is required. The x64 build supports ordinary Intel/AMD PCs; the ARM64 build is for Windows on ARM devices.

## Drawing and infinite canvases

- Draw with a mouse or a Windows-compatible stylus. Pen pressure and the inverted stylus eraser are supported through WPF. Touch contacts do not create ink.
- Pen, highlighter, object eraser, line, arrow, rectangle, ellipse, and text tools. Hold Shift for squares, circles, and snapped lines.
- Rectangles and ellipses have independent fill and outline colours. Enable Shape fill, choose Fill colour using the native Windows colour picker, and set opacity from 0% (transparent) to 100% (solid). New fills default to 100% opacity. Select existing shapes to change their fills; the ink palette edits their outlines. Multiple selected shapes can be edited together, and a continuous opacity-slider adjustment is one undo step. Existing shaded shapes keep their original appearance until edited.
- Select with a click or a selection box; Ctrl+click adds/removes objects. Move, resize, duplicate, delete, or change the stacking order. Images keep their proportions while resizing unless Shift is held. Double-click a text label with Select to edit it.
- Paste images/screenshots with Ctrl+V, insert from a file, or drag images into the app. PNG, JPEG, BMP, GIF (first frame), and TIFF (first frame) are supported. Inserted images are embedded in the board and resized to at most 2400 pixels on their longest side.
- Each canvas extends in every direction, with no paper edge. Hold the right mouse button and drag to pan; right-button + wheel moves left/right. Wheel alone moves up/down; Ctrl+wheel zooms around the pointer. Space+drag, middle mouse, and Shift+wheel also work. Bottom and right scrollbars have draggable thumbs, track clicks, and arrows you can hold. Their range expands as you move, so there is no fixed scrolling boundary. A navigation hint stays visible on the canvas after drawing begins. The app renders only the visible viewport rather than allocating a huge bitmap.
- Keep multiple infinite canvases in one board. Each remembers its pan/zoom position. Plain/dotted/grid/ruled backgrounds extend with the canvas. White, ivory, and dark paper are separate from the light/dark application theme.
- The A4/US Letter and portrait/landscape settings select export paper only. Changing them does not resize or move the editable drawing.
- Fit the whole drawing, zoom, pan, and mixed-object undo/redo. History retains up to 80 operations, within a memory budget, for the current session.

## Automatic saving

New boards immediately get a local file in **Documents\Slate Boards**. Edits save after a one-second pause, when Slate loses focus, and on close. The header shows the save state and its tooltip shows the file path. There is no routine save confirmation. The most recent board reopens on launch.

**File → Save a copy** saves to a chosen path and continues editing that copy. **File → Choose folder for new boards** changes the default folder. Naming the board at the top changes the title inside the board; use Save a copy to choose a different filename. Existing boards are automatically saved back to the file you opened.

Each `.slate` file contains all canvases, objects, pressure data, embedded images, and saved views. It is independent of the original image files. Saves use a temporary file and atomic replacement to protect the previous version from an interrupted write. Session undo history is not stored between launches.

If saving fails, the header reports it and Slate keeps the board open. Use Save a copy to choose a writable folder. A local recovery copy is attempted in `%LOCALAPPDATA%\Slate\Recovery.slate` and automatically recovered on the next launch if still present. Ordinary autosaving is not a backup system; keep separate copies of valuable boards.

## Existing boards and updates

Close the previous Slate window before starting the new version. Your Documents\Slate Boards files and application settings remain in place. Boards from Slate 1.0 and 1.1 open without moving their objects or changing their existing fills. Before conversion, Slate saves a byte-for-byte original next to the board as `name.v1-backup.slate` or `name.v2-backup.slate`; an existing backup is never overwritten. Converted boards use format version 3 and require Slate 1.2 or later to edit. The backup remains usable in the original app version.

## Replay

Click **Replay** to watch the current canvas appear in creation order, stroke by stroke. Play/pause, restart, 0.5×/1×/2×/4× speed, and timeline scrubbing are available. Space toggles play/pause; Escape exits. Playback does not edit or overwrite the board, and replay works after reopening a saved board.

Replay frames the complete canvas and uses its current objects and final positions, so erased/deleted objects and old positions are excluded. Its pace is based on stroke length rather than recorded pauses. Reordering an object’s visual stacking does not change its creation order. Exiting replay restores your editing view. This is canvas playback; video export is not included.

## Export and print

- **Export PDF / Ctrl+E** fits each complete infinite canvas onto one A4 or Letter sheet using the selected orientation. Bounds include all current strokes, shapes, images, text, and arrowheads, including content at negative or distant coordinates. Proportions are preserved and margins are included. The viewport/camera does not affect the export. Recipients need only a PDF viewer; text and ink are rasterized at 192 dpi on the output sheet.
- **File → Export current canvas as PNG** fits the complete current canvas to its chosen output sheet at 192 dpi. Large drawings are reduced to fit; detail may become small.
- **File → Print / Ctrl+P** uses the Windows print dialog.

Keep the `.slate` original for future editing. A PDF or PNG is a flattened sharing copy.

## Keyboard shortcuts

| Action | Shortcut |
| --- | --- |
| Pen / highlighter / eraser / select | P / H / E / V |
| Line / arrow / rectangle / ellipse / text | L / A / R / O / T |
| Pan | Right-drag; wheel for vertical; right-button + wheel for horizontal; or edge scrollbars |
| Zoom / fit whole drawing / actual size | Ctrl+wheel / Ctrl+0 / Ctrl+1 |
| New / open / save now / save copy | Ctrl+N / Ctrl+O / Ctrl+S / Ctrl+Shift+S |
| Undo / redo | Ctrl+Z / Ctrl+Y or Ctrl+Shift+Z |
| Paste image / select all / duplicate | Ctrl+V / Ctrl+A / Ctrl+D |
| Delete / nudge / larger nudge | Delete / arrow keys / Shift+arrow keys |
| PDF export / print | Ctrl+E / Ctrl+P |
| Exit replay / clear selection | Escape |

## Build from source

Install the .NET 10 SDK. From this directory:

```powershell
dotnet build Slate.sln -c Release
dotnet run --project tests/Slate.Tests -c Release -- artifacts/test-results
dotnet run --project tests/Slate.Windows.Tests -c Release
./scripts/Publish.ps1 -Runtime win-x64
```

Windows-specific renderer tests require Windows. The app can be cross-compiled on Linux using `EnableWindowsTargeting`, but WPF and actual stylus/clipboard/print interaction must be tested on Windows. There are no third-party application dependencies; .NET and WPF are provided by Microsoft under their own licenses.

The portable release is unsigned. See [SIGNING.md](../SIGNING.md) for why SmartScreen may say “Windows protected your PC” / “Unknown publisher” and the trusted signing/distribution options. Signing credentials were not available for this release. App settings and the recent-file list are in `%LOCALAPPDATA%\Slate\settings.json`. Delete that folder to reset settings; board files stay in their chosen folder. Slate allows one window at a time to avoid conflicting autosaves.
