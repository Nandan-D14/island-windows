import { useWidgetState } from "./widgetState";
import React, { useEffect, useMemo, useRef, useState } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { z } from "zod/v4";
import {
  GlassButton,
  GlassButtonGroup,
  GlassButtonGroupItem,
  GlassTabs,
  GlassSlideToConfirm,
} from "@/components/liquid-glass";
import { Switch } from "@/components/liquid-glass/controls/Switch";
import { RangeSlider } from "@/components/liquid-glass/controls/RangeSlider";
import { Play, Pause, RotateCcw, Check, ListChecks, X, Plus, Minus, Volume2, Download } from "lucide-react";
import { emitWidgetBus, subscribeWidgetBus, downloadToWindows } from "./widgetBus";
import { evaluateMathExpression } from "./safeMath";

// Shared Web Audio helper
let sharedAudioCtx: AudioContext | null = null;
function getAudioCtx(): AudioContext {
  if (!sharedAudioCtx) {
    const AC = window.AudioContext || (window as any).webkitAudioContext;
    sharedAudioCtx = new AC();
  }
  if (sharedAudioCtx.state === "suspended") sharedAudioCtx.resume();
  return sharedAudioCtx;
}

// ============================================================================
// 1. LiquidPianoWidget — Tactile Apple Liquid Glass Synth Keyboard
// ============================================================================
export const LiquidPianoWidget = defineComponent({
  name: "LiquidPianoWidget",
  description:
    "Native Apple Liquid Glass synth keyboard desktop widget. Playable by mouse or computer keys A-K, with WebGL2 GlassTabs timbre selector (Keys/Glass/Synth) and octave shifter. Broadcasts played notes live to sibling widgets over channel (default 'music'). Use as a standalone modular widget!",
  props: z.object({
    title: z.string().optional(),
    octave: z.number().optional(),
    channel: z.string().optional(),
  }),
  component: ({ props }) => {
    const channel = props.channel || "music";
    const [octave, setOctave] = useWidgetState("appleWidgets.octave", () => Math.min(6, Math.max(2, Math.round(props.octave ?? 4))));
    const [voice, setVoice] = useWidgetState<"keys" | "glass" | "synth">("appleWidgets.voice", "keys");
    const [activeKey, setActiveKey] = useState<string | null>(null);
    const [lastNote, setLastNote] = useState<string>("A–K");

    const whites = useMemo(() => {
      const mul = Math.pow(2, octave - 4);
      return [
        { n: `C${octave}`, f: 261.63 * mul, k: "a" },
        { n: `D${octave}`, f: 293.66 * mul, k: "s" },
        { n: `E${octave}`, f: 329.63 * mul, k: "d" },
        { n: `F${octave}`, f: 349.23 * mul, k: "f" },
        { n: `G${octave}`, f: 392.0 * mul, k: "g" },
        { n: `A${octave}`, f: 440.0 * mul, k: "h" },
        { n: `B${octave}`, f: 493.88 * mul, k: "j" },
        { n: `C${octave + 1}`, f: 523.25 * mul, k: "k" },
      ];
    }, [octave]);

    const blacks = useMemo(() => {
      const mul = Math.pow(2, octave - 4);
      return [
        { n: `C#${octave}`, f: 277.18 * mul, k: "w", left: "9.8%" },
        { n: `D#${octave}`, f: 311.13 * mul, k: "e", left: "22.4%" },
        { n: `F#${octave}`, f: 369.99 * mul, k: "t", left: "47.6%" },
        { n: `G#${octave}`, f: 415.3 * mul, k: "y", left: "60.2%" },
        { n: `A#${octave}`, f: 466.16 * mul, k: "u", left: "72.8%" },
      ];
    }, [octave]);

    const playNote = (note: string, freq: number) => {
      const ctx = getAudioCtx();
      const now = ctx.currentTime;
      const o1 = ctx.createOscillator();
      const o2 = ctx.createOscillator();
      const g = ctx.createGain();
      if (voice === "keys") {
        o1.type = "triangle";
        o2.type = "sine";
        o1.frequency.value = freq;
        o2.frequency.value = freq * 2;
      } else if (voice === "glass") {
        o1.type = "sine";
        o2.type = "sine";
        o1.frequency.value = freq;
        o2.frequency.value = freq * 3;
      } else {
        o1.type = "sawtooth";
        o2.type = "triangle";
        o1.frequency.value = freq;
        o2.frequency.value = freq * 0.5;
      }
      g.gain.setValueAtTime(0.001, now);
      g.gain.linearRampToValueAtTime(0.28, now + 0.012);
      g.gain.exponentialRampToValueAtTime(0.001, now + 0.58);
      o1.connect(g);
      o2.connect(g);
      g.connect(ctx.destination);
      o1.start(now);
      o2.start(now);
      o1.stop(now + 0.6);
      o2.stop(now + 0.6);

      setActiveKey(note);
      setLastNote(note);
      setTimeout(() => setActiveKey((c) => (c === note ? null : c)), 160);
      emitWidgetBus(channel, { kind: "note", note, freq, voice, ts: Date.now() });
    };

    useEffect(() => {
      const all = [...whites, ...blacks];
      const onKey = (e: KeyboardEvent) => {
        if (e.repeat) return;
        const found = all.find((x) => x.k === e.key.toLowerCase());
        if (found) playNote(found.n, found.f);
      };
      window.addEventListener("keydown", onKey);
      return () => window.removeEventListener("keydown", onKey);
    }, [whites, blacks, voice]);

    return (
      <div className="aw-root aw-piano">
        <div className="aw-row-between">
          <div className="aw-row-gap">
            <span className="aw-label">{props.title || "Piano"}</span>
            <span className="aw-muted-mono">{lastNote}</span>
          </div>
          <div className="aw-row-gap">
            <GlassTabs
              aria-label="Synth Voice"
              size="sm"
              value={voice}
              onValueChange={(v) => setVoice(v)}
              options={[
                { value: "keys", label: "Keys" },
                { value: "glass", label: "Glass" },
                { value: "synth", label: "Synth" },
              ]}
            />
            <GlassButtonGroup material="clear" size="sm" tint={0.25} aria-label="Octave">
              <GlassButtonGroupItem aria-label="Octave Down" onClick={() => setOctave((o) => Math.max(2, o - 1))}>
                <Minus className="size-3" />
              </GlassButtonGroupItem>
              <GlassButtonGroupItem aria-label="Octave Up" onClick={() => setOctave((o) => Math.min(6, o + 1))}>
                <Plus className="size-3" />
              </GlassButtonGroupItem>
            </GlassButtonGroup>
          </div>
        </div>

        <div className="aw-piano-keys">
          {whites.map((w) => (
            <button
              key={w.n}
              type="button"
              className={`aw-wkey ${activeKey === w.n ? "is-hit" : ""}`}
              onPointerDown={() => playNote(w.n, w.f)}
            >
              <span>{w.n}</span>
              <kbd>{w.k.toUpperCase()}</kbd>
            </button>
          ))}
          {blacks.map((b) => (
            <button
              key={b.n}
              type="button"
              style={{ left: b.left }}
              className={`aw-bkey ${activeKey === b.n ? "is-hit" : ""}`}
              onPointerDown={(e) => {
                e.stopPropagation();
                playNote(b.n, b.f);
              }}
            >
              {b.n.replace(/\d/, "")}
            </button>
          ))}
        </div>
      </div>
    );
  },
});

