import { useWidgetState } from "./widgetState";
import React, { useEffect, useRef, useState } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { z } from "zod/v4";
import { GlassButton, GlassSlideToConfirm } from "@/components/liquid-glass";
import { RangeSlider } from "@/components/liquid-glass/controls/RangeSlider";
import { Switch } from "@/components/liquid-glass/controls/Switch";
import { Play, Pause, Download, Sparkles, Sliders } from "lucide-react";
import {
  LiveGrooveDsp,
  DEFAULT_FX,
  type DrumStyle,
  type FxState,
  type GrooveInstrument,
} from "./grooveEngine";
import { emitWidgetBus, subscribeWidgetBus, downloadToWindows } from "./widgetBus";

// ============================================================================
// LiquidGrooveWidget — Procedural 4-Bar Stereo Groove + Live Series DSP + FFT + WAV
// ============================================================================
export const LiquidGrooveWidget = defineComponent({
  name: "LiquidGrooveWidget",
  description:
    "Procedural 4-bar stereo WebAudio Groove & Live DSP Studio desktop widget. Compiles declarative OpenUI musical params (bpm, rootMidi, instrument, drumStyle, chords, melody, initial FX) into real live audio wired through HighPass -> LowPass -> Tape Drive -> Delay -> Compressor -> 60fps FFT Spectrum, with BYO .wav/.mp3 drop support, A/B bypass, Slide-to-Export .WAV, and live zero-drop FX patching from a sibling LiquidFxRackWidget over channel (default 'groove').",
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
  component: ({ props }) => {
    const channel = props.channel || "groove";
    const [playing, setPlaying] = useState(false);
    const [bar, setBar] = useState(0);
    const [bypass, setBypass] = useState(false);
    const [droppedName, setDroppedName] = useState<string | null>(null);
    const canvasRef = useRef<HTMLCanvasElement | null>(null);
    const dspRef = useRef<LiveGrooveDsp | null>(null);

    useEffect(() => {
      const dsp = new LiveGrooveDsp(
        {
          bpm: props.bpm ?? 86,
          rootMidi: props.rootMidi ?? 60,
          instrument: (props.instrument || "rhodes") as GrooveInstrument,
          drumStyle: (props.drumStyle || "lofi") as DrumStyle,
          chords:
            props.chords && props.chords.length > 0
              ? props.chords
              : [
                  [0, 3, 7, 10],
                  [5, 8, 12, 15],
                  [7, 10, 14, 17],
                  [3, 7, 10, 14],
                ],
          melody:
            props.melody && props.melody.length > 0
              ? props.melody
              : [0, -1, 3, 7, -1, 10, 7, -1, 5, -1, 3, 2, 0, -1, -1, -1],
        },
        {
          lowpass: props.lowpass ?? DEFAULT_FX.lowpass,
          drive: props.drive ?? DEFAULT_FX.drive,
          delayMix: props.delayMix ?? DEFAULT_FX.delayMix,
          crackle: props.crackle ?? DEFAULT_FX.crackle,
        }
      );
      dsp.onStep = (b) => setBar(b);
      dspRef.current = dsp;
      return () => {
        dsp.dispose();
        dspRef.current = null;
      };
    }, [props.bpm, props.rootMidi, props.instrument, props.drumStyle]);

    // Subscribe to zero-drop live FX patches from sibling LiquidFxRackWidget (accepts matching channel OR any groove/music/sync bus!)
    useEffect(() => {
      return subscribeWidgetBus((ch, payload) => {
        if (!payload || !dspRef.current) return;
        const okChan = ch === channel || ch === "groove" || ch === "music" || ch === "sync";
        if (!okChan) return;
        if (payload.kind === "fx_patch") {
          const patch: Partial<FxState> = {};
          if (typeof payload.lowpass === "number") patch.lowpass = payload.lowpass;
          if (typeof payload.highpass === "number") patch.highpass = payload.highpass;
          if (typeof payload.drive === "number") patch.drive = payload.drive;
          if (typeof payload.delayMix === "number") patch.delayMix = payload.delayMix;
          if (typeof payload.crackle === "boolean") patch.crackle = payload.crackle;
          if (typeof payload.bypass === "boolean") {
            patch.bypass = payload.bypass;
            setBypass(payload.bypass);
          }
          dspRef.current.applyFx(patch);
        } else if (payload.kind === "toggle_play") {
          if (dspRef.current.playing) {
            dspRef.current.stop();
            setPlaying(false);
          } else {
            dspRef.current.start();
            setPlaying(true);
          }
        }
      });
    }, [channel]);

    // 60fps Live FFT Spectrum Canvas
    useEffect(() => {
      let raf = 0;
      const bins = new Uint8Array(new ArrayBuffer(64));
      const draw = () => {
        const c = canvasRef.current;
        const g = c?.getContext("2d");
        if (c && g) {
          dspRef.current?.readSpectrum(bins);
          g.clearRect(0, 0, c.width, c.height);
          const count = 36;
          const bw = c.width / count;
          for (let i = 0; i < count; i++) {
            const v = (bins[i] || 0) / 255;
            const h = Math.max(4, v * (c.height - 10));
            const x = i * bw + 2;
            const y = c.height - h - 4;
            const grd = g.createLinearGradient(0, y, 0, c.height);
            grd.addColorStop(0, bypass ? "rgba(255,255,255,0.75)" : "rgba(251,191,36,0.92)");
            grd.addColorStop(0.5, bypass ? "rgba(148,163,184,0.55)" : "rgba(56,189,248,0.82)");
            grd.addColorStop(1, bypass ? "rgba(100,116,139,0.28)" : "rgba(52,211,153,0.40)");
            g.fillStyle = grd;
            g.beginPath();
            g.roundRect(x, y, Math.max(3, bw - 4), h, 4);
            g.fill();
          }
        }
        raf = requestAnimationFrame(draw);
      };
      raf = requestAnimationFrame(draw);
      return () => cancelAnimationFrame(raf);
    }, [bypass]);

    const togglePlay = () => {
      if (!dspRef.current) return;
      if (playing) {
        dspRef.current.stop();
        setPlaying(false);
      } else {
        dspRef.current.start();
        setPlaying(true);
      }
    };

    const toggleBypass = () => {
      const next = !bypass;
      setBypass(next);
      dspRef.current?.applyFx({ bypass: next });
      emitWidgetBus(channel, { kind: "fx_state", bypass: next });
    };

    const onDrop = async (e: React.DragEvent) => {
      e.preventDefault();
      const file = e.dataTransfer?.files?.[0];
      if (!file || !dspRef.current) return;
      try {
        await dspRef.current.playDroppedAudio(file);
        setDroppedName(file.name);
        setPlaying(true);
      } catch {
        // unsupported file
      }
    };

    const exportWav = async () => {
      if (!dspRef.current) throw new Error("Audio engine is still loading.");
      const b64 = await dspRef.current.renderWavBase64();
      const safe = (props.title || "island-groove").toLowerCase().replace(/[^a-z0-9]+/g, "-");
      downloadToWindows(`${safe}.wav`, b64, true);
    };

    return (
      <div
        className="aw-root aw-groove"
        onDragOver={(e) => e.preventDefault()}
        onDrop={onDrop}
      >
        <div className="aw-row-between">
          <div className="aw-row-gap">
            <Sparkles className="size-3.5 text-sky-400" />
            <span className="aw-label">{droppedName || props.title}</span>
            <span className="aw-muted-mono">
              {props.bpm ?? 86} BPM · {(props.instrument || "rhodes").toUpperCase()}
            </span>
          </div>
          <div className="aw-row-gap">
            <div className="aw-bar-dots">
              {[0, 1, 2, 3].map((i) => (
                <span key={i} className={`aw-bar-dot ${playing && bar === i ? "is-active" : ""}`} />
              ))}
            </div>
            <GlassButton size="sm" material="clear" tint={bypass ? 0.45 : 0.24} onClick={toggleBypass}>
              {bypass ? "DRY" : "FX ON"}
            </GlassButton>
          </div>
        </div>

        <canvas
          ref={canvasRef}
          width={380}
          height={76}
          className="aw-viz-canvas"
        />

        <div className="aw-row-between">
          <GlassButton
            size="sm"
            material="clear"
            tint={playing ? 0.44 : 0.28}
            icon={playing ? <Pause className="size-3.5" /> : <Play className="size-3.5" />}
            iconPosition="start"
            onClick={togglePlay}
          >
            {playing ? "Pause" : "Play"}
          </GlassButton>
          <div style={{ flex: 1, maxWidth: 235 }}>
            <GlassSlideToConfirm
              size="sm"
              pendingLabel="Bouncing WAV…"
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
// LiquidFxRackWidget — Separate Draggable 500-Series Liquid Glass DSP FX Rack
// ============================================================================
export const LiquidFxRackWidget = defineComponent({
  name: "LiquidFxRackWidget",
  description:
    "Separate independently draggable Apple Liquid Glass 500-Series WebAudio DSP FX Rack desktop widget. Uses real WebGL2 RangeSliders (Low-Pass, High-Pass, Tape Drive, Space Delay) and Switch toggles (Vinyl Rain, A/B Bypass) to patch a sibling LiquidGrooveWidget in real time with 0ms audio drop over channel (default 'groove').",
  props: z.object({
    title: z.string().optional(),
    lowpass: z.number().optional(),
    highpass: z.number().optional(),
    drive: z.number().optional(),
    delayMix: z.number().optional(),
    crackle: z.boolean().optional(),
    channel: z.string().optional(),
  }),
  component: ({ props }) => {
    const channel = props.channel || "groove";
    const [lp, setLp] = useWidgetState("grooveWidgets.lp", () => props.lowpass ?? DEFAULT_FX.lowpass);
    const [hp, setHp] = useWidgetState("grooveWidgets.hp", () => props.highpass ?? DEFAULT_FX.highpass);
    const [drive, setDrive] = useWidgetState("grooveWidgets.drive", () => props.drive ?? DEFAULT_FX.drive);
    const [delayMix, setDelayMix] = useWidgetState("grooveWidgets.delayMix", () => props.delayMix ?? DEFAULT_FX.delayMix);
    const [crackle, setCrackle] = useWidgetState("grooveWidgets.crackle", () => props.crackle ?? DEFAULT_FX.crackle);
    const [bypass, setBypass] = useState(false);

    useEffect(() => {
      return subscribeWidgetBus((ch, p) => {
        const okChan = ch === channel || ch === "groove" || ch === "music" || ch === "sync";
        if (okChan && p?.kind === "fx_state" && typeof p.bypass === "boolean") {
          setBypass(p.bypass);
        }
      });
    }, [channel]);

    const patch = (next: Partial<FxState>) => {
      emitWidgetBus(channel, { kind: "fx_patch", ...next });
    };

    return (
      <div className="aw-root aw-fxrack">
        <div className="aw-row-between">
          <div className="aw-row-gap">
            <Sliders className="size-3.5 text-emerald-400" />
            <span className="aw-label">{props.title || "DSP FX Rack"}</span>
          </div>
          <span className="aw-muted-mono">{bypass ? "BYPASSED" : "LIVE DSP"}</span>
        </div>

        <div className="aw-ctrl-sliders">
          <RangeSlider
            label="Low-Pass Filter (Hz)"
            value={lp}
            min={500}
            max={16000}
            step={100}
            size="sm"
            color="#38bdf8"
            onChange={(v) => {
              const n = Math.round(v);
              setLp(n);
              patch({ lowpass: n });
            }}
          />
          <RangeSlider
            label="Tape Drive (%)"
            value={drive}
            min={0}
            max={100}
            step={1}
            size="sm"
            color="#fbbf24"
            onChange={(v) => {
              const n = Math.round(v);
              setDrive(n);
              patch({ drive: n });
            }}
          />
          <RangeSlider
            label="Space Delay (%)"
            value={delayMix}
            min={0}
            max={75}
            step={1}
            size="sm"
            color="#34d399"
            onChange={(v) => {
              const n = Math.round(v);
              setDelayMix(n);
              patch({ delayMix: n });
            }}
          />
          <RangeSlider
            label="High-Pass Cut (Hz)"
            value={hp}
            min={20}
            max={800}
            step={10}
            size="sm"
            color="#fb7185"
            onChange={(v) => {
              const n = Math.round(v);
              setHp(n);
              patch({ highpass: n });
            }}
          />
        </div>

        <div className="aw-fx-switches">
          <Switch
            label="Vinyl Rain"
            checked={crackle}
            color="#34d399"
            size="sm"
            labelSide="left"
            onChange={(v) => {
              setCrackle(v);
              patch({ crackle: v });
            }}
          />
          <Switch
            label="Bypass"
            checked={bypass}
            color="#fb7185"
            size="sm"
            labelSide="left"
            onChange={(v) => {
              setBypass(v);
              patch({ bypass: v });
            }}
          />
        </div>
      </div>
    );
  },
});
