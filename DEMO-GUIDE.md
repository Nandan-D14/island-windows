# Island — 60-Second Buildathon Demo Guide

**Positioning:** *"Your screen is the prompt. Your desktop is the answer."*

## A quick offline example

Open the assistant and choose **Force lab**. Ask how much pull it takes to move a 10 kg block. Drag **Pull** from 80 N down to 30 N and back up slowly. At 30° and a friction coefficient of 0.4, the block starts moving just above 36.8 N. Expand **Show the math** to explain the change. No model key is needed.

## Pre-Flight Checklist
- Ensure `dotnet build -c Release` succeeds (or run `bin\Release\net9.0-windows10.0.19041.0\Island.exe`).
- For a live screen demo, configure Gemini locally and enable screen access. Show only a prepared equation, such as `y = a * sin(b * x)`. Avoid private content. Open and close a local example before recording to warm WebView2.
- For an offline rehearsal, use the demo commands and explicitly label their content as examples. If generation takes longer than the suggested timing, show the wait or identify the cut.
- Offline instant demos available without any key: `/demo study`, `/demo focus`, `/demo graph`, `/demo analytics`, `/demo system`, `/demo color`, `/demo travel`, `/demo groove`.

## 60-Second Script

| Time | Action | Expected Result |
| :--- | :--- | :--- |
| **0–5s** | Clean Windows desktop with the Island pill docked at top-center. | Pill shows time, weather, battery, and privacy dots. |
| **5–12s** | Press `Ctrl+Shift+W` (or type `/screen`) and drag a rectangle around a math equation in a document. | `ScreenToWidgetOverlay` shows the cropped region preview + prompt bar. |
| **12–22s** | Enter *"Graph this with sliders for a and b"* and press Enter (or `/demo graph` offline). | Floating Liquid Glass `LiquidGraphWidget` streams onto the desktop. |
| **22–30s** | Drag the `a` and `b` variable sliders, hover for `(x, y)` + `f'(x)` crosshair, and toggle derivative curve. | The graph and derivative redraw. Click a point to retain its coordinates. |
| **30–40s** | Type `/demo study` and identify it as the built-in study example. | 4 synchronized widgets appear: **Focus**, **Study plan**, **Flashcards**, and **Study Progress**. |
| **40–50s** | Check off a task in **Study plan**; answer a question in **Flashcards**. | **Study Progress** updates live across widgets via `widgetBus`; missed cards offer `+ Add to tasks`. |
| **50–56s** | Click **Sparkles (`Ctrl+E`)** on a widget to morph it with AI, or click **Pin** to persist it. | Inline morph bar transforms the widget in place with Undo/Redo support. |
| **56–60s** | Press `Ctrl+Shift+S` in the study group and type `hide widgets`. Use `Ctrl+S` for a single widget. | Clean desktop restored; pinned widgets auto-restore on restart. |