// ============================================================================
// 2. LiquidDrumWidget — Hardware-Grade Tactile Liquid Glass Beat Sequencer
// ============================================================================
const DRUM_PRESETS: Record<string, number[][]> = {
  lofi: [
    [1, 0, 0, 0, 1, 0, 1, 0],
    [0, 0, 1, 0, 0, 0, 1, 0],
    [1, 1, 1, 1, 1, 1, 1, 1],
    [1, 0, 0, 1, 0, 1, 0, 0],
  ],
  house: [
    [1, 0, 1, 0, 1, 0, 1, 0],
    [0, 0, 1, 0, 0, 0, 1, 0],
    [0, 1, 0, 1, 0, 1, 0, 1],
    [1, 0, 0, 1, 0, 0, 1, 0],
  ],
  trap: [
    [1, 0, 0, 1, 0, 0, 1, 0],
    [0, 0, 0, 0, 1, 0, 0, 0],
    [1, 1, 0, 1, 1, 1, 0, 1],
    [1, 0, 0, 0, 0, 1, 0, 0],
  ],
};

function triggerDrum(ctx: BaseAudioContext, dest: AudioNode, track: number, now: number) {
  if (track === 0) {
    const o = ctx.createOscillator(), g = ctx.createGain();
    o.frequency.setValueAtTime(148, now);
    o.frequency.exponentialRampToValueAtTime(42, now + 0.13);
    g.gain.setValueAtTime(0.85, now);
    g.gain.exponentialRampToValueAtTime(0.001, now + 0.16);
    o.connect(g); g.connect(dest); o.start(now); o.stop(now + 0.17);
  } else if (track === 1) {
    const o = ctx.createOscillator(), g = ctx.createGain();
    o.type = "triangle";
    o.frequency.setValueAtTime(215, now);
    g.gain.setValueAtTime(0.42, now);
    g.gain.exponentialRampToValueAtTime(0.001, now + 0.1);
    o.connect(g); g.connect(dest); o.start(now); o.stop(now + 0.11);
  } else if (track === 2) {
    const o = ctx.createOscillator(), g = ctx.createGain();
    o.type = "square";
    o.frequency.setValueAtTime(6400, now);
    g.gain.setValueAtTime(0.10, now);
    g.gain.exponentialRampToValueAtTime(0.001, now + 0.036);
    o.connect(g); g.connect(dest); o.start(now); o.stop(now + 0.04);
  } else {
    const o = ctx.createOscillator(), g = ctx.createGain();
    o.type = "sawtooth";
    o.frequency.setValueAtTime(110, now);
    g.gain.setValueAtTime(0.20, now);
    g.gain.exponentialRampToValueAtTime(0.001, now + 0.21);
    o.connect(g); g.connect(dest); o.start(now); o.stop(now + 0.22);
  }
}

