// Procedural 4-Bar Stereo Groove Synthesizer + Real Series WebAudio DSP Engine
// Supports live clickless FX parameter patching (setTargetAtTime), A/B bypass,
// 60fps FFT spectrum telemetry, BYO audio playback, and offline 16-bit WAV bounce.

export type GrooveInstrument = "rhodes" | "piano" | "synth" | "chiptune" | "marimba" | "pluck" | "organ" | "pad";
export type DrumStyle = "lofi" | "house" | "trap" | "dnb" | "boss" | "ambient" | "none";

export interface FxState {
  lowpass: number;   // Hz (400..18000)
  highpass: number;  // Hz (20..900)
  drive: number;     // 0..100
  delayMix: number;  // 0..80
  crackle: boolean;  // vinyl rain / crackle
  bypass: boolean;   // A/B dry bypass
}

export interface GrooveSpec {
  bpm: number;
  rootMidi: number;
  instrument: GrooveInstrument;
  drumStyle: DrumStyle;
  chords: number[][]; // 4 bars of semitone offsets from rootMidi
  melody: number[];   // 16 steps of semitone offsets (-1 = rest)
}

export const DEFAULT_FX: FxState = {
  lowpass: 6200,
  highpass: 45,
  drive: 24,
  delayMix: 28,
  crackle: true,
  bypass: false,
};

function midiToHz(midi: number): number {
  return 440 * Math.pow(2, (midi - 69) / 12);
}

function makeDriveCurve(amount: number): Float32Array<ArrayBuffer> {
  const k = Math.max(0, amount) * 1.4;
  const n = 512;
  const curve = new Float32Array(new ArrayBuffer(n * 4));
  for (let i = 0; i < n; i++) {
    const x = (i * 2) / n - 1;
    curve[i] = k < 1 ? x : ((3 + k) * x * 20 * (Math.PI / 180)) / (Math.PI + k * Math.abs(x));
  }
  return curve;
}

const DRUM_PATTERNS: Record<DrumStyle, { k: number[]; s: number[]; h: number[] }> = {
  lofi:    { k: [1,0,0,0, 0,0,1,0, 1,0,0,1, 0,0,0,0], s: [0,0,0,0, 1,0,0,0, 0,0,0,0, 1,0,0,1], h: [1,0,1,0, 1,0,1,1, 1,0,1,0, 1,0,1,0] },
  house:   { k: [1,0,0,0, 1,0,0,0, 1,0,0,0, 1,0,0,0], s: [0,0,0,0, 1,0,0,0, 0,0,0,0, 1,0,0,0], h: [0,0,1,0, 0,0,1,0, 0,0,1,0, 0,0,1,1] },
  trap:    { k: [1,0,0,0, 0,0,1,0, 0,0,1,0, 0,0,0,0], s: [0,0,0,0, 0,0,0,0, 1,0,0,0, 0,0,0,0], h: [1,1,1,0, 1,1,1,1, 1,0,1,1, 1,1,0,1] },
  dnb:     { k: [1,0,0,0, 0,0,0,0, 0,0,1,0, 0,0,0,0], s: [0,0,0,0, 1,0,0,0, 0,0,0,0, 1,0,0,0], h: [1,0,1,1, 1,0,1,0, 1,0,1,1, 1,0,1,1] },
  boss:    { k: [1,0,1,0, 1,0,0,1, 1,0,1,0, 1,1,0,0], s: [0,0,0,0, 1,0,0,0, 0,0,0,0, 1,0,1,0], h: [1,1,1,1, 1,1,1,1, 1,1,1,1, 1,1,1,1] },
  ambient: { k: [1,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0], s: [0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0], h: [0,0,0,0, 1,0,0,0, 0,0,0,0, 1,0,0,0] },
  none:    { k: [0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0], s: [0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0], h: [0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0] },
};

