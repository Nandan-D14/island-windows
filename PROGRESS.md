# Island — Burn The Chat OpenUI Buildathon 2026 Progress Log

## 1.5.6 · Questions and desktop-only widgets

- Follow-up pin test passed in an isolated profile. The test clicks Pin to desktop in the WebView2 menu, checks the file written by the real WidgetLibrary handler, starts a second test host, and verifies the saved slider value on reveal. Float above apps clears the persisted pin. This exercises the app's display logic without switching the user's Windows desktop.
- Added a compact WPF question panel and Gemini ask_input tool for text, single choice, multiple choices and custom responses. Answers require submission. The live session suppresses microphone audio while the panel is open. The local Set up widgets flow (or /demo input) uses the same panel, without a model call.
- Pin to desktop saves state and placement. Island tracks foreground changes, hides desktop pins while using applications and restores without activation. Explicit Hide and Solo remain distinct. Float above apps removes startup pinning. Existing pins follow desktop-only behavior.
- Fixed a cold-start timeout observed with a hidden WebView2. The window queues messages and initializes the renderer on first display.
- Passed TypeScript, Vite, .NET Release (20 warnings), Edge regressions and isolated WPF/WebView2 smoke checks for typed, radio, checkbox, custom and cancelled answers, desktop visibility transitions, hidden startup, floating and library round trip. WPF sample images are in artifacts/verify/question*.png.
- Packaged Island-Setup-1.5.6.exe and Island-OpenUI-Windows.zip and verified installer hashes. The installed app was left unchanged. Live Gemini responses, physical Win+D and foreground switching on the user's desktop, and the in-place update were not exercised.

## 1.5.5 · Compact desktop tools

- The assistant now offers Screen to widget, Force lab, Calculator, Forecast and Headlines. Direct tools bypass Gemini. The model instructions favor short answers for questions and a single interactive tool for a task.
- The level-ground force lab models a block starting at rest with equal static and kinetic coefficients. It includes four sliders, force vectors and optional calculations. The forecast uses Open-Meteo. Headlines links to BBC World. Focus temporarily hides other widgets.
- TypeScript, Vite, prompt export, .NET Release (20 warnings) and full Edge regression passed. All four new layouts and interactions passed with simulated browser scale factors of 1, 1.25, 1.5 and 2. The screenshot in artifacts/verify/desk-revision.png uses fixture data.
- Isolated WPF/WebView2 test passed. Verified 80 N to 30 N, focus and restore, live forecast for Bengaluru, three BBC articles and library round trip. Set ISLAND_TEST_FEEDS=1 to include the online providers when running openui-stage/scripts/native-smoke.ps1.
- Packaged artifacts/Island-OpenUI-Windows.zip. Verified the installer hash. Left the existing 1.5.4 installation running to preserve open work. Physical cross-monitor scaling, live Gemini, voice and an in-place update remain untested in this pass.

## Island integration pass

- Baseline verified locally with TypeScript, the Vite bundle, prompt export and .NET 9 Release build (20 warnings).
- Verified in Edge with the built bundle and simulated host routing. Study progress opened at 1/4 tasks, reached 2/4 and 1/2 quiz answers, ignored a different workspace, and restored checklist state. Graph, analytics, color, travel, system, groove and FX demos mounted.
- Verified with real WPF/WebView2 in an isolated profile using `openui-stage/scripts/native-smoke.ps1`. Edited a checkbox, saved, reopened in another window, unpinned and deleted. Cold startup reached first validation in 13.8 s. Generation now waits for renderer readiness before starting its separate validation timeout.
- Implemented region resizing, explicit screen permissions, Gemini image routing, renderer repair, linked request cancellation and per-window model tracking. Live services were not called.
- Completed initial fixes to isolate simultaneous study sessions, deliver initial progress to late joiners, restore interactive state and correct pin/unpin persistence. The earlier phase list below records implementation history, not end-to-end verification.
- The running desktop instance was left alone. Live voice, real multi-monitor capture, and paid model calls remain unverified.

**Track:** Best Application (14-inch MacBook Pro M5 Max)  
**Positioning:** *"Your screen is the prompt. Your desktop is the answer."*

## Latest verification

Both integration suites passed after the final changes. The Edge suite also verified a simulated interrupted stream, saved-palette recall and synchronized ambient playback controls. Native WebView2 validated its first render in 1,612 ms and finished in 3,080 ms on the last run, including shared state round-trip and a library preview check. These measurements vary with startup conditions.

## Verification and remaining work

- Release rebuilt on Windows with the installed .NET 9 SDK. TypeScript, Vite, embedded prompt export and Release compilation passed. The renderer is 5,001.75 kB, or 1,208.80 kB compressed. The prompt contains 45,024 characters. Compilation reported 20 warnings and zero errors.
- Edge exercised timer sync, missed-question task creation, undo/redo, chart type commands, CSV and XLSX import, filtered export paths, fractional graph controls, selected points, palette save/recall, library geometry previews and actual RIFF/WAVE generation. The system monitor used injected measurements in the browser test. This test did not listen to audio.
- Native checks used an isolated WPF host. Live Windows disk and GPU counters are optional and still need device-level checks. An isolated store round trip does not cover full application shutdown and startup.
- New optional text routing through OpenUI Gateway uses a native environment setting. Existing routes remain available. Live Gemini, Nebius, Gateway and microphone requests have not been run. Do not use paid providers without approval.
- Remaining checks include a physical mixed-DPI setup, real desktop crop and live generation, real microphone commands, full-app restart, and long-running memory use. The Priority B collection remains incomplete. The demo guide describes a rehearsal, not a recorded submission.
- Reproduce with the commands in README.md. Local screenshots are under `artifacts/verify/`.