export const LiquidDrumWidget = defineComponent({
  name: "LiquidDrumWidget",
  description:
    "Native Apple Liquid Glass 4-track 8-step Drum Machine desktop widget with WebGL2 GlassButton Play/Pause, WebGL2 RangeSlider BPM control, and GlassTabs preset selector (lofi/house/trap). Broadcasts live beats over channel (default 'music').",
  props: z.object({
    title: z.string().optional(),
    bpm: z.number().optional(),
    preset: z.enum(["lofi", "house", "trap"]).optional(),
    channel: z.string().optional(),
  }),
  component: ({ props }) => {
    const channel = props.channel || "music";
    const [preset, setPreset] = useState<"lofi" | "house" | "trap">(props.preset || "lofi");
    const [bpm, setBpm] = useWidgetState("appleWidgets.bpm", () => Math.min(165, Math.max(70, Math.round(props.bpm ?? 116))));
    const [playing, setPlaying] = useState(false);
    const [step, setStep] = useState(-1);
    const [grid, setGrid] = useWidgetState<number[][]>("appleWidgets.grid", () => DRUM_PRESETS[props.preset || "lofi"].map((r) => [...r]));

    const gridRef = useRef(grid);
    gridRef.current = grid;
    const bpmRef = useRef(bpm);
    bpmRef.current = bpm;

    const trackMeta = [
      { name: "Kick", color: "rgba(56,189,248,0.72)" },
      { name: "Snare", color: "rgba(251,113,133,0.70)" },
      { name: "Hat", color: "rgba(251,191,36,0.72)" },
      { name: "Sub", color: "rgba(52,211,153,0.72)" },
    ];

    useEffect(() => {
      return subscribeWidgetBus((ch, payload) => {
        if (ch === channel && payload?.kind === "toggle_play") {
          setPlaying((p) => !p);
        }
      });
    }, [channel]);

    useEffect(() => {
      if (!playing) {
        setStep(-1);
        return;
      }
      let cur = 0;
      const tick = () => {
        const ctx = getAudioCtx();
        const hits: string[] = [];
        gridRef.current.forEach((row, ti) => {
          if (row[cur]) {
            triggerDrum(ctx, ctx.destination, ti, ctx.currentTime);
            hits.push(trackMeta[ti].name);
          }
        });
        setStep(cur);
        emitWidgetBus(channel, { kind: "beat", step: cur, hits, bpm: bpmRef.current, tracks: gridRef.current });
        cur = (cur + 1) % 8;
      };
      tick();
      const id = window.setInterval(tick, (60000 / bpm) / 2);
      return () => clearInterval(id);
    }, [playing, bpm, channel]);

    const toggleCell = (ti: number, si: number) => {
      setGrid((prev) => {
        const next = prev.map((r, i) => (i === ti ? r.map((v, j) => (j === si ? (v ? 0 : 1) : v)) : r));
        emitWidgetBus(channel, { kind: "pattern", bpm, tracks: next });
        return next;
      });
    };

    const pickPreset = (p: "lofi" | "house" | "trap") => {
      setPreset(p);
      const next = DRUM_PRESETS[p].map((r) => [...r]);
      setGrid(next);
      emitWidgetBus(channel, { kind: "pattern", bpm, tracks: next });
    };

    return (
      <div className="aw-root aw-drums">
        <div className="aw-row-between">
          <div className="aw-row-gap">
            <GlassButton
              size="sm"
              material="clear"
              tint={playing ? 0.42 : 0.28}
              icon={playing ? <Pause className="size-3.5" /> : <Play className="size-3.5" />}
              iconPosition="start"
              onClick={() => setPlaying((p) => !p)}
            >
              {playing ? "Pause" : "Play"}
            </GlassButton>
            <GlassTabs
              aria-label="Drum Preset"
              size="sm"
              value={preset}
              onValueChange={pickPreset}
              options={[
                { value: "lofi", label: "Lo-Fi" },
                { value: "house", label: "House" },
                { value: "trap", label: "Trap" },
              ]}
            />
          </div>
          <span className="aw-muted-mono">{bpm} BPM</span>
        </div>

        <div className="aw-drum-grid">
          {trackMeta.map((tr, ti) => (
            <React.Fragment key={tr.name}>
              <span className="aw-track-lbl">{tr.name}</span>
              {grid[ti].map((on, si) => (
                <button
                  key={si}
                  type="button"
                  className={`aw-pad ${on ? "is-on" : ""} ${step === si ? "is-step" : ""}`}
                  style={on ? { background: tr.color } : undefined}
                  onClick={() => toggleCell(ti, si)}
                />
              ))}
            </React.Fragment>
          ))}
        </div>

        <div className="aw-slider-wrap">
          <RangeSlider
            label="Tempo"
            value={bpm}
            min={72}
            max={164}
            step={1}
            size="sm"
            color="#38bdf8"
            showValue={false}
            onChange={(v) => setBpm(Math.round(v))}
          />
        </div>
      </div>
    );
  },
});