function playDrumHit(ctx: BaseAudioContext, dest: AudioNode, type: "k" | "s" | "h", now: number) {
  if (type === "k") {
    const o = ctx.createOscillator();
    const g = ctx.createGain();
    o.type = "sine";
    o.frequency.setValueAtTime(138, now);
    o.frequency.exponentialRampToValueAtTime(42, now + 0.14);
    g.gain.setValueAtTime(0.62, now);
    g.gain.exponentialRampToValueAtTime(0.001, now + 0.18);
    o.connect(g); g.connect(dest); o.start(now); o.stop(now + 0.19);
  } else if (type === "s") {
    const bufLen = Math.floor(ctx.sampleRate * 0.12);
    const buf = ctx.createBuffer(1, bufLen, ctx.sampleRate);
    const d = buf.getChannelData(0);
    for (let i = 0; i < bufLen; i++) d[i] = (Math.random() * 2 - 1) * Math.exp(-i / (bufLen * 0.35));
    const src = ctx.createBufferSource();
    src.buffer = buf;
    const flt = ctx.createBiquadFilter();
    flt.type = "bandpass";
    flt.frequency.value = 1800;
    const g = ctx.createGain();
    g.gain.setValueAtTime(0.32, now);
    g.gain.exponentialRampToValueAtTime(0.001, now + 0.12);
    src.connect(flt); flt.connect(g); g.connect(dest);
    src.start(now); src.stop(now + 0.13);
  } else {
    const bufLen = Math.floor(ctx.sampleRate * 0.045);
    const buf = ctx.createBuffer(1, bufLen, ctx.sampleRate);
    const d = buf.getChannelData(0);
    for (let i = 0; i < bufLen; i++) d[i] = (Math.random() * 2 - 1) * Math.exp(-i / (bufLen * 0.25));
    const src = ctx.createBufferSource();
    src.buffer = buf;
    const flt = ctx.createBiquadFilter();
    flt.type = "highpass";
    flt.frequency.value = 7200;
    const g = ctx.createGain();
    g.gain.setValueAtTime(0.14, now);
    g.gain.exponentialRampToValueAtTime(0.001, now + 0.045);
    src.connect(flt); flt.connect(g); g.connect(dest);
    src.start(now); src.stop(now + 0.05);
  }
}

function playVoiceNote(
  ctx: BaseAudioContext,
  dest: AudioNode,
  freq: number,
  now: number,
  dur: number,
  inst: GrooveInstrument,
  vol: number
) {
  const o1 = ctx.createOscillator();
  const o2 = ctx.createOscillator();
  const g = ctx.createGain();

  if (inst === "rhodes") {
    o1.type = "sine"; o2.type = "triangle";
    o1.frequency.value = freq; o2.frequency.value = freq * 2;
  } else if (inst === "piano") {
    o1.type = "triangle"; o2.type = "sine";
    o1.frequency.value = freq; o2.frequency.value = freq * 3;
  } else if (inst === "chiptune") {
    o1.type = "square"; o2.type = "square";
    o1.frequency.value = freq; o2.frequency.value = freq * 0.5;
  } else if (inst === "marimba") {
    o1.type = "sine"; o2.type = "sine";
    o1.frequency.value = freq; o2.frequency.value = freq * 4;
  } else if (inst === "pluck") {
    o1.type = "sawtooth"; o2.type = "triangle";
    o1.frequency.value = freq; o2.frequency.value = freq * 1.004;
  } else if (inst === "organ") {
    o1.type = "sine"; o2.type = "sawtooth";
    o1.frequency.value = freq; o2.frequency.value = freq * 2;
  } else if (inst === "pad") {
    o1.type = "sawtooth"; o2.type = "triangle";
    o1.frequency.value = freq; o2.frequency.value = freq * 1.007;
  } else {
    o1.type = "sawtooth"; o2.type = "sine";
    o1.frequency.value = freq; o2.frequency.value = freq * 0.5;
  }

  const g2 = ctx.createGain();
  g2.gain.value = inst === "chiptune" ? 0.35 : inst === "marimba" ? 0.14 : 0.28;

  const attack = inst === "pad" ? 0.14 : inst === "marimba" || inst === "pluck" ? 0.005 : 0.015;
  g.gain.setValueAtTime(0.0008, now);
  g.gain.linearRampToValueAtTime(vol, now + attack);
  g.gain.exponentialRampToValueAtTime(0.0008, now + dur);

  o1.connect(g);
  o2.connect(g2);
  g2.connect(g);
  g.connect(dest);

  o1.start(now); o2.start(now);
  o1.stop(now + dur + 0.02); o2.stop(now + dur + 0.02);
}

