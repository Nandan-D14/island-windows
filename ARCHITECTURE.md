# Island Architecture

Island is a Windows 11 desktop companion combining a native WPF Dynamic Island pill overlay with GPU-accelerated Liquid Glass OpenUI desktop widgets.

## System Overview

```
+-------------------------------------------------------------------+
|                     Island Native WPF Host (.NET 9)               |
|                                                                   |
|  MainWindow (Dynamic Island Pill)                                 |
|   |- Live Activities: Media, Lyrics, Downloads, Bluetooth, DND    |
|   |- Gemini Live Voice + Text Chat + Exa Search + Safety Gate     |
|   |- ScreenCanvas (Ctrl+Shift+D) -> Transparent Ink Overlay       |
|   |- ScreenToWidgetOverlay (Ctrl+Shift+W) -> Region Selector      |
|   |- Stats / Win32 Bridges -> CPU, RAM, Disk, Battery, Network    |
|   |- OpenUiLibraryStore -> %APPDATA%\Island\library-v2.json       |
|                                                                   |
|  OpenUiStageWindow[] (Shared CoreWebView2Environment)             |
|   |- Frameless 28px rounded region (CreateRoundRectRgn)           |
|   |- WDA_EXCLUDEFROMCAPTURE + live RegionDataUrl desktop backdrop |
|   |- Typed Workspace Bus (workspaceId isolation + dedup)          |
+-------------------------------------------------------------------+
                                  |
                         WebView2 Virtual Host
                     https://openui.island.local/
                                  |
+-------------------------------------------------------------------+
|              openui-stage (React + TypeScript + Vite)             |
|                                                                   |
|  App.tsx (Unified Widget Shell)                                   |
|   |- designTokens.css (Dark/Light, Spring Motion, Reduced Motion) |
|   |- Hover/Focus Contextual Bar (Edit AI, Undo/Redo, Pin, Resize) |
|   |- @openuidev/react-lang Renderer + islandOpenUiLibrary         |
|   |- Interactive Widgets: Graph, Flashcards, Analytics, System,   |
|      Color Studio, Travel, Focus, Checklist, Ambient, Groove, FX  |
+-------------------------------------------------------------------+
```

## Key Design Decisions

1. **Shared WebView2 Environment**: All `OpenUiStageWindow` instances share a single `CoreWebView2Environment` singleton, avoiding per-widget browser process overhead.
2. **Real Desktop Refraction**: Each widget excludes itself from capture (`WDA_EXCLUDEFROMCAPTURE`), samples the desktop pixels behind its exact physical coordinates (`ScreenGrab.RegionDataUrl`), and passes the backdrop to WebGL2 `GlassCard` without polling mid-drag.
3. **Workspace Isolation & Typed Bus**: `widgetBus.ts` + `BroadcastWidgetBus` attach `workspaceId`, `widgetId`, and `eventId` to every message, preventing cross-talk between independent widget groups and deduplicating events.
4. **Safe Expression Evaluation**: `safeMath.ts` implements a recursive-descent parser and numerical central-difference derivative evaluator with zero `eval()` or `Function()` execution.
5. **Security & Privacy Boundaries**:
   - Screen-to-Widget crops only the user-selected region and treats all visual/screen text strictly as untrusted data.
   - The native host holds provider credentials. `StripSecrets` also filters common key and bearer-token patterns. This filter cannot guarantee arbitrary user content is safe to share.
   - `Safety.cs` gates AI tool calls with Allow, Ask and Block policies.

## Generation lifecycle

`ScreenToWidget.cs` captures a bounded JPEG and displays a preview before confirmation. `GenerateAndShowOpenUiAsync` passes that image to the Gemini multimodal path. The existing full-screen tool is separate and checks the screen policy. A selected crop bypasses the full-screen capture and image search.

Text generation uses the configured provider in `Gemini.cs`. An explicit Gateway model selects a fixed HTTPS Chat Completions endpoint in the native process. Without that option, text keeps the existing Nebius and Gemini paths. The renderer uses the component definitions described in the embedded prompt. Island performs local post-parse validation and can request two repairs. Gateway-side automatic correction is not configured.

Each window owns a cancellation token. New generations supersede previous streams. Model switches reset the text buffer. The host waits for the stage bridge before timing validation. The renderer keeps the previous edit outside the candidate until a valid parse. A failed edit restores the prior history entry. The Win32 wrapper disposes its WebView and stops the backdrop timer when closed.

## Saving and restoring

`WidgetLibrary.cs` snapshots code, theme, placement, manual sizing and per-window state. `widgetState.ts` sends coalesced field changes. Each state field records an initial-value signature so a changed AI default can replace an older value. Pinned widgets autosave while idle. In-progress generations cannot replace a saved item. An explicit workspace save serializes its members into one versioned record. Reopening a workspace assigns a new group so two copies can run side by side.

The store uses `%APPDATA%\Island\library-v2.json` and replaces it via a temporary file. Invalid JSON is moved aside as a backup. Imports accept up to 24 declarative members and exclude interactive HTML. The library draws layout previews from member geometry and widget types. It needs no desktop screenshot.

The host scopes bus delivery by workspace. A newly mounted progress window asks siblings to replay their most recent task, quiz and session summaries. Shared state patches are retained in member snapshots. Live playback and audio contexts are intentionally recreated only when requested.

## Local processing

Analytics reads delimited files and the first numbered worksheet in XLSX archives without running formulas. Cached formula values are usable. File size is capped at 512 KB, with 5,000 data rows and 128 columns. The chart samples the first 24 filtered rows. Statistics and exports use all filtered rows. Windows CPU and network samples are reused briefly between callers. Disk I/O and GPU engine metrics come from optional WMI counters queried outside the UI thread. Absent counters are hidden.
