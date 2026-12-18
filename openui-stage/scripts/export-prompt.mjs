import fs from "node:fs";
import path from "node:path";
import { defineComponent } from "@openuidev/react-lang";
import { openuiLibrary, openuiPromptOptions } from "@openuidev/react-ui/genui-lib";
import { z } from "zod/v4";

const noop = () => null;

const LiquidGrooveWidget = defineComponent({
  name: "LiquidGrooveWidget",
  description:
    "Procedural 4-bar stereo WebAudio Groove & Live DSP Studio desktop widget. Compiles declarative OpenUI musical params (title, bpm, rootMidi, instrument: rhodes|piano|synth|chiptune|marimba|pluck|organ|pad, drumStyle: lofi|house|trap|dnb|boss|ambient|none, chords: number[][], melody: number[], lowpass, drive, delayMix, crackle, channel) into real live audio + 60fps FFT spectrum + BYO audio drop + Slide-to-Export .WAV.",
  props: z.object({
    title: z.string(),
    bpm: z.number().optional(),
    rootMidi: z.number().optional(),
    instrument: z.enum(["rhodes", "piano", "synth", "chiptune", "marimba", "pluck", "organ", "pad"]).optional(),
    drumStyle: z.enum(["lofi", "house", "trap", "dnb", "boss", "ambient", "none"]).optional(),
    chords: z.array(z.array(z.number())).optional(),
    melody: z.array(z.number()).optional(),
    lowpass: z.number().optional(),
    drive: z.number().optional(),
    delayMix: z.number().optional(),
    crackle: z.boolean().optional(),
    channel: z.string().optional(),
  }),
  component: noop,
});

const LiquidFxRackWidget = defineComponent({
  name: "LiquidFxRackWidget",
  description:
    "Separate draggable Liquid Glass 500-Series WebAudio DSP FX Rack desktop widget (Low-Pass, High-Pass, Tape Drive, Space Delay RangeSliders + Vinyl Rain & Bypass Switches) controlling a sibling LiquidGrooveWidget in real time with 0ms audio drop over channel.",
  props: z.object({
    title: z.string().optional(),
    lowpass: z.number().optional(),
    highpass: z.number().optional(),
    drive: z.number().optional(),
    delayMix: z.number().optional(),
    crackle: z.boolean().optional(),
    channel: z.string().optional(),
  }),
  component: noop,
});

const LiquidPianoWidget = defineComponent({
  name: "LiquidPianoWidget",
  description:
    "Native Apple Liquid Glass synth keyboard desktop widget (playable by mouse or A-K keys, WebGL2 GlassTabs voice selector Keys/Glass/Synth, octave shifter, broadcasts live notes over channel).",
  props: z.object({
    title: z.string().optional(),
    octave: z.number().optional(),
    channel: z.string().optional(),
  }),
  component: noop,
});

const LiquidDrumWidget = defineComponent({
  name: "LiquidDrumWidget",
  description:
    "Native Apple Liquid Glass 4-track 8-step Drum Machine desktop widget (WebGL2 GlassButton Play/Pause, WebGL2 RangeSlider BPM, GlassTabs presets lofi/house/trap, broadcasts live beats over channel).",
  props: z.object({
    title: z.string().optional(),
    bpm: z.number().optional(),
    preset: z.enum(["lofi", "house", "trap"]).optional(),
    channel: z.string().optional(),
  }),
  component: noop,
});

const LiquidAudioDeckWidget = defineComponent({
  name: "LiquidAudioDeckWidget",
  description:
    "Native Apple Liquid Glass 60fps Live Audio Spectrum Visualizer & Slide-to-Export .WAV Deck widget synced to sibling Piano & Drum widgets over channel.",
  props: z.object({
    title: z.string().optional(),
    channel: z.string().optional(),
  }),
  component: noop,
});

const LiquidClockWidget = defineComponent({
  name: "LiquidClockWidget",
  description:
    "Authentic macOS Tahoe Liquid Glass Clock desktop widget ('digital' giant thin SF Pro time + date, or 'analog' minimalist glass watch dial).",
  props: z.object({
    city: z.string().optional(),
    timezone: z.string().optional(),
    style: z.enum(["digital", "analog"]).optional(),
  }),
  component: noop,
});

const LiquidAmbientWidget = defineComponent({
  name: "LiquidAmbientWidget",
  description: "Ambient sounds with playback and volume. Use for rain, surf, wind and focus soundscapes.",
  props: z.object({ scene: z.enum(["rain", "surf", "wind"]).optional() }),
  component: noop,
});

const LiquidFocusWidget = defineComponent({
  name: "LiquidFocusWidget",
  description:
    "Authentic macOS circular progress ring Focus / Pomodoro Timer desktop widget with Play/Pause, Reset, and -5m/+5m duration buttons.",
  props: z.object({
    label: z.string().optional(),
    minutes: z.number().optional(),
    autoStart: z.boolean().optional(),
  }),
  component: noop,
});

