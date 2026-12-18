import { useWidgetState } from "../widgetState";
import React, { useEffect, useMemo, useState } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { z } from "zod/v4";
import { Pipette, Copy, Bookmark, Upload } from "lucide-react";
import { postNativeBridge, subscribeWidgetBus } from "../widgetBus";
import { RangeSlider } from "@/components/liquid-glass/controls/RangeSlider";

function hexToRgb(hex: string): [number, number, number] {
  const c = hex.replace("#", "");
  const full = c.length === 3 ? c.split("").map((x) => x + x).join("") : c;
  const n = parseInt(full, 16) || 0;
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
}

function rgbToHex(r: number, g: number, b: number): string {
  return "#" + [r, g, b].map((x) => Math.max(0, Math.min(255, Math.round(x))).toString(16).padStart(2, "0")).join("");
}

function rgbToHsl(r: number, g: number, b: number): [number, number, number] {
  r /= 255; g /= 255; b /= 255;
  const max = Math.max(r, g, b), min = Math.min(r, g, b);
  let h = 0, s = 0;
  const l = (max + min) / 2;
  if (max !== min) {
    const d = max - min;
    s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
    if (max === r) h = (g - b) / d + (g < b ? 6 : 0);
    else if (max === g) h = (b - r) / d + 2;
    else h = (r - g) / d + 4;
    h /= 6;
  }
  return [Math.round(h * 360), Math.round(s * 100), Math.round(l * 100)];
}

function hslToHex(h: number, s: number, l: number): string {
  s /= 100; l /= 100;
  const a = s * Math.min(l, 1 - l);
  const f = (n: number) => {
    const k = (n + h / 30) % 12;
    const col = l - a * Math.max(Math.min(k - 3, 9 - k, 1), -1);
    return Math.round(255 * col);
  };
  return rgbToHex(f(0), f(8), f(4));
}

function relLum(r: number, g: number, b: number): number {
  const f = (c: number) => {
    const v = c / 255;
    return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4);
  };
  return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b);
}

function contrastRatio(hexA: string, hexB: string): number {
  const la = relLum(...hexToRgb(hexA));
  const lb = relLum(...hexToRgb(hexB));
  return (Math.max(la, lb) + 0.05) / (Math.min(la, lb) + 0.05);
}