## Earlier build record
- `npx --prefix openui-stage tsc --noEmit -p openui-stage/tsconfig.json`: **PASS (0 errors)**
- `npm --prefix openui-stage run build`: **PASS** (`dist/index.html` 4,981 kB + `dist/openui-prompt.txt` 45,024 chars)
- `dotnet build -c Release`: **PASS (0 errors)**
- Headless Chrome CDP UI verification (`verify-ui.mjs`): **5/5 widgets rendered, 0 runtime exceptions, 0 horizontal overflow**, visually inspected via PNG screenshots (`artifacts/verify/01_graph.png` through `05_travel.png`).

## Earlier implementation notes
- [x] **Phase 1 — Unified Design System & Widget Shell**
  - Fixed pre-existing TypeScript error in `openui-stage/src/components/liquid-glass/glass-dialog.tsx`.
  - Created `openui-stage/src/designTokens.css` (dark & light desktop tokens, tabular numerals, spring motion, reduced-motion support).
  - Upgraded `openui-stage/src/App.tsx` with hover/focus contextual controls (Edit with AI, Undo/Redo, Pin, Resize presets, Save, Duplicate, Refresh, Collapse, Hide, Close) and keyboard shortcuts (`Ctrl+E`, `Ctrl+Z`, `Ctrl+Y`, `Ctrl+S`, `Escape`).
- [x] **Phase 2 — Screen-to-Widget**
  - Added `ScreenToWidgetOverlay` (`ScreenToWidget.cs`) with multi-monitor virtual desktop support, per-monitor DPI cropping, `WDA_EXCLUDEFROMCAPTURE`, Escape to cancel, live region preview + instruction prompt bar, and `Ctrl+Shift+W` global shortcut + `/screen` command.
  - Enforced strict untrusted-data framing for screen content.
- [x] **Phase 3 — Generative Workspaces & Typed `widgetBus`**
  - Upgraded `widgetBus.ts` + `OpenUiControl.cs` (`BroadcastWidgetBus`) with `workspaceId` isolation, `widgetId`, `eventId` deduplication, and shared workspace state snapshots.
  - Wired synchronized `/demo study` workspace (`Focus` + `Study plan` + `Flashcards` + `Study Progress`).
- [x] **Phase 4 — Morphing AI Edits & Undo/Redo**
  - Added inline `Edit with AI` morph bar in `App.tsx`, `MorphWidgetAsync` in `OpenUiControl.cs` preserving form/interaction state, and 20-step Undo/Redo history.
- [x] **Phase 5 — Priority A High-Value OpenUI Widgets**
  - `LiquidGraphWidget` (`src/widgets/GraphWidget.tsx` + `src/safeMath.ts` zero-`eval` parser + numerical derivative)
  - `LiquidFlashcardsWidget` (`src/widgets/FlashcardsWidget.tsx` — 3D flip, MCQ quiz, missed-card review, study bus sync)
  - `LiquidDataAnalyticsWidget` (`src/widgets/DataAnalyticsWidget.tsx` — CSV/TSV drag-and-drop, Bar/Line/Area/Pie/Donut charts, filter, sortable table, CSV export)
  - `LiquidSystemMonitorWidget` (`src/widgets/SystemMonitorWidget.tsx` — real Win32 CPU/RAM/Disk/Battery/Network telemetry via `Stats`)
  - `LiquidColorStudioWidget` (`src/widgets/ColorStudioWidget.tsx` — Windows screen eyedropper, image color extractor, HSL sliders, gradient CSS, WCAG contrast)
  - `LiquidTravelWidget` (`src/widgets/TravelWidget.tsx` — duration/travelers, budget sliders, category breakdown, editable itinerary)
  - `LiquidStudyProgressWidget` (`src/widgets/StudyProgressWidget.tsx` — live study workspace aggregator)
  - Synced all schemas 1:1 in `islandLibrary.tsx` and `scripts/export-prompt.mjs`.
- [x] **Phase 6 — Versioned Persistent Library**
  - Implemented `OpenUiLibraryStore` v2 (`%APPDATA%\Island\library-v2.json`) with migration from `saved-openui.json`, pinned-to-desktop auto-restore on startup, geometry/theme persistence, and `StripSecrets()` API-key redaction.
- [x] **Phase 7, 8 & 9 — Voice Tools, Reliability & Shared WebView2**
  - Added `openui_update_state` tool + expanded `openui_manage` (`move`, `resize`, `pin`, `unpin`, `duplicate`, `close_except`).
  - Replaced per-widget `CoreWebView2Environment.CreateAsync` with a thread-safe shared `CoreWebView2Environment` singleton.
- [x] **Phase 10 — Documentation**
  - Created `ARCHITECTURE.md`, `DEMO-GUIDE.md`, and updated `PROGRESS.md`.