const LiquidCalcWidget = defineComponent({
  name: "LiquidCalcWidget",
  description:
    "Authentic macOS edge-to-edge translucent Liquid Glass Calculator desktop widget.",
  props: z.object({
    label: z.string().optional(),
  }),
  component: noop,
});

const LiquidChecklistWidget = defineComponent({
  name: "LiquidChecklistWidget",
  description:
    "Authentic macOS Tahoe Reminders / Tasks Liquid Glass desktop widget using real WebGL2 circular Checkbox caps and bold remaining counter.",
  props: z.object({
    title: z.string(),
    items: z.array(z.object({ text: z.string(), done: z.boolean().optional() })),
  }),
  component: noop,
});

const LiquidMetricWidget = defineComponent({
  name: "LiquidMetricWidget",
  description:
    "Authentic Apple desktop metric / weather / stock / live-stat Liquid Glass widget tile with giant crisp SF Pro figure, optional sparkline curve, and clean compact rows.",
  props: z.object({
    label: z.string(),
    value: z.string(),
    subtitle: z.string().optional(),
    delta: z.string().optional(),
    sparkline: z.array(z.number()).optional(),
    rows: z.array(z.object({ left: z.string(), right: z.string() })).optional(),
    tone: z.enum(["ice", "emerald", "amber", "rose"]).optional(),
  }),
  component: noop,
});

const LiquidControlsWidget = defineComponent({
  name: "LiquidControlsWidget",
  description:
    "Authentic iOS 26 / macOS Tahoe Liquid Glass Control Center widget using real WebGL2 Switch toggles and RangeSlider refracting sliders.",
  props: z.object({
    title: z.string(),
    toggles: z.array(z.object({ label: z.string(), checked: z.boolean().optional(), color: z.string().optional() })).optional(),
    sliders: z.array(z.object({ label: z.string(), value: z.number(), min: z.number().optional(), max: z.number().optional() })).optional(),
  }),
  component: noop,
});

const InteractiveCanvas = defineComponent({
  name: "InteractiveCanvas",
  description:
    "ONLY for custom playable mini-games (Snake, 2048, Flappy, Pong) or bespoke physics/math canvas simulations not covered by the native Liquid*Widget components. Keep it ultra-minimal, pure transparent background, ZERO web headers/toolbars, ZERO purple/indigo.",
  props: z.object({
    title: z.string(),
    subtitle: z.string().optional(),
    html: z.string(),
    height: z.number().optional(),
  }),
  component: noop,
});

const DiagramSvg = defineComponent({
  name: "DiagramSvg",
  description:
    "Full-bleed transparent vector SVG diagram renderer for Chemistry (molecules, rings, orbitals), Math (geometry, unit circles), Physics (forces, circuits), and architecture flowcharts. Use crisp bright crystal/ice/emerald/amber/white strokes (#f8fafc, #38bdf8, #34d399, #fbbf24, #fb7185) — NEVER purple/indigo.",
  props: z.object({
    title: z.string(),
    caption: z.string().optional(),
    svg: z.string(),
    height: z.number().optional(),
  }),
  component: noop,
});

const CopySnippet = defineComponent({
  name: "CopySnippet",
  description:
    "Minimal transparent Liquid Glass copyable formula / command / code snippet with a real Liquid Glass Copy button.",
  props: z.object({
    title: z.string(),
    label: z.string().optional(),
    code: z.string(),
    language: z.string().optional(),
  }),
  component: noop,
});

const GlassLiveBadge = defineComponent({
  name: "GlassLiveBadge",
  description:
    "Liquid Glass flowing marquee badge for live status pills (e.g. 'LIVE', 'SYNCED', 'PLAYING', 'REC').",
  props: z.object({
    text: z.string(),
    tone: z.enum(["ice", "emerald", "amber", "rose"]).optional(),
  }),
  component: noop,
});

const LiquidForcesWidget = defineComponent({
  name:"LiquidForcesWidget",
  description:"Newton's second law. A block on level ground pulled above horizontal. Arguments mass in kg (1–100), pull in N (0–500), angle in degrees (0–90), friction coefficient (0–1). Only for this physical model.",
  props:z.object({mass:z.number().optional(),pull:z.number().optional(),angle:z.number().optional(),friction:z.number().optional()}),
  component:noop,
});
const LiquidBriefWidget = defineComponent({
  name:"LiquidBriefWidget",
  description:"Live weather for optional city or BBC World headlines. The host retrieves the data.",
  props:z.object({feed:z.enum(["weather","news"]),city:z.string().optional()}),
  component:noop,
});

