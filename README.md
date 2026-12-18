<div align="center">

  <img src="logo.png" alt="Island Logo" width="128" height="128" />

  # Island for Windows
  
  **An elegant Dynamic Island & multimodal Gemini AI companion for Windows 10 & 11.**

  [![Version](https://img.shields.io/badge/version-1.5.3-blue.svg?style=flat-square)](https://github.com/Nandan-D14/island-windows/releases)
  [![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20(x64)-0078D6.svg?style=flat-square&logo=windows)](https://github.com/Nandan-D14/island-windows)
  [![.NET](https://img.shields.io/badge/.NET-9.0-512BD4.svg?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/download/dotnet/9.0)
  [![License](https://img.shields.io/badge/license-PolyForm%20Noncommercial-green.svg?style=flat-square)](LICENSE)
  [![AI](https://img.shields.io/badge/AI-Google%20Gemini%20Live-orange.svg?style=flat-square&logo=google)](https://ai.google.dev/)

  <p align="center">
    <a href="#-quick-download--try-it"><b>Download Island (.zip)</b></a> •
    <a href="#-features"><b>Features</b></a> •
    <a href="#-getting-started"><b>Getting Started</b></a> •
    <a href="#-system-controls--tools"><b>PC Controls</b></a> •
    <a href="#-building-from-source"><b>Build Source</b></a> •
    <a href="#-license"><b>License</b></a>
  </p>

</div>

---

## Answer without speaking

When Gemini needs a choice or a missing detail, it can open a compact question panel. Choose one option, select several, or type a custom answer. **Send answer** shares the answer with Gemini. **Esc** or **Cancel** dismisses it without sharing your selection. To try the local version, open **Set up widgets** in the assistant.

## Burn the Chat · Windows widgets

Open the assistant and choose **Force lab**. Lower the pull from 80 N to 30 N. The arrows shrink and the block stays at rest. Choose **Show the math** to see why. Use **Focus this widget** to hide other widgets temporarily. Click it again to restore them.

**Build this checkout for the new widgets.** The older public release linked below predates this work. See [build instructions](#-building-from-source), the [one-minute demo](DEMO-GUIDE.md), [architecture](ARCHITECTURE.md) and [test record](PROGRESS.md).

| Try in Island | What to do |
| --- | --- |
| **Set up widgets** or `/demo input` | Pick multiple tools, type a city if you chose Forecast, then choose Desktop only or Float above apps. Cancel exits without applying changes. |
| `force lab` or `calculator` | Open an interactive tool locally without an AI call. |
| `weather in Bengaluru` or `news` | Pick a forecast day or open an article. Uses Open-Meteo or BBC World online. A forecast without a city uses approximate location. |
| `Ctrl+Shift+W` or `/screen` | Drag a region, adjust its lower-right corner and check the preview. Enter sends the selection to Gemini. Esc cancels. |
| `/demo graph` | Edit an equation, move the amplitude slider and click a point. Press Escape on the plot to clear it. |
| `/demo study` | Start the timer, complete a task and answer a quiz question. Send a missed question back to the task list. |
| `/demo focus` | Choose rain, surf or wind. Enable **Sync timer** to start and pause the ambience with a focus session. |
| `/demo analytics` | Load a CSV, TSV or XLSX, choose axes and export the filtered rows as CSV or JSON. |
| `/demo color`, `/demo travel`, `/demo system` | Save a palette, adjust a trip budget or inspect local Windows measurements. |
| `/demo groove` | Start the sequencer, adjust live effects and export a WAV. |

The demo commands use local examples. They work without AI credentials. For a live image use a Gemini key in Island settings. Text widgets support the existing Gemini and Nebius configuration. The native process can opt into OpenUI Gateway with `ISLAND_OPENUI_GATEWAY_MODEL` and `THESYS_API_KEY` in its environment. Leave the model variable unset to use the default providers. No provider credential belongs in the renderer or a widget export.

Use **Ctrl+S** for the current widget, **Ctrl+Shift+S** for its workspace and **Ctrl+E** to request an edit. **Ctrl+Z** and **Ctrl+Y** undo and redo widget edits. Type `open library` to reopen, rename, export or import a saved layout. Use **⋯ → Pin to desktop** or type `pin widget` to save the current widget and restore it when Island starts. It hides while an app has focus. Press **Win+D** to view the desktop. Choose **⋯ → Float above apps** or type `unpin widget` to stop restoring it. **Save Widget** alone stores a library copy. Saved layouts may contain personal data. Review exported files before sharing.

## 🚀 Quick Download & Try It

Get up and running in under a minute — no complicated installer required!

| Distribution Package | Download Link | Notes |
| :--- | :--- | :--- |
| **Island v1.5.3 (Portable / Installer Zip)** | [**Download Island-v1.5.3-Windows-x64.zip**](https://github.com/Nandan-D14/island-windows/releases/download/v1.5.3/Island-v1.5.3-Windows-x64.zip) | Single-file executable ready to run |

### ⚡ 30-Second Quick Start:
1. **[Download the ZIP archive](https://github.com/Nandan-D14/island-windows/releases/download/v1.5.3/Island-v1.5.3-Windows-x64.zip)** and extract it to any folder.
2. Double-click **`Island.exe`**:
   - Click **Yes** to install it into your user profile (creates a Start Menu shortcut and auto-starts with Windows).
   - Or click **No** to run it in **100% portable mode** without modifying your system.
3. Move your mouse to the **top-center of your screen** — the Dynamic Island will smoothly glide open!
4. Click the **Gear icon (Settings)** to enter your free [Google Gemini API Key](https://aistudio.google.com/app/apikey).

---

## ✨ Features

### 🏝️ Fluid Dynamic Island Interface
* **Discreet Floating Pill**: Sits silently at the top of your monitor and auto-hides when you're working or gaming.
* **Liquid Animations**: Expands smoothly on hover or hotkey into an all-in-one control center.
* **Now Playing Widget**: Displays current track name, artist, interactive playback controls, and album art.
* **Real-time System Stats**: Live CPU load, RAM usage, Wi-Fi status, and battery percentage right in the notch.

### 🧠 Gemini Multimodal Intelligence
* **Conversational AI**: Powered by Google's Gemini models for intelligent search, summaries, translations, and answers.
* **Real-time Web Search**: Island queries the web directly for live scores, breaking news, weather forecasts, and stock prices.
* **Memory & Natural Context**: Talks naturally like a helpful companion, adapting to your language (English, Hindi, Kannada, and more).

### 🎙️ Gemini Live Voice Assistant
* **Bidirectional Voice Streaming**: Low-latency voice conversations powered by the Gemini Live API.
* **Wake Word Detection**: Simply say *"Hey Gemini"* to wake up the assistant completely hands-free.
* **Smart Audio Ducking**: Automatically attenuates background music and media playback while speaking with Gemini.
* **Visual Sound Waveforms**: Real-time reactive waveform animations while listening and responding.

### 👁️ Screen Vision ("Look at my screen")
* **Visual Contextual Q&A**: Ask Gemini: *"What does this error message mean?"*, *"Summarize this article"*, or *"Debug this code"*. Island captures your screen and answers instantly.
* **Live Screen Sharing**: Stream your screen live during voice sessions for real-time guidance.
* **Built-in Color Picker**: Pick any pixel on your monitor and automatically copy the hex code.

### 🎛️ Native PC Control & Tools
Island can interact with Windows natively through secure, verified tool calls:
* 🔊 **Audio**: Set volume percentage, mute/unmute, adjust audio relatively (*"make it a bit louder"*).
* ☀️ **Display**: Adjust screen brightness with precision.
* 📶 **Connectivity**: Toggle Wi-Fi and Bluetooth on or off.
* ⏱️ **Focus & Timers**: Countdown timers, stopwatch, and a Pomodoro **Focus Mode** that silences distractions.
* 🔒 **Power & Security**: Lock your PC, initiate sleep, restart, or power down safely.
* 📁 **Navigation**: Launch installed apps, open system folders (Downloads, Documents, Desktop), or visit URLs.

### 📋 Productivity Hub
* **To-Do List**: Manage daily tasks with natural voice commands (*"Add buy milk to my todos"*).
* **Quick Scratchpad Notes**: Jot down phone numbers, code snippets, and ideas on the fly.
* **Smart Shelf**: Drag-and-drop temporary storage for images, snippets, and files.
* **Markdown Chat Drawer**: Full conversation view with rich markdown formatting, copy buttons, and code blocks.

### 📱 Phone Remote Control
* Scan the generated QR code in Island using your smartphone browser to access a sleek mobile remote over your local network.

---

## 🛠️ System Requirements

* **OS**: Windows 10 (version 19041 / 20H1 or newer) or Windows 11 (64-bit).
* **Runtime**: [.NET 9.0 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0) (x64).
* **Browser Runtime**: Microsoft Edge WebView2 (included with Windows 10 & 11).
* **Microphone & Speakers**: Required for Gemini Live voice features.

---

## ⌨️ Hotkeys & Shortcuts

| Shortcut | Action |
| :--- | :--- |
| **Double-tap <kbd>Alt</kbd>** | Activate Gemini Voice / Wake Island *(Configurable to <kbd>Ctrl</kbd> or Off)* |
| **Hover Top-Center** | Expand the Dynamic Island control deck |
| **<kbd>Esc</kbd>** | Close Chat Popup / Cancel active voice or typing session |
| **<kbd>Enter</kbd>** | Submit prompt in chat box or add task in To-Do list |

---

## 💻 Building from Source

If you prefer to compile Island yourself:

### 1. Clone the repository
```bash
git clone https://github.com/Nandan-D14/island-windows.git
cd island-windows
```

### 2. Restore and Build

The Windows app embeds the OpenUI desktop widget bundle. Build the bundle before compiling Island.

```powershell
npm --prefix openui-stage ci
openui-stage/node_modules/.bin/tsc.cmd --noEmit -p openui-stage/tsconfig.json
npm --prefix openui-stage run build
dotnet restore
dotnet build -c Release
```

The Release executable is `bin/Release/net9.0-windows10.0.19041.0/Island.exe`. Keep the files beside it. Windows needs the .NET 9 Desktop Runtime and WebView2 Runtime.

### Offline verification

Use Windows, PowerShell 7, Microsoft Edge and Playwright. After building, run these from the repository root with Playwright on the Node module path.

```powershell
node openui-stage/scripts/verify-island.cjs
pwsh -NoProfile -File openui-stage/scripts/native-smoke.ps1
```

The browser suite serves the compiled bundle on loopback, simulates host messages and writes images to `artifacts/verify`. The Windows smoke test compiles the production WebView2 window and library store with a separate test profile and a disabled desktop backdrop. It never starts the main assistant.

### Try the OpenUI groove studio

Run `dotnet run -c Release` and open Island's AI chat. Enter `/demo groove` to try the bundled groove and effects rack without a model key. Press Play, adjust the filter or toggle bypass in the separate rack, then slide to export a WAV to Downloads.

To try live generation, configure your Gemini key in Island's AI setup and enter “Make a four-bar lo-fi loop at 94 BPM with Rhodes chords, soft drums, and a separate live effects rack.” The model sends OpenUI Lang to the renderer in each desktop window. The groove synthesizes the loop locally and the rack applies effects while it plays.

### Package the tested Release build

Run `pwsh -NoProfile -File openui-stage/scripts/package-release.ps1` to create `artifacts/Island-OpenUI-Windows.zip`. The script publishes a single-file installer and verifies its archive entry with SHA-256. Extract the ZIP and open Island.exe.

### 3. Publish Single-File Executable
```bash
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ./publish
```

The resulting `Island.exe` will be generated in `./publish`.

---

## 🎛️ Command-Line Arguments

| Flag | Description |
| :--- | :--- |
| `Island.exe` | Default launch mode (prompts to install if run outside the install folder). |
| `Island.exe --portable` | Runs directly without checking or prompting for system installation. |
| `Island.exe --update` | Silently updates an existing installation. |
| `Island.exe --uninstall` | Completely removes Island from your system (Start Menu and App registration). |
| `Island.exe --quiet` | Suppresses confirmation dialogs during setup or uninstallation. |

---

## 📂 Architecture & Code Structure

```
Island/
├── MainWindow.xaml / .cs    # Main transparent overlay window, animations & pill layout
├── App.xaml / .cs           # Application entry point, single-instance mutex, CLI router
├── Gemini.cs                # Google Gemini API REST client & streaming protocol
├── Live.cs                  # Gemini Multimodal Live WebSocket client (voice & screen stream)
├── Assistant.cs             # Tool definitions, prompt engineering & tool execution dispatch
├── Abilities.cs             # Native Windows control (Volume, Brightness, Bluetooth, Wi-Fi)
├── WakeWord.cs              # Audio input capture & wake-word detection engine
├── VoiceUi.cs               # Sound visualizer & animated waveform rendering
├── ScreenGrab.cs / Shots.cs # Screen capture, snipping integration & image analysis
├── ChatPop.cs               # Detachable markdown chat drawer window
├── Shelf.cs                 # Drag-and-drop clipboard shelf & temporary file holder
├── Notes.cs                 # Persistent user scratchpad notes
├── Power.cs                 # Workstation lock, sleep, restart, shutdown handlers
├── Remote.cs                # Web server & QR code generator for phone remote control
├── Safety.cs                # Action verification & safety boundaries for tool execution
└── Installer.cs             # Zero-dependency self-installer and auto-updater
```

---

## 🤝 Contributing

Contributions, bug reports, and suggestions are warmly welcomed! Please read our [**Contributing Guide**](CONTRIBUTING.md) and [**Code of Conduct**](CODE_OF_CONDUCT.md) before submitting pull requests.

---

## 📜 License

This project is licensed under the **[PolyForm Noncommercial License 1.0.0](LICENSE)**.

* ✅ **Permitted**: Free for personal use, educational purposes, academic research, evaluation, and testing.
* ❌ **Prohibited**: Commercial exploitation, selling, leasing, or charging fees for the software or services derived from it without prior explicit written agreement.

Copyright © 2026 **Nandan-D14** and contributors.
