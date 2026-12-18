import { LiquidAmbientWidget } from "./ambientWidget";
import React, { useEffect, useMemo, useRef, useState } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { openuiLibrary } from "@openuidev/react-ui/genui-lib";
import { z } from "zod/v4";
import { GlassButton, GlassBadge } from "@/components/liquid-glass";
import { Copy, Check } from "lucide-react";
import {
  LiquidPianoWidget,
  LiquidDrumWidget,
  LiquidAudioDeckWidget,
  LiquidClockWidget,
  LiquidFocusWidget,
  LiquidCalcWidget,
  LiquidChecklistWidget,
  LiquidMetricWidget,
  LiquidControlsWidget,
} from "./appleWidgets";
import { LiquidGrooveWidget, LiquidFxRackWidget } from "./grooveWidgets";
import { LiquidForcesWidget } from "./widgets/Forces";
import { LiquidBriefWidget } from "./widgets/Brief";
import { LiquidGraphWidget } from "./widgets/GraphWidget";
import { LiquidFlashcardsWidget } from "./widgets/FlashcardsWidget";
import { LiquidDataAnalyticsWidget } from "./widgets/DataAnalyticsWidget";
import { LiquidSystemMonitorWidget } from "./widgets/SystemMonitorWidget";
import { LiquidColorStudioWidget } from "./widgets/ColorStudioWidget";
import { LiquidTravelWidget } from "./widgets/TravelWidget";
import { LiquidStudyProgressWidget } from "./widgets/StudyProgressWidget";

function buildSandboxedDoc(html: string): string {
  const trimmed = (html || "").trim();
  const baseStyle = `
    <style>
      *, *::before, *::after { box-sizing: border-box; }
      html, body {
        margin: 0;
        padding: 0;
        width: 100%;
        min-height: 0;
        color-scheme: dark;
        background: transparent !important;
        color: #f8fafc;
        font-family: "SF Pro Display", "Segoe UI Variable Display", "Segoe UI", system-ui, -apple-system, sans-serif;
        -webkit-font-smoothing: antialiased;
        overflow-x: hidden;
      }
      button {
        font-family: inherit;
        cursor: pointer;
        border-radius: 999px;
        border: 1px solid rgba(255,255,255,0.22);
        background: rgba(255,255,255,0.10);
        color: #f8fafc;
        padding: 7px 14px;
        font-weight: 600;
        font-size: 12px;
        backdrop-filter: blur(18px) saturate(160%);
        -webkit-backdrop-filter: blur(18px) saturate(160%);
        box-shadow: inset 0 1px 0 rgba(255,255,255,0.28), 0 4px 14px rgba(0,0,0,0.18);
        transition: transform 0.16s cubic-bezier(0.22,1,0.36,1), background 0.16s ease, box-shadow 0.16s ease;
      }
      button:hover {
        background: rgba(255,255,255,0.18);
        transform: translateY(-1px) scale(1.02);
      }
      button:active { transform: scale(0.95); }
      input[type="range"] { accent-color: #38bdf8; cursor: pointer; }
      canvas { display: block; border-radius: 14px; max-width: 100%; }
    </style>
    <script>
      // 1. Download WAV / SVG / JSON / HTML directly to Windows Downloads
      window.islandDownload = function(filename, dataOrBase64, isBase64) {
        window.parent.postMessage({
          type: "island_download",
          filename: filename || "island-export.wav",
          data: dataOrBase64,
          isBase64: !!isBase64
        }, "*");
      };

      // 2. Live cross-widget Event Bus (syncs Keyboard <-> Drum Pad <-> Player/Visualizer across separate desktop widgets!)
      window._islandBusListeners = [];
      window.islandEmit = function(channel, payload) {
        window.parent.postMessage({ type: "island_bus_emit", channel: String(channel || "default"), payload: payload }, "*");
      };
      window.onIslandBus = function(fn) {
        if (typeof fn === "function") window._islandBusListeners.push(fn);
      };
      window.addEventListener("message", function(e) {
        if (e.data && e.data.type === "island_bus_event") {
          for (var i = 0; i < window._islandBusListeners.length; i++) {
            try { window._islandBusListeners[i](e.data.channel, e.data.payload); } catch(_) {}
          }
        }
      });

      // 3. Bridge <a download> blob links automatically
      document.addEventListener("click", function(e) {
        var a = e.target && e.target.closest ? e.target.closest("a[download]") : null;
        if (!a || !a.href || !a.href.startsWith("blob:")) return;
        e.preventDefault();
        fetch(a.href).then(function(r){ return r.blob(); }).then(function(blob) {
          var fr = new FileReader();
          fr.onload = function() {
            var b64 = String(fr.result || "").split(",")[1] || "";
            window.islandDownload(a.getAttribute("download") || "download.wav", b64, true);
          };
          fr.readAsDataURL(blob);
        });
      });

      // 4. Right-click anywhere forwards to parent Liquid Glass context menu
      window.addEventListener("contextmenu", function(e) {
        e.preventDefault();
        window.parent.postMessage({ type: "island_contextmenu", x: e.clientX, y: e.clientY }, "*");
      });

      // 5. Drag widget freely by holding any blank area inside the interactive surface
      window.addEventListener("mousedown", function(e) {
        if (e.button !== 0) return;
        var el = e.target;
        if (el && el.closest && el.closest("button,input,select,textarea,a,canvas,[data-interactive],.key,.pad,.btn")) return;
        window.parent.postMessage({ type: "island_drag" }, "*");
      });

      // 6. Auto-report true content height so the desktop widget hugs its content with zero dead space
      window.addEventListener("load", function() {
        var sendH = function() {
          var h = Math.max(document.body.scrollHeight, document.body.getBoundingClientRect().height);
          if (h > 40) window.parent.postMessage({ type: "island_frame_height", height: h }, "*");
        };
        sendH();
        try {
          new ResizeObserver(sendH).observe(document.body);
        } catch(_) {}
      });
    </script>
  `;
  if (/<!doctype|<html/i.test(trimmed)) {
    if (/<\/head>/i.test(trimmed)) {
      return trimmed.replace(/<\/head>/i, `${baseStyle}</head>`);
    }
    return `${baseStyle}${trimmed}`;
  }
  return `<!doctype html><html><head><meta charset="utf-8"/>${baseStyle}</head><body>${trimmed}</body></html>`;
}