export class LiveGrooveDsp {
  private ctx: AudioContext | null = null;
  private inputGain: GainNode | null = null;
  private dryGain: GainNode | null = null;
  private wetGain: GainNode | null = null;
  private hp: BiquadFilterNode | null = null;
  private lp: BiquadFilterNode | null = null;
  private shaper: WaveShaperNode | null = null;
  private delay: DelayNode | null = null;
  private delayFb: GainNode | null = null;
  private delayWet: GainNode | null = null;
  private crackleGain: GainNode | null = null;
  private crackleSrc: AudioBufferSourceNode | null = null;
  private analyser: AnalyserNode | null = null;
  private timer: number | null = null;
  private byoSrc: AudioBufferSourceNode | null = null;
  private stepIdx = 0;
  private barIdx = 0;

  public spec: GrooveSpec;
  public fx: FxState;
  public playing = false;
  public onStep?: (bar: number, step: number) => void;

  constructor(spec: GrooveSpec, fx: Partial<FxState> = {}) {
    this.spec = spec;
    this.fx = { ...DEFAULT_FX, ...fx };
  }

  private ensureGraph() {
    if (this.ctx) {
      if (this.ctx.state === "suspended") this.ctx.resume();
      return;
    }
    const AC = window.AudioContext || (window as any).webkitAudioContext;
    const ctx = new AC();
    this.ctx = ctx;

    const input = ctx.createGain();
    const dry = ctx.createGain();
    const wet = ctx.createGain();
    const hp = ctx.createBiquadFilter(); hp.type = "highpass";
    const lp = ctx.createBiquadFilter(); lp.type = "lowpass"; lp.Q.value = 1.2;
    const shaper = ctx.createWaveShaper(); shaper.oversample = "2x";
    const delay = ctx.createDelay(1.0); delay.delayTime.value = 0.28;
    const delayFb = ctx.createGain(); delayFb.gain.value = 0.34;
    const delayWet = ctx.createGain();
    const comp = ctx.createDynamicsCompressor();
    comp.threshold.value = -14; comp.ratio.value = 4;
    const analyser = ctx.createAnalyser();
    analyser.fftSize = 128;
    analyser.smoothingTimeConstant = 0.78;

    // Wet DSP chain: input -> HP -> LP -> Drive -> (+ Delay send) -> wetGain -> comp -> analyser -> out
    input.connect(hp);
    hp.connect(lp);
    lp.connect(shaper);
    shaper.connect(wet);
    shaper.connect(delay);
    delay.connect(delayFb);
    delayFb.connect(delay);
    delay.connect(delayWet);
    delayWet.connect(wet);

    // Dry bypass path
    input.connect(dry);

    dry.connect(comp);
    wet.connect(comp);
    comp.connect(analyser);
    analyser.connect(ctx.destination);

    // Subtle vinyl rain / crackle generator
    const crLen = ctx.sampleRate * 3;
    const crBuf = ctx.createBuffer(1, crLen, ctx.sampleRate);
    const crData = crBuf.getChannelData(0);
    for (let i = 0; i < crLen; i++) {
      const pop = Math.random() > 0.9988 ? (Math.random() * 2 - 1) * 0.55 : 0;
      crData[i] = (Math.random() * 2 - 1) * 0.018 + pop;
    }
    const crSrc = ctx.createBufferSource();
    crSrc.buffer = crBuf;
    crSrc.loop = true;
    const crFlt = ctx.createBiquadFilter();
    crFlt.type = "bandpass";
    crFlt.frequency.value = 2600;
    const crGain = ctx.createGain();
    crGain.gain.value = 0;
    crSrc.connect(crFlt); crFlt.connect(crGain); crGain.connect(wet);
    crSrc.start();

    this.inputGain = input;
    this.dryGain = dry;
    this.wetGain = wet;
    this.hp = hp;
    this.lp = lp;
    this.shaper = shaper;
    this.delay = delay;
    this.delayFb = delayFb;
    this.delayWet = delayWet;
    this.crackleGain = crGain;
    this.crackleSrc = crSrc;
    this.analyser = analyser;

    this.applyFx(this.fx);
  }