// ============================================================================
// 3. LiquidAudioDeckWidget — Live 60fps Spectrum + Slide-to-Export .WAV Deck
// ============================================================================
export const LiquidAudioDeckWidget = defineComponent({
  name: "LiquidAudioDeckWidget",
  description:
    "Native Apple Liquid Glass Live Audio Spectrum & .WAV Export Deck widget. Reacts in real time to sibling Piano & Drum widgets over channel (default 'music') and lets the user export a real .wav file to Downloads using a real WebGL2 GlassSlideToConfirm!",
  props: z.object({
    title: z.string().optional(),
    channel: z.string().optional(),
  }),
  component: ({ props }) => {
    const channel = props.channel || "music";
    const canvasRef = useRef<HTMLCanvasElement | null>(null);
    const barsRef = useRef<number[]>(new Array(32).fill(0.08));
    const notesRef = useRef<number[]>([]);
    const tracksRef = useRef<number[][]>(DRUM_PRESETS.lofi);
    const bpmRef = useRef<number>(116);
    const [feed, setFeed] = useState("Live Sync Ready");
    const [noteCount, setNoteCount] = useState(0);

    useEffect(() => {
      const bump = (idx: number, val: number) => {
        const b = barsRef.current;
        for (let i = 0; i < b.length; i++) {
          const d = Math.abs(i - idx);
          if (d < 5) b[i] = Math.min(1, b[i] + val * (1 - d / 5));
        }
      };
      return subscribeWidgetBus((ch, p) => {
        if (ch !== channel || !p) return;
        if (p.kind === "note") {
          const idx = Math.max(2, Math.min(29, Math.round((Number(p.freq) - 220) / 13)));
          bump(idx, 0.95);
          notesRef.current.push(Number(p.freq));
          if (notesRef.current.length > 32) notesRef.current.shift();
          setNoteCount(notesRef.current.length);
          setFeed(`Piano · ${p.note}`);
        } else if (p.kind === "beat") {
          if (p.bpm) bpmRef.current = Number(p.bpm);
          if (Array.isArray(p.tracks)) tracksRef.current = p.tracks as number[][];
          if (Array.isArray(p.hits)) {
            p.hits.forEach((_: unknown, i: number) => bump(3 + i * 7 + (Number(p.step) % 3), 0.78));
          }
          setFeed(`Step ${Number(p.step) + 1}/8 · ${bpmRef.current} BPM`);
        } else if (p.kind === "pattern") {
          if (p.bpm) bpmRef.current = Number(p.bpm);
          if (Array.isArray(p.tracks)) tracksRef.current = p.tracks as number[][];
        }
      });
    }, [channel]);

    useEffect(() => {
      let raf = 0;
      const draw = () => {
        const c = canvasRef.current;
        const g = c?.getContext("2d");
        if (c && g) {
          const b = barsRef.current;
          g.clearRect(0, 0, c.width, c.height);
          const bw = c.width / b.length;
          for (let i = 0; i < b.length; i++) {
            b[i] = Math.max(0.06, b[i] * 0.90);
            const h = b[i] * (c.height - 10);
            const x = i * bw + 2.5;
            const y = c.height - h - 5;
            const grd = g.createLinearGradient(0, y, 0, c.height);
            grd.addColorStop(0, "rgba(255,255,255,0.92)");
            grd.addColorStop(0.55, "rgba(56,189,248,0.72)");
            grd.addColorStop(1, "rgba(52,211,153,0.32)");
            g.fillStyle = grd;
            g.beginPath();
            g.roundRect(x, y, Math.max(3, bw - 5), h, 4);
            g.fill();
          }
        }
        raf = requestAnimationFrame(draw);
      };
      raf = requestAnimationFrame(draw);
      return () => cancelAnimationFrame(raf);
    }, []);

    const exportWav = async () => {
      const stepSec = 60 / bpmRef.current / 2;
      const dur = stepSec * 16;
      const sr = 44100;
      const off = new OfflineAudioContext(1, Math.ceil(sr * dur), sr);
      for (let bar = 0; bar < 2; bar++) {
        for (let s = 0; s < 8; s++) {
          tracksRef.current.forEach((row, ti) => {
            if (row[s]) triggerDrum(off, off.destination, ti, (bar * 8 + s) * stepSec);
          });
        }
      }
      const melody = notesRef.current.length ? notesRef.current : [261.63, 329.63, 392.0, 523.25];
      melody.forEach((f, idx) => {
        const t = (idx * stepSec * 2) % dur;
        const o = off.createOscillator(), gn = off.createGain();
        o.type = "triangle";
        o.frequency.value = f;
        gn.gain.setValueAtTime(0.24, t);
        gn.gain.exponentialRampToValueAtTime(0.001, t + 0.4);
        o.connect(gn); gn.connect(off.destination); o.start(t); o.stop(t + 0.42);
      });
      const buf = await off.startRendering();
      const ch = buf.getChannelData(0);
      const ab = new ArrayBuffer(44 + ch.length * 2);
      const v = new DataView(ab);
      const ws = (o: number, s: string) => { for (let i = 0; i < s.length; i++) v.setUint8(o + i, s.charCodeAt(i)); };
      ws(0, "RIFF"); v.setUint32(4, 36 + ch.length * 2, true); ws(8, "WAVE");
      ws(12, "fmt "); v.setUint32(16, 16, true); v.setUint16(20, 1, true); v.setUint16(22, 1, true);
      v.setUint32(24, sr, true); v.setUint32(28, sr * 2, true); v.setUint16(32, 2, true); v.setUint16(34, 16, true);
      ws(36, "data"); v.setUint32(40, ch.length * 2, true);
      for (let i = 0; i < ch.length; i++) {
        const x = Math.max(-1, Math.min(1, ch[i]));
        v.setInt16(44 + i * 2, x < 0 ? x * 0x8000 : x * 0x7fff, true);
      }
      let bin = "";
      const bytes = new Uint8Array(ab);
      for (let i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
      downloadToWindows("island-studio-mix.wav", btoa(bin), true);
    };

    return (
      <div className="aw-root aw-deck">
        <div className="aw-row-between">
          <div className="aw-row-gap">
            <Volume2 className="size-3.5 opacity-80" />
            <span className="aw-label">{props.title || "Studio Deck"}</span>
          </div>
          <span className="aw-muted-mono">{feed} · {noteCount} notes</span>
        </div>

        <canvas ref={canvasRef} width={360} height={68} className="aw-viz-canvas" />

        <div className="aw-row-between">
          <GlassButton size="sm" material="clear" tint={0.28} onClick={() => emitWidgetBus(channel, { kind: "toggle_play" })}>
            Sync Beat
          </GlassButton>
          <div style={{ flex: 1, maxWidth: 230 }}>
            <GlassSlideToConfirm
              size="sm"
              pendingLabel="Rendering WAV…"
              successLabel="WAV ready"
              errorLabel="Export failed. Slide to retry."
              resetAfter={2400}
              icon={<Download className="size-3.5" />}
              onConfirm={exportWav}
            >
              Slide to Export .WAV
            </GlassSlideToConfirm>
          </div>
        </div>
      </div>
    );
  },
});

// ============================================================================
// 4. LiquidClockWidget — Authentic macOS Tahoe Analog / Digital Clock Widget
// ============================================================================
export const LiquidClockWidget = defineComponent({
  name: "LiquidClockWidget",
  description:
    "Authentic macOS Tahoe Liquid Glass Clock desktop widget. Choose style 'digital' (giant thin SF Pro time + date) or 'analog' (crisp minimalist glass watch dial with sweeping second hand).",
  props: z.object({
    city: z.string().optional(),
    timezone: z.string().optional(),
    style: z.enum(["digital", "analog"]).optional(),
  }),
  component: ({ props }) => {
    const [now, setNow] = useState(() => new Date());
    useEffect(() => {
      const id = window.setInterval(() => setNow(new Date()), 250);
      return () => clearInterval(id);
    }, []);

    const tz = props.timezone || undefined;
    const fmt = (opts: Intl.DateTimeFormatOptions) => {
      try { return new Intl.DateTimeFormat(undefined, { ...opts, timeZone: tz }).format(now); }
      catch { return new Intl.DateTimeFormat(undefined, opts).format(now); }
    };

    if (props.style === "analog") {
      const s = now.getSeconds() + now.getMilliseconds() / 1000;
      const m = now.getMinutes() + s / 60;
      const h = (now.getHours() % 12) + m / 60;
      return (
        <div className="aw-root aw-clock-analog">
          <svg viewBox="0 0 180 180" className="aw-dial-svg">
            {Array.from({ length: 60 }).map((_, i) => {
              const major = i % 5 === 0;
              return (
                <line
                  key={i}
                  x1="90"
                  y1={major ? 10 : 12}
                  x2="90"
                  y2={major ? 22 : 16}
                  stroke="currentColor"
                  strokeOpacity={major ? 0.85 : 0.28}
                  strokeWidth={major ? 2.2 : 1.1}
                  strokeLinecap="round"
                  transform={`rotate(${i * 6} 90 90)`}
                />
              );
            })}
            <line x1="90" y1="90" x2="90" y2="48" stroke="currentColor" strokeWidth="4.2" strokeLinecap="round" transform={`rotate(${h * 30} 90 90)`} />
            <line x1="90" y1="90" x2="90" y2="30" stroke="currentColor" strokeWidth="2.8" strokeLinecap="round" transform={`rotate(${m * 6} 90 90)`} />
            <line x1="90" y1="104" x2="90" y2="24" stroke="#38bdf8" strokeWidth="1.5" strokeLinecap="round" transform={`rotate(${s * 6} 90 90)`} />
            <circle cx="90" cy="90" r="4" fill="#38bdf8" />
          </svg>
          {props.city && <div className="aw-clock-city">{props.city}</div>}
        </div>
      );
    }

    const timeStr = fmt({ hour: "numeric", minute: "2-digit", hour12: true });
    const [digits, ampm] = timeStr.split(/\s+/);
    const dateStr = fmt({ weekday: "short", month: "short", day: "numeric" });

    return (
      <div className="aw-root aw-clock-digital">
        <div className="aw-clock-time">
          <span>{digits}</span>
          {ampm && <small>{ampm}</small>}
        </div>
        <div className="aw-clock-sub">
          {dateStr}{props.city ? ` · ${props.city}` : ""}
        </div>
      </div>
    );
  },
});

// ============================================================================
// 5. LiquidFocusWidget — Authentic macOS Circular Progress Ring Focus Timer
// ============================================================================
export const LiquidFocusWidget = defineComponent({
  name: "LiquidFocusWidget",
  description:
    "Authentic macOS circular progress ring Focus / Pomodoro Timer widget with Play/Pause, Reset, and -5m/+5m quick duration buttons.",
  props: z.object({
    label: z.string().optional(),
    minutes: z.number().optional(),
    autoStart: z.boolean().optional(),
    channel: z.string().optional(),
  }),
  component: ({ props }) => {
    const channel = props.channel || "study";
    const initTotal = Math.max(10, Math.round((props.minutes ?? 25) * 60));
    const [total, setTotal] = useWidgetState("appleWidgets.total", initTotal);
    const [left, setLeft] = useWidgetState("appleWidgets.left", initTotal);
    const [running, setRunning] = useState(() => props.autoStart ?? true);
    const [focusDuration, setFocusDuration] = useWidgetState("appleWidgets.focusDuration", initTotal);
    const [isBreak, setIsBreak] = useWidgetState("appleWidgets.isBreak", false);

    const resetTimer = () => {
      setRunning(false);
      setIsBreak(false);
      setTotal(focusDuration);
      setLeft(focusDuration);
    };

    useEffect(() => {
      return subscribeWidgetBus((ch, p) => {
        if (ch !== channel && ch !== "study" && ch !== "workspace") return;
        if (p.kind === "pause_timer") setRunning(false);
        else if (p.kind === "resume_timer") setRunning(true);
        else if (p.kind === "toggle_play") setRunning((r) => !r);
        else if (p.kind === "reset_timer") resetTimer();
      });
    }, [channel, focusDuration]);

    const playDoneChime = () => {
      try {
        const ctx = getAudioCtx();
        const now = ctx.currentTime;
        [659.25, 880, 1046.5].forEach((f, idx) => {
          const o = ctx.createOscillator();
          const g = ctx.createGain();
          o.type = "sine";
          o.frequency.value = f;
          const t0 = now + idx * 0.14;
          g.gain.setValueAtTime(0.001, t0);
          g.gain.linearRampToValueAtTime(0.22, t0 + 0.02);
          g.gain.exponentialRampToValueAtTime(0.001, t0 + 0.45);
          o.connect(g);
          g.connect(ctx.destination);
          o.start(t0);
          o.stop(t0 + 0.48);
        });
      } catch {
        // ignore audio errors
      }
    };

    const deadline = useRef(0);
    useEffect(() => {
      const status = !left ? (isBreak ? "break_done" : "focus_done") :
        !running ? "paused" : isBreak ? "break_started" : "running";
      emitWidgetBus(channel, { kind: "study_session", status });
      if (!running) return;
      deadline.current = Date.now() + left * 1000;
      const id = window.setInterval(() => {
        const remaining = Math.max(0, Math.ceil((deadline.current - Date.now()) / 1000));
        setLeft(remaining);
        if (!remaining) {
          window.clearInterval(id);
          setRunning(false);
          playDoneChime();
        }
      }, 250);
      return () => window.clearInterval(id);
    }, [running, channel, isBreak, total]);

    const adjustMinutes = (deltaMin: number) => {
      const seconds = Math.max(60, left + deltaMin * 60);
      const duration = total + seconds - left;
      if (!isBreak) setFocusDuration(duration);
      setTotal(duration);
      setLeft(seconds);
    };

    const startBreak = () => {
      setIsBreak(true);
      setTotal(300);
      setLeft(300);
      setRunning(true);

    };

    const hh = Math.floor(left / 3600);
    const mm = String(Math.floor((left % 3600) / 60)).padStart(2, "0");
    const ss = String(left % 60).padStart(2, "0");
    const fraction = total > 0 ? left / total : 0;
    return (
      <section className="isle focus-face">
        <div className="dial" style={{ "--sweep": fraction * 360 + "deg" } as React.CSSProperties}>
          <div className="dial-face">
            <span>{left === 0 ? "Done" : isBreak ? "Break" : props.label || "Focus"}</span>
            <time className={hh ? "long-time" : ""}>{hh ? hh + ":" : ""}{mm}:{ss}</time>
            <div className="minute-buttons">
              <button aria-label="Subtract five minutes" disabled={left <= 60} onClick={() => adjustMinutes(-5)}><Minus /></button>
              <button aria-label="Add five minutes" onClick={() => adjustMinutes(5)}><Plus /></button>
            </div>
          </div>
        </div>
        <div className="focus-actions">
          <button className="solid" aria-label={running ? "Pause" : "Start"} onClick={() => {
            if (!left) resetTimer();
            setRunning(!running);
          }}>{running ? <Pause fill="currentColor"/> : <Play fill="currentColor"/>}</button>
          {left === 0 && !isBreak ? (
            <button aria-label="5 min Break" title="Start 5m Break" onClick={startBreak} style={{ fontSize: 11, fontWeight: 700, padding: "0 10px" }}>5m</button>
          ) : (
            <button aria-label="Reset" onClick={resetTimer}><RotateCcw /></button>
          )}
        </div>
      </section>
    );
  },
});

// ============================================================================
// 6. LiquidCalcWidget — Edge-to-Edge Translucent macOS Glass Calculator
// ============================================================================
export const LiquidCalcWidget = defineComponent({
  name: "LiquidCalcWidget",
  description:
    "Authentic macOS edge-to-edge translucent Liquid Glass Calculator desktop widget.",
  props: z.object({
    label: z.string().optional(),
  }),
  component: () => {
    const [expr, setExpr] = useWidgetState("appleWidgets.expr", "");
    const [val, setVal] = useWidgetState("appleWidgets.val", "0");

    const [finished, setFinished] = useWidgetState("calc.finished", false);
    const [pending, setPending] = useWidgetState("calc.pending", false);

    const press = (key: string) => {
      const value = val === "Error" ? "0" : val.replace(/,/g, "");
      if (key === "C") {
        setExpr(""); setVal("0"); setFinished(false); setPending(false);
        return;
      }
      if (["+", "-", "×", "÷"].includes(key)) {
        const prefix = pending ? expr.slice(0,-1) : (finished ? "" : expr) + value;
        setExpr(prefix + key);
        setFinished(false); setPending(true);
        return;
      }
      if (key === "=") {
        if (finished || pending) return;
        try {
          const result = evaluateMathExpression(expr + value);
          setVal(Number.isFinite(result) ? String(Number(result.toPrecision(12))) : "Error");
        } catch { setVal("Error"); }
        setExpr(expr + value + " =");
        setFinished(true);
        return;
      }
      if (finished) setExpr("");
      setFinished(false);
      if (key === "%") {
        if (!pending) setVal(String(Number(value)/100));
        return;
      }
      const current = finished || pending ? "0" : value;
      setPending(false);
      if (key === "⌫") {
        setVal(current.length > 1 && current.slice(0,-1) !== "-" ? current.slice(0,-1) : "0");
      } else if (key === ".") {
        if (!current.includes(".")) setVal(current + ".");
      } else if (current.length < 14) setVal(current === "0" ? key : current + key);
    };

    const keys = ["C", "⌫", "%", "÷", "7", "8", "9", "×", "4", "5", "6", "-", "1", "2", "3", "+", "0", ".", "="];

    return (
      <div className="aw-root aw-calc">
        <div className="aw-calc-disp">
          <div className="aw-calc-expr">{expr || " "}</div>
          <div className="aw-calc-val">{val}</div>
        </div>
        <div className="aw-calc-grid">
          {keys.map((k, idx) => (
            <button
              key={idx}
              type="button"
              className={`aw-calc-btn ${["+", "-", "×", "÷", "="].includes(k) ? "is-op" : ""} ${idx === 16 ? "col-span-2" : ""} ${k === "=" ? "equals" : ""}`}
              onClick={() => press(k)}
            >
              {k}
            </button>
          ))}
        </div>
      </div>
    );
  },
});

// ============================================================================
// 7. LiquidChecklistWidget — Authentic macOS Tahoe Reminders Liquid Glass Widget
// ============================================================================
export const LiquidChecklistWidget = defineComponent({
  name: "LiquidChecklistWidget",
  description:
    "Compact interactive tasks with progress, checkboxes and quick add. Use short action labels.",
  props: z.object({
    title: z.string(),
    items: z.array(z.object({ text: z.string(), done: z.boolean().optional() })),
  }),
  component: ({ props }) => {
    return <TaskList key={JSON.stringify(props.items)} title={props.title} initial={props.items ?? []} />;
  },
});

function TaskList({title, initial}: {title: string; initial: {text: string; done?: boolean}[]}) {
  const [items, setItems] = useWidgetState("appleWidgets.items", () => initial.map((item, id) => ({ ...item, id })));
  const nextId = useRef(items.reduce((id, item) => Math.max(id, item.id + 1), 0));
  const [adding, setAdding] = useState(false);
  const complete = items.filter(item => item.done).length;

  useEffect(() => {
    emitWidgetBus("study", { kind: "study_tasks", title, complete, total: items.length });
  }, [complete, items.length, title]);

  useEffect(() => {
    return subscribeWidgetBus((ch, p) => {
      if (ch !== "study" && ch !== "workspace") return;
      if (p.kind === "add_task" && typeof p.text === "string" && p.text.trim()) {
        const text = p.text.trim();
        const id = nextId.current++;
        setItems(prev => prev.some(item => item.text === text && !item.done) ? prev : [...prev, { text, id, done: false }]);
      }
    });
  }, []);

  return (
    <section className="isle task-face">
      <header><ListChecks /><strong>{title}</strong><span>{complete}/{items.length}</span>
        <button aria-label={adding ? "Cancel" : "Add task"} onClick={() => setAdding(!adding)}>{adding ? <X/> : <Plus/>}</button>
      </header>
      <progress aria-label="Tasks completed" max={items.length || 1} value={complete}/>
      {adding && <form onSubmit={event => {
        event.preventDefault();
        const text = String(new FormData(event.currentTarget).get("task")).trim();
        if (!text) return;
        setItems([...items, {text, id: nextId.current++, done: false}]);
        setAdding(false);
      }}>
        <input autoFocus name="task" aria-label="New task" placeholder="New task" maxLength={180}
          onKeyDown={e => { if (e.key === "Escape") setAdding(false); }}/>
        <button aria-label="Save task"><Check/></button>
      </form>}
      {items.map(item => (
        <button key={item.id} role="checkbox" aria-checked={!!item.done} className="task-row"
          onClick={() => setItems(items.map(row => row.id === item.id ? {...row, done: !row.done} : row))}>
          <i>{item.done && <Check/>}</i><span>{item.text}</span>
        </button>
      ))}
    </section>
  );
}

// ============================================================================
// 8. LiquidMetricWidget — Pure Apple Stocks / Weather / Pulse Tile
// ============================================================================
export const LiquidMetricWidget = defineComponent({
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
  component: ({ props }) => {
    const [goal, setGoal] = useWidgetState("metric.goal", 0);
    const amount = Number(props.value.replace(/[$,₹€£%]/g, ""));
    useEffect(() => subscribeWidgetBus((channel, p) => {
      if (channel === "workspace" && p.kind === "set_target" && typeof p.value === "number"
          && Number.isFinite(p.value) && p.value > 0) setGoal(p.value);
    }), []);
    const accentMap: Record<string, string> = {
      ice: "#38bdf8",
      emerald: "#34d399",
      amber: "#fbbf24",
      rose: "#fb7185",
    };
    const accent = accentMap[props.tone || "ice"];
    const pts = props.sparkline && props.sparkline.length > 1 ? props.sparkline : null;

    const sparkData = useMemo(() => {
      if (!pts) return null;
      const min = Math.min(...pts);
      const max = Math.max(...pts);
      const span = max - min || 1;
      const coords = pts.map((v, i) => ({
        x: (i / (pts.length - 1)) * 220,
        y: 42 - ((v - min) / span) * 34,
      }));
      const line = coords.map((p, i) => `${i === 0 ? "M" : "L"}${p.x.toFixed(1)},${p.y.toFixed(1)}`).join(" ");
      const area = `${line} L220,48 L0,48 Z`;
      return { line, area, last: coords[coords.length - 1] };
    }, [pts]);

    return (
      <div className="aw-root aw-metric">
        <div className="aw-row-between">
          <span className="aw-label">{props.label}</span>
          {props.delta && <span className="aw-delta" style={{ color: accent }}>{props.delta}</span>}
        </div>
        <div className="aw-metric-hero">{props.value}</div>
        {goal > 0 && <div className="aw-metric-sub">
          <span>Target {goal.toLocaleString()}</span>
          {Number.isFinite(amount) && <progress aria-label="Target progress" style={{width:"100%",accentColor:accent}} max={goal} value={Math.max(0,amount)}/>}
        </div>}
        {props.subtitle && <div className="aw-metric-sub">{props.subtitle}</div>}
        {sparkData && (
          <svg viewBox="0 0 220 48" className="aw-spark">
            <defs>
              <linearGradient id={`spk-${props.tone || "ice"}`} x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stopColor={accent} stopOpacity="0.28" />
                <stop offset="100%" stopColor={accent} stopOpacity="0" />
              </linearGradient>
            </defs>
            <path d={sparkData.area} fill={`url(#spk-${props.tone || "ice"})`} />
            <path d={sparkData.line} fill="none" stroke={accent} strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
            <circle cx={sparkData.last.x} cy={sparkData.last.y} r="3" fill={accent} />
          </svg>
        )}
        {props.rows && props.rows.length > 0 && (
          <div className="aw-metric-rows">
            {props.rows.map((r, i) => (
              <div key={i} className="aw-metric-row">
                <span>{r.left}</span>
                <b>{r.right}</b>
              </div>
            ))}
          </div>
        )}
      </div>
    );
  },
});

// ============================================================================
// 9. LiquidControlsWidget — Real iOS 26 / macOS Tahoe Control Center Widget
// ============================================================================
export const LiquidControlsWidget = defineComponent({
  name: "LiquidControlsWidget",
  description:
    "Authentic iOS 26 / macOS Tahoe Liquid Glass Control Center widget using real WebGL2 Switch toggles and RangeSlider refracting sliders!",
  props: z.object({
    title: z.string(),
    toggles: z.array(z.object({ label: z.string(), checked: z.boolean().optional(), color: z.string().optional() })).optional(),
    sliders: z.array(z.object({ label: z.string(), value: z.number(), min: z.number().optional(), max: z.number().optional() })).optional(),
  }),
  component: ({ props }) => {
    const [toggles, setToggles] = useWidgetState("appleWidgets.toggles", () => (props.toggles || []).map((t) => ({ ...t, checked: !!t.checked })));
    const [sliders, setSliders] = useWidgetState("appleWidgets.sliders", () => (props.sliders || []).map((s) => ({ ...s })));

    return (
      <div className="aw-root aw-controls">
        <div className="aw-label">{props.title}</div>
        {toggles.length > 0 && (
          <div className="aw-ctrl-list">
            {toggles.map((t, i) => (
              <div key={i} className="aw-ctrl-row">
                <Switch
                  label={t.label}
                  checked={t.checked}
                  color={t.color || "#34d399"}
                  size="sm"
                  labelSide="left"
                  onChange={(v) => setToggles((prev) => prev.map((x, idx) => (idx === i ? { ...x, checked: v } : x)))}
                />
              </div>
            ))}
          </div>
        )}
        {sliders.length > 0 && (
          <div className="aw-ctrl-sliders">
            {sliders.map((s, i) => (
              <RangeSlider
                key={i}
                label={s.label}
                value={s.value}
                min={s.min ?? 0}
                max={s.max ?? 100}
                size="sm"
                color="#38bdf8"
                onChange={(v) => setSliders((prev) => prev.map((x, idx) => (idx === i ? { ...x, value: v } : x)))}
              />
            ))}
          </div>
        )}
      </div>
    );
  },
});