function sanitizeSvg(svg: string): string {
  return (svg || "")
    .replace(/<script[\s\S]*?<\/script>/gi, "")
    .replace(/\son[a-z]+\s*=\s*("[^"]*"|'[^']*'|[^\s>]+)/gi, "");
}

function copyText(text: string) {
  try {
    navigator.clipboard?.writeText(text);
  } catch {
    // ignore
  }
  try {
    (window as any).chrome?.webview?.postMessage({ type: "copy_text", text });
  } catch {
    // ignore
  }
}

export const InteractiveCanvas = defineComponent({
  name: "InteractiveCanvas",
  description:
    "Full-bleed transparent Liquid Glass HTML5/CSS/JS/Canvas/SVG interactive widget surface (NO outer boxes — blends seamlessly as one unified desktop widget). Supports playable instruments (Piano Keyboard, Drum Pad, Beat Sequencer, Visualizer + WAV export via window.islandDownload), cross-widget live sync via window.islandEmit(channel, payload) and window.onIslandBus((channel, payload) => ...), playable games, math/physics simulations, chemistry visualizers, and creative mini-apps. ALWAYS use transparent backgrounds (never opaque dark boxes, NEVER purple/indigo).",
  props: z.object({
    title: z.string(),
    subtitle: z.string().optional(),
    html: z.string(),
    height: z.number().optional(),
  }),
  component: ({ props }) => {
    const iframeRef = useRef<HTMLIFrameElement | null>(null);
    const [autoH, setAutoH] = useState<number>(Math.min(Math.max(props.height ?? 300, 140), 700));
    const srcDoc = useMemo(() => buildSandboxedDoc(props.html), [props.html]);

    useEffect(() => {
      if (props.height) setAutoH(Math.min(Math.max(props.height, 140), 700));
    }, [props.height]);

    useEffect(() => {
      const onMsg = (e: MessageEvent) => {
        if (e.source !== iframeRef.current?.contentWindow) return;
        if (e.data?.type === "island_frame_height" && typeof e.data.height === "number") {
          setAutoH(Math.min(Math.max(Math.ceil(e.data.height), 140), 720));
        }
      };
      window.addEventListener("message", onMsg);
      return () => window.removeEventListener("message", onMsg);
    }, []);

    return (
      <div className="unified-canvas-wrap" data-island-canvas="true">
        <iframe
          ref={iframeRef}
          className="interactive-frame"
          style={{ height: autoH }}
          sandbox="allow-scripts"
          allowTransparency={true}
          srcDoc={srcDoc}
          title={props.title}
        />
      </div>
    );
  },
});

export const DiagramSvg = defineComponent({
  name: "DiagramSvg",
  description:
    "Full-bleed transparent vector SVG diagram renderer (NO nested card box). Great for Chemistry (molecules, benzene rings, Lewis dot structures, Bohr atoms, orbitals), Math (geometry, unit circles, plots, matrices), Physics (forces, circuits, optics), and architecture flowcharts. Use crisp bright crystal/ice/emerald/amber/white strokes (#f8fafc, #38bdf8, #34d399, #fbbf24, #fb7185) — NEVER purple/indigo.",
  props: z.object({
    title: z.string(),
    caption: z.string().optional(),
    svg: z.string(),
    height: z.number().optional(),
  }),
  component: ({ props }) => {
    const safeSvg = useMemo(() => sanitizeSvg(props.svg), [props.svg]);
    const h = Math.min(Math.max(props.height ?? 260, 140), 540);

    return (
      <div className="unified-svg-wrap">
        <div
          className="svg-stage"
          style={{ minHeight: h }}
          dangerouslySetInnerHTML={{ __html: safeSvg }}
        />
        {props.caption && <div className="svg-caption">{props.caption}</div>}
      </div>
    );
  },
});

export const CopySnippet = defineComponent({
  name: "CopySnippet",
  description:
    "Minimal transparent Liquid Glass copyable formula / command / code snippet with a real Liquid Glass Copy button.",
  props: z.object({
    title: z.string(),
    label: z.string().optional(),
    code: z.string(),
    language: z.string().optional(),
  }),
  component: ({ props }) => {
    const [copied, setCopied] = useState(false);
    const onCopy = () => {
      copyText(props.code);
      setCopied(true);
      setTimeout(() => setCopied(false), 1600);
    };

    return (
      <div className="unified-snippet">
        <div className="snippet-row">
          <div className="snippet-meta">
            <span className="snippet-title">{props.title}</span>
            {(props.label || props.language) && (
              <span className="snippet-tag">
                {[props.label, props.language?.toUpperCase()].filter(Boolean).join(" · ")}
              </span>
            )}
          </div>
          <GlassButton
            size="sm"
            material="clear"
            tint={0.28}
            icon={copied ? <Check className="size-3.5" /> : <Copy className="size-3.5" />}
            iconPosition="start"
            onClick={onCopy}
          >
            {copied ? "Copied" : "Copy"}
          </GlassButton>
        </div>
        <pre className="copy-snippet-pre">{props.code}</pre>
      </div>
    );
  },
});

export const GlassLiveBadge = defineComponent({
  name: "GlassLiveBadge",
  description:
    "Liquid Glass flowing marquee badge for live status pills (e.g. 'LIVE', 'SYNCED', 'PLAYING', 'REC').",
  props: z.object({
    text: z.string(),
    tone: z.enum(["ice", "emerald", "amber", "rose"]).optional(),
  }),
  component: ({ props }) => {
    const bgMap: Record<string, string> = {
      ice: "bg-sky-500/80 text-white",
      emerald: "bg-emerald-500/80 text-white",
      amber: "bg-amber-500/80 text-white",
      rose: "bg-rose-500/80 text-white",
    };
    return (
      <div className="inline-flex">
        <GlassBadge className={bgMap[props.tone || "ice"]} tint={0.76}>
          {props.text}
        </GlassBadge>
      </div>
    );
  },
});

export const islandOpenUiLibrary = openuiLibrary.extend({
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