  public applyFx(patch: Partial<FxState>) {
    this.fx = { ...this.fx, ...patch };
    if (!this.ctx || !this.hp || !this.lp || !this.shaper || !this.delayWet || !this.dryGain || !this.wetGain || !this.crackleGain) return;
    const now = this.ctx.currentTime;
    this.hp.frequency.setTargetAtTime(Math.max(20, Math.min(1200, this.fx.highpass)), now, 0.025);
    this.lp.frequency.setTargetAtTime(Math.max(350, Math.min(18000, this.fx.lowpass)), now, 0.025);
    this.shaper.curve = makeDriveCurve(this.fx.drive);
    this.delayWet.gain.setTargetAtTime(Math.max(0, Math.min(0.85, this.fx.delayMix / 100)), now, 0.03);
    this.dryGain.gain.setTargetAtTime(this.fx.bypass ? 1 : 0, now, 0.02);
    this.wetGain.gain.setTargetAtTime(this.fx.bypass ? 0 : 1, now, 0.02);
    this.crackleGain.gain.setTargetAtTime(this.playing && this.fx.crackle && !this.fx.bypass ? 0.24 : 0, now, 0.06);
  }

  public start() {
    this.ensureGraph();
    if (this.playing) return;
    this.playing = true;
    this.stepIdx = 0;
    this.barIdx = 0;
    this.applyFx(this.fx);

    const stepMs = (60000 / Math.max(60, Math.min(180, this.spec.bpm))) / 4;
    if (this.delay && this.ctx) {
      this.delay.delayTime.setTargetAtTime((stepMs * 3) / 1000, this.ctx.currentTime, 0.03);
    }

    const tick = () => {
      if (!this.ctx || !this.inputGain || !this.playing) return;
      const now = this.ctx.currentTime;
      const stepSec = stepMs / 1000;
      const s = this.stepIdx;
      const b = this.barIdx;

      // Drums
      const pat = DRUM_PATTERNS[this.spec.drumStyle] || DRUM_PATTERNS.lofi;
      if (pat.k[s]) playDrumHit(this.ctx, this.inputGain, "k", now);
      if (pat.s[s]) playDrumHit(this.ctx, this.inputGain, "s", now);
      if (pat.h[s]) playDrumHit(this.ctx, this.inputGain, "h", now);

      // Chord pad on beat 1 (and soft restrike on beat 3)
      const chords = this.spec.chords.length > 0 ? this.spec.chords : [[0, 3, 7, 10]];
      const chord = chords[b % chords.length];
      if (s === 0 || s === 8) {
        const dur = stepSec * (s === 0 ? 7.5 : 7.0);
        chord.forEach((semi) => {
          playVoiceNote(this.ctx!, this.inputGain!, midiToHz(this.spec.rootMidi + semi), now, dur, this.spec.instrument, 0.09);
        });
        // Warm sub bass
        playVoiceNote(this.ctx, this.inputGain, midiToHz(this.spec.rootMidi - 12 + chord[0]), now, dur, "rhodes", 0.20);
      }

      // Procedural melody line
      const mel = this.spec.melody;
      if (mel.length > 0) {
        const note = mel[s % mel.length];
        if (typeof note === "number" && note >= 0) {
          playVoiceNote(this.ctx, this.inputGain, midiToHz(this.spec.rootMidi + 12 + note), now, stepSec * 2.2, this.spec.instrument, 0.14);
        }
      }

      this.onStep?.(b, s);
      this.stepIdx = (s + 1) % 16;
      if (this.stepIdx === 0) this.barIdx = (b + 1) % 4;
    };

    tick();
    this.timer = window.setInterval(tick, stepMs);
  }

