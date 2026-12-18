import { subscribeWidgetBus, emitWidgetBus } from "./widgetBus";
import { useWidgetState } from "./widgetState";
import { useEffect, useRef, useState } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { CloudRain, Waves, Wind, Play, Pause, Volume2 } from "lucide-react";
import { z } from "zod/v4";

const scenes = {
  rain: { icon: CloudRain, name: "Rain", cutoff: 4300, rate: 0.38 },
  surf: { icon: Waves, name: "Surf", cutoff: 950, rate: 0.12 },
  wind: { icon: Wind, name: "Wind", cutoff: 390, rate: 0.21 },
};

export const LiquidAmbientWidget = defineComponent({
  name: "LiquidAmbientWidget",
  description: "Ambient sounds with playback and volume. Use for rain, surf, wind and focus soundscapes.",
  props: z.object({ scene: z.enum(["rain", "surf", "wind"]).optional() }),
  component: ({ props }) => {
    const [scene, setScene] = useWidgetState("ambientWidget.scene", props.scene ?? "rain");
    const [follow, setFollow] = useWidgetState("ambientWidget.follow", false);
    const [playing, setPlaying] = useState(false);
    const [volume, setVolume] = useWidgetState("ambientWidget.volume", 35);
    useEffect(() => {
      if (!follow) return;
      const unsubscribe = subscribeWidgetBus((_,p) => {
        if (p.kind === "study_session") setPlaying(p.status === "running");
      });
      emitWidgetBus("study", {kind:"request_study_snapshot"});
      return unsubscribe;
    }, [follow]);
    const output = useRef<GainNode | null>(null);


    useEffect(() => {
      if (!playing) return;
      const ctx = new AudioContext();
      const noise = ctx.createBufferSource();
      const buffer = ctx.createBuffer(1, ctx.sampleRate * 6, ctx.sampleRate);
      const samples = buffer.getChannelData(0);
      for (let i = 0; i < samples.length; i++) samples[i] = Math.random() * 2 - 1;
      noise.buffer = buffer;
      noise.loop = true;
      const filter = ctx.createBiquadFilter();
      filter.frequency.value = scenes[scene].cutoff;
      const swell = ctx.createOscillator();
      swell.frequency.value = scenes[scene].rate;
      const depth = ctx.createGain();
      depth.gain.value = scene === "rain" ? 0.08 : 0.6;
      const envelope = ctx.createGain();
      swell.connect(depth).connect(envelope.gain);
      const gain = ctx.createGain();
      gain.gain.value = 0;
      output.current = gain;
      noise.connect(filter).connect(envelope).connect(gain).connect(ctx.destination);
      noise.start();
      swell.start();
      return () => {
        output.current = null;
        void ctx.close();
      };
    }, [scene, playing]);

    useEffect(() => {
      const gain = output.current;
      if (gain) gain.gain.setTargetAtTime(volume / 450, gain.context.currentTime, 0.04);
    }, [scene, volume, playing]);

    return (
      <section className={"isle ambience " + scene}>
        <div className="sky" aria-hidden="true"><i/><i/><i/></div>
        <header><strong>{scenes[scene].name}</strong>
          <button style={{cursor:"pointer",marginLeft:"auto",marginRight:8,fontSize:11,borderRadius:14,padding:"5px 10px",background:follow?"#047857":"#ffffff21"}}
            aria-pressed={follow} onClick={()=>{setFollow(!follow);setPlaying(false);}}>Sync timer</button>
          <button className="solid" aria-label={playing ? "Pause" : "Play"} onClick={() => {setFollow(false);setPlaying(!playing);}}>
            {playing ? <Pause fill="currentColor"/> : <Play fill="currentColor"/>}
          </button>
        </header>
        <div className="sound-controls">
          {(Object.keys(scenes) as (keyof typeof scenes)[]).map(key => {
            const { icon: Icon, name } = scenes[key];
            return <button key={key} aria-label={name} aria-pressed={key === scene} onClick={() => setScene(key)}><Icon/></button>;
          })}
          <Volume2/>
          <input type="range" aria-label="Volume" value={volume} onChange={event => setVolume(event.target.valueAsNumber)}/>
        </div>
      </section>
    );
  },
});