const LiquidGraphWidget = defineComponent({
  name: "LiquidGraphWidget",
  description:
    "Interactive mathematical graphing calculator with multiple equations, adjustable variable sliders (a, b, c, k...), pan/zoom, crosshair coordinate inspection, and numerical derivative curve toggle.",
  props: z.object({
    title: z.string().optional(),
    equations: z.array(z.object({ expr: z.string(), label: z.string().optional(), color: z.string().optional() })).optional(),
    variables: z.array(z.object({ name: z.string(), label: z.string().optional(), value: z.number(), min: z.number().optional(), max: z.number().optional(), step: z.number().optional() })).optional(),
    showDerivative: z.boolean().optional(),
    xMin: z.number().optional(),
    xMax: z.number().optional(),
  }),
  component: noop,
});

const LiquidFlashcardsWidget = defineComponent({
  name: "LiquidFlashcardsWidget",
  description:
    "Interactive 3D-flipping Flashcards & Multiple-Choice Quiz widget with mastery progress tracking, missed-question review queue, and live study workspace bus sync.",
  props: z.object({
    title: z.string(),
    cards: z.array(z.object({ front: z.string(), back: z.string(), choices: z.array(z.string()).optional(), answerIndex: z.number().optional() })),
    channel: z.string().optional(),
  }),
  component: noop,
});

const LiquidDataAnalyticsWidget = defineComponent({
  name: "LiquidDataAnalyticsWidget",
  description:
    "Smart Data Analytics widget supporting CSV/TSV drag-and-drop file parsing, interactive bar/line/area/pie/donut charts, column selection, text filtering, sortable table, summary statistics, and CSV export.",
  props: z.object({
    title: z.string().optional(),
    columns: z.array(z.string()),
    rows: z.array(z.record(z.string(), z.union([z.string(), z.number(), z.boolean(), z.null()]))),
    chartType: z.enum(["bar", "line", "area", "pie", "donut"]).optional(),
    labelCol: z.string().optional(),
    valueCol: z.string().optional(),
  }),
  component: noop,
});

const LiquidSystemMonitorWidget = defineComponent({
  name: "LiquidSystemMonitorWidget",
  description:
    "Live Windows System Monitor powered by real Win32 CPU, RAM, Disk, Battery, and Network telemetry with rolling sparklines.",
  props: z.object({
    title: z.string().optional(),
    compact: z.boolean().optional(),
  }),
  component: noop,
});

const LiquidColorStudioWidget = defineComponent({
  name: "LiquidColorStudioWidget",
  description:
    "Interactive Color Studio with Windows screen eyedropper, image dominant-color extractor, editable HSL sliders, CSS gradient generator, HEX/RGB/HSL copy, WCAG contrast checker, and saved palettes.",
  props: z.object({
    title: z.string().optional(),
    colors: z.array(z.string()).optional(),
  }),
  component: noop,
});

const LiquidTravelWidget = defineComponent({
  name: "LiquidTravelWidget",
  description:
    "Interactive Travel Planner with adjustable trip duration, travelers count, editable day-by-day itinerary, interactive category budget sliders, category breakdown bar, and live per-person calculations.",
  props: z.object({
    destination: z.string(),
    days: z.number().optional(),
    travelers: z.number().optional(),
    currency: z.string().optional(),
    itinerary: z.array(z.object({ day: z.number(), title: z.string(), notes: z.string().optional() })).optional(),
    budget: z.object({ stay: z.number().optional(), food: z.number().optional(), transport: z.number().optional(), activities: z.number().optional() }).optional(),
  }),
  component: noop,
});

const LiquidStudyProgressWidget = defineComponent({
  name: "LiquidStudyProgressWidget",
  description:
    "Synchronized Study Progress Tracker widget that listens to sibling Focus Timer, Checklist, and Flashcards widgets over the 'study' bus.",
  props: z.object({
    title: z.string().optional(),
    channel: z.string().optional(),
  }),
  component: noop,
});

const extended = openuiLibrary.extend({
  components: {
    add: [
      { component: LiquidGrooveWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidFxRackWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidPianoWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidDrumWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidAudioDeckWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidClockWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidAmbientWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidFocusWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidCalcWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidChecklistWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidMetricWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidControlsWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: InteractiveCanvas, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: DiagramSvg, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: CopySnippet, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: GlassLiveBadge, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidForcesWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidBriefWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidGraphWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidFlashcardsWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidDataAnalyticsWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidSystemMonitorWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidColorStudioWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidTravelWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
      { component: LiquidStudyProgressWidget, slots: ["Card", "TabItem", "AccordionItem", "Modal"] },
    ],
  },
});

const prompt = extended.prompt(openuiPromptOptions);
const outDir = path.resolve(process.cwd(), "dist");
fs.mkdirSync(outDir, { recursive: true });
fs.writeFileSync(path.join(outDir, "openui-prompt.txt"), prompt, "utf8");
console.log(`Wrote extended official OpenUI prompt (${prompt.length} chars) to dist/openui-prompt.txt`);