  public stop() {
    this.playing = false;
    if (this.timer !== null) {
      clearInterval(this.timer);
      this.timer = null;
    }
    if (this.byoSrc) {
      try { this.byoSrc.stop(); } catch { }
      this.byoSrc = null;
    }
    this.applyFx(this.fx);
  }

  public async playDroppedAudio(file: File) {
    this.stop();
    this.ensureGraph();
    if (!this.ctx || !this.inputGain) return;
    const ab = await file.arrayBuffer();
    const decoded = await this.ctx.decodeAudioData(ab);
    const src = this.ctx.createBufferSource();
    src.buffer = decoded;
    src.loop = true;
    src.connect(this.inputGain);
    src.start();
    this.byoSrc = src;
    this.playing = true;
    this.applyFx(this.fx);
  }

  public readSpectrum(out: Uint8Array<ArrayBuffer>) {
    if (this.analyser) {
      this.analyser.getByteFrequencyData(out);
    } else {
      out.fill(0);
    }
  }

  public async renderWavBase64(): Promise<string> {
    const sr = 44100;
    const stepSec = (60 / Math.max(60, Math.min(180, this.spec.bpm))) / 4;
    const totalSteps = 64; // full 4-bar loop
    const dur = totalSteps * stepSec + 0.5;
    const off = new OfflineAudioContext(1, Math.ceil(sr * dur), sr);

    const input = off.createGain();
    const hp = off.createBiquadFilter(); hp.type = "highpass"; hp.frequency.value = this.fx.highpass;
    const lp = off.createBiquadFilter(); lp.type = "lowpass"; lp.frequency.value = this.fx.lowpass;
    const shaper = off.createWaveShaper(); shaper.curve = makeDriveCurve(this.fx.drive);
    const delay = off.createDelay(1.0); delay.delayTime.value = stepSec * 3;
    const delayWet = off.createGain(); delayWet.gain.value = this.fx.bypass ? 0 : this.fx.delayMix / 100;

    if (this.fx.bypass) {
      input.connect(off.destination);
    } else {
      input.connect(hp); hp.connect(lp); lp.connect(shaper); shaper.connect(off.destination);
      shaper.connect(delay); delay.connect(delayWet); delayWet.connect(off.destination);
    }

    const pat = DRUM_PATTERNS[this.spec.drumStyle] || DRUM_PATTERNS.lofi;
    const chords = this.spec.chords.length > 0 ? this.spec.chords : [[0, 3, 7, 10]];

    for (let i = 0; i < totalSteps; i++) {
      const t = i * stepSec;
      const b = Math.floor(i / 16);
      const s = i % 16;
      if (pat.k[s]) playDrumHit(off, input, "k", t);
      if (pat.s[s]) playDrumHit(off, input, "s", t);
      if (pat.h[s]) playDrumHit(off, input, "h", t);
      const chord = chords[b % chords.length];
      if (s === 0 || s === 8) {
        const d = stepSec * 7.2;
        chord.forEach((semi) => playVoiceNote(off, input, midiToHz(this.spec.rootMidi + semi), t, d, this.spec.instrument, 0.09));
        playVoiceNote(off, input, midiToHz(this.spec.rootMidi - 12 + chord[0]), t, d, "rhodes", 0.20);
      }
      if (this.spec.melody.length > 0) {
        const note = this.spec.melody[s % this.spec.melody.length];
        if (typeof note === "number" && note >= 0) {
          playVoiceNote(off, input, midiToHz(this.spec.rootMidi + 12 + note), t, stepSec * 2.1, this.spec.instrument, 0.14);
        }
      }
    }

    const buf = await off.startRendering();
    const ch = buf.getChannelData(0);
    const ab = new ArrayBuffer(44 + ch.length * 2);
    const v = new DataView(ab);
    const ws = (o: number, str: string) => { for (let i = 0; i < str.length; i++) v.setUint8(o + i, str.charCodeAt(i)); };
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
    return btoa(bin);
  }

  public dispose() {
    this.stop();
    if (this.crackleSrc) { try { this.crackleSrc.stop(); } catch { } }
    if (this.ctx) { try { this.ctx.close(); } catch { } this.ctx = null; }
  }
}