export const LiquidColorStudioWidget = defineComponent({
  name: "LiquidColorStudioWidget",
  description:
    "Interactive Color Studio with Windows screen eyedropper, image dominant-color extractor, editable HSL sliders, CSS gradient generator, HEX/RGB/HSL copy, WCAG contrast checker, and saved palettes.",
  props: z.object({
    title: z.string().optional(),
    colors: z.array(z.string()).optional(),
  }),
  component: ({ props }) => {
    const [palette, setPalette] = useWidgetState<string[]>("ColorStudioWidget.palette", () =>
      props.colors && props.colors.length > 0 ? props.colors : ["#38bdf8", "#34d399", "#fbbf24", "#fb7185", "#f8fafc"]
    );
    const [activeIdx, setActiveIdx] = useWidgetState("ColorStudioWidget.activeIdx", 0);
    const [angle, setAngle] = useWidgetState("ColorStudioWidget.angle", 135);
    const [saved, setSaved] = useState<string[][]>(() => {
      try {
        const all = JSON.parse(localStorage.getItem("island_palettes") || "[]");
        return all.filter((p: unknown) => Array.isArray(p) && p.length && p.every(c => /^#[a-f0-9]{6}$/i.test(c))).slice(0,12);
      } catch { return []; }
    });
    const [savedMsg, setSavedMsg] = useState("");

    const activeHex = palette[activeIdx] || "#38bdf8";
    const [r, g, b] = hexToRgb(activeHex);
    const [h, s, l] = rgbToHsl(r, g, b);

    useEffect(() => {
      return subscribeWidgetBus((ch, p) => {
        if (ch === "color_picker" && typeof p.hex === "string") {
          setPalette((prev) => prev.map((c, i) => (i === activeIdx ? String(p.hex) : c)));
        }
      });
    }, [activeIdx]);

    const updateHsl = (nh: number, ns: number, nl: number) => {
      const next = hslToHex(nh, ns, nl);
      setPalette((prev) => prev.map((c, i) => (i === activeIdx ? next : c)));
    };

    const copyText = (txt: string, label: string) => {
      postNativeBridge({ type: "copy_text", text: txt });
      setSavedMsg(`Copied ${label}`);
      setTimeout(() => setSavedMsg(""), 1600);
    };

    const extractFromImage = async (file: File) => {
      const img = new Image();
      const url = URL.createObjectURL(file);
      img.onload = () => {
        const c = document.createElement("canvas");
        c.width = 48;
        c.height = 48;
        const ctx = c.getContext("2d");
        if (ctx) {
          ctx.drawImage(img, 0, 0, 48, 48);
          const data = ctx.getImageData(0, 0, 48, 48).data;
          const buckets = new Map<string, number>();
          for (let i = 0; i < data.length; i += 16) {
            const qr = Math.round(data[i] / 32) * 32;
            const qg = Math.round(data[i + 1] / 32) * 32;
            const qb = Math.round(data[i + 2] / 32) * 32;
            const hx = rgbToHex(qr, qg, qb);
            buckets.set(hx, (buckets.get(hx) || 0) + 1);
          }
          const top = Array.from(buckets.entries())
            .sort((a, b) => b[1] - a[1])
            .slice(0, 5)
            .map(([hx]) => hx);
          if (top.length > 0) setPalette(top);
        }
        URL.revokeObjectURL(url);
      };
      img.src = url;
    };

    const wheel = (e: React.PointerEvent<HTMLDivElement>) => {
      const bounds = e.currentTarget.getBoundingClientRect();
      const x = (e.clientX - bounds.left) / bounds.width - 0.5;
      const y = (e.clientY - bounds.top) / bounds.height - 0.5;
      updateHsl((Math.atan2(y,x)*180/Math.PI + 360)%360, Math.min(100,Math.hypot(x,y)*200), l);
    };
    const gradientCss = `linear-gradient(${angle}deg, ${palette[0] || activeHex}, ${palette[1] || palette[0] || activeHex})`;
    const contrastWhite = contrastRatio(activeHex, "#ffffff");
    const contrastDark = contrastRatio(activeHex, "#0f172a");

    return (
      <div
        className="aw-root"
        style={{ padding: "11px 14px", gap: 8 }}
        onDragOver={(e) => e.preventDefault()}
        onDrop={(e) => {
          e.preventDefault();
          const f = e.dataTransfer?.files?.[0];
          if (f && f.type.startsWith("image/")) void extractFromImage(f);
        }}
      >
        <div className="aw-row-between">
          <span className="aw-label">{props.title || "Color Studio"}</span>
          <div className="aw-row-gap">
            {savedMsg && <span style={{ fontSize: 10.5, color: "#34d399" }}>{savedMsg}</span>}
            <button
              type="button"
              className="bar-icon-btn"
              title="Screen Eyedropper"
              aria-label="Pick screen color"
              onClick={() => postNativeBridge({ type: "pick_screen_color" })}
            >
              <Pipette className="size-3.5" />
            </button>
            <label className="bar-icon-btn" title="Extract from Image" style={{ cursor: "pointer" }}>
              <Upload className="size-3.5" />
              <input
                type="file"
                accept="image/*"
                style={{ display: "none" }}
                onChange={(e) => {
                  const f = e.target.files?.[0];
                  if (f) void extractFromImage(f);
                }}
              />
            </label>
            <button
              type="button"
              className="bar-icon-btn"
              title="Save Palette"
              aria-label="Save Palette"
              onClick={() => {
                try {
                  const palettes = [palette, ...saved.filter(p => p.join() !== palette.join())].slice(0, 12);
                  localStorage.setItem("island_palettes", JSON.stringify(palettes));
                  setSaved(palettes);
                  setSavedMsg("Palette saved ✓");
                  setTimeout(() => setSavedMsg(""), 1600);
                } catch {
                  setSavedMsg("Storage unavailable");
                }
              }}
            >
              <Bookmark className="size-3.5" />
            </button>
          </div>
        </div>

        {saved.length > 0 && <div style={{display:"flex",alignItems:"center",gap:6,overflowX:"auto"}}>
          <span style={{fontSize:11,opacity:0.7}}>Saved</span>
          {saved.map((p,i)=><button key={i} type="button" aria-label={"Load palette "+(i+1)}
            onClick={()=>{setActiveIdx(0);setPalette(p);}}
            style={{background:p.length===1?p[0]:"linear-gradient(90deg,"+p.join(",")+")",borderRadius:6,minWidth:42,height:18}}/>)}
        </div>}
        {/* Swatches */}
        <div style={{ display: "flex", gap: 6 }}>
          {palette.map((hex, i) => (
            <button
              key={i}
              type="button"
              aria-label={`Select color ${hex}`}
              onClick={() => setActiveIdx(i)}
              style={{
                flex: 1,
                height: 30,
                borderRadius: 10,
                background: hex,
                border: activeIdx === i ? "2px solid #fff" : "1px solid rgba(255,255,255,0.2)",
                cursor: "pointer",
              }}
            />
          ))}
        </div>

        {/* Gradient preview */}
        <div
          onClick={() => copyText(`background: ${gradientCss};`, "CSS Gradient")}
          style={{
            height: 28,
            borderRadius: 10,
            background: gradientCss,
            border: "1px solid rgba(255,255,255,0.16)",
            display: "flex",
            alignItems: "center",
            justifyContent: "space-between",
            padding: "0 10px",
            fontSize: 10.5,
            fontWeight: 600,
            color: "#fff",
            textShadow: "0 1px 4px rgba(0,0,0,0.6)",
            cursor: "pointer",
          }}
        >
          <span>Gradient ({angle}°)</span>
          <span className="flex items-center gap-1"><Copy className="size-3" /> Copy CSS</span>
        </div>

        <div style={{display:"grid",gridTemplateColumns:"minmax(80px, 30%) minmax(0, 1fr)",gap:16,alignItems:"center"}}>
          <div aria-label="Hue and saturation wheel" role="img" title="Drag to change hue and saturation"
            style={{aspectRatio:"1",borderRadius:"50%",position:"relative",touchAction:"none",cursor:"crosshair",
              background:"radial-gradient(circle, #808080, transparent 70%),conic-gradient(from 90deg,#f00,#ff0,#0f0,#0ff,#00f,#f0f,#f00)"}}
            onPointerDown={e=>{e.currentTarget.setPointerCapture(e.pointerId); wheel(e);}}
            onPointerMove={e=>{if(e.currentTarget.hasPointerCapture(e.pointerId)) wheel(e);}}>
            <i style={{position:"absolute",width:14,height:14,borderRadius:"50%",border:"2px solid white",boxShadow:"0 0 4px #000",background:activeHex,
              transform:"translate(-50%,-50%)",left:50+Math.cos(h*Math.PI/180)*s*0.48+"%",top:50+Math.sin(h*Math.PI/180)*s*0.48+"%"}}/>
          </div>
        {/* HSL Sliders */}
        <div style={{ display: "flex", flexDirection: "column", gap: 6 }}>
          <RangeSlider label="Hue" value={h} min={0} max={360} step={1} size="sm" color={activeHex} onChange={(nh) => updateHsl(nh, s, l)} />
          <RangeSlider label="Saturation" value={s} min={0} max={100} step={1} size="sm" color={activeHex} onChange={(ns) => updateHsl(h, ns, l)} />
          <RangeSlider label="Lightness" value={l} min={0} max={100} step={1} size="sm" color={activeHex} onChange={(nl) => updateHsl(h, s, nl)} />
          <RangeSlider label="Gradient Angle" value={angle} min={0} max={360} step={5} size="sm" color="#38bdf8" onChange={(a) => setAngle(Math.round(a))} />
        </div>

        </div>
        {/* Copy values + WCAG Contrast */}
        <div style={{ display: "grid", gridTemplateColumns: "repeat(3, 1fr)", gap: 6 }}>
          <button type="button" className="bar-icon-btn" style={{ width: "100%", borderRadius: 9, fontSize: 11, fontFamily: "var(--island-font-mono)" }} onClick={() => copyText(activeHex.toUpperCase(), "HEX")}>
            {activeHex.toUpperCase()}
          </button>
          <button type="button" className="bar-icon-btn" style={{ width: "100%", borderRadius: 9, fontSize: 10.5, fontFamily: "var(--island-font-mono)" }} onClick={() => copyText(`rgb(${r}, ${g}, ${b})`, "RGB")}>
            {r},{g},{b}
          </button>
          <button type="button" className="bar-icon-btn" style={{ width: "100%", borderRadius: 9, fontSize: 10.5, fontFamily: "var(--island-font-mono)" }} onClick={() => copyText(`hsl(${h}, ${s}%, ${l}%)`, "HSL")}>
            {h}° {s}% {l}%
          </button>
        </div>

        <div className="aw-row-between" style={{ fontSize: 11, opacity: 0.8 }}>
          <span className="island-num">On White: <b>{contrastWhite.toFixed(1)}:1</b> {contrastWhite >= 4.5 ? "AA✓" : "Low"}</span>
          <span className="island-num">On Dark: <b>{contrastDark.toFixed(1)}:1</b> {contrastDark >= 4.5 ? "AA✓" : "Low"}</span>
        </div>
      </div>
    );
  },
});
