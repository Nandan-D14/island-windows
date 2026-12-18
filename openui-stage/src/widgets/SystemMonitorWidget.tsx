import { useWidgetState } from "../widgetState";
import React, { useEffect, useState } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { z } from "zod/v4";
import { Cpu, HardDrive, Battery, Wifi, Maximize2, Minimize2 } from "lucide-react";
import { postNativeBridge, subscribeWidgetBus } from "../widgetBus";

interface NativeSystemTelemetry {
  cpuPct: number;
  ramPct: number;
  ramUsedGb: number;
  ramTotalGb: number;
  diskPct: number;
  diskMiBs?: number;
  gpuPct?: number;
  batteryPct: number;
  batteryState: string;
  netDownKbps: number;
  netUpKbps: number;
}

function Spark({ values, color }: { values: number[]; color: string }) {
  if (values.length < 2) return null;
  const max = Math.max(100, ...values);
  const pts = values.map((v, i) => `${(i / (values.length - 1)) * 120},${28 - (v / max) * 24}`).join(" ");
  return (
    <svg viewBox="0 0 120 30" style={{ width: "100%", height: 26 }}>
      <polyline fill="none" stroke={color} strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" points={pts} />
    </svg>
  );
}

export const LiquidSystemMonitorWidget = defineComponent({
  name: "LiquidSystemMonitorWidget",
  description:
    "Live Windows System Monitor powered by real Win32 CPU, RAM, Disk, Battery, and Network telemetry with rolling sparklines and compact/expanded toggle.",
  props: z.object({
    title: z.string().optional(),
    compact: z.boolean().optional(),
  }),
  component: ({ props }) => {
    const [compact, setCompact] = useWidgetState("monitor.compact", Boolean(props.compact));
    const [stats, setStats] = useState<NativeSystemTelemetry | null>(null);
    const [cpuHist, setCpuHist] = useState<number[]>([]);
    const [ramHist, setRamHist] = useState<number[]>([]);

    useEffect(() => {
      const unsub = subscribeWidgetBus((ch, p) => {
        if (ch === "system_stats" && p.kind === "native_stats") {
          const next: NativeSystemTelemetry = {
            cpuPct: Number(p.cpuPct ?? 0),
            ramPct: Number(p.ramPct ?? 0),
            ramUsedGb: Number(p.ramUsedGb ?? 0),
            ramTotalGb: Number(p.ramTotalGb ?? 0),
            diskPct: Number(p.diskPct ?? 0),
            diskMiBs: typeof p.diskMiBs === "number" ? p.diskMiBs : undefined,
            gpuPct: typeof p.gpuPct === "number" ? p.gpuPct : undefined,
            batteryPct: Number(p.batteryPct ?? -1),
            batteryState: String(p.batteryState ?? ""),
            netDownKbps: Number(p.netDownKbps ?? 0),
            netUpKbps: Number(p.netUpKbps ?? 0),
          };
          setStats(next);
          setCpuHist((h) => [...h.slice(-19), next.cpuPct]);
          setRamHist((h) => [...h.slice(-19), next.ramPct]);
        }
      });

      postNativeBridge({ type: "request_native_stats" });
      const id = window.setInterval(() => {
        postNativeBridge({ type: "request_native_stats" });
      }, 1500);

      return () => {
        unsub();
        clearInterval(id);
      };
    }, []);

    return (
      <div className="aw-root" style={{ padding: "12px 14px", gap: 10 }}>
        <div className="aw-row-between">
          <span className="aw-label">{props.title || "Windows System"}</span>
          <button
            type="button"
            className="bar-icon-btn"
            aria-label={compact ? "Expand metrics" : "Compact metrics"}
            onClick={() => setCompact((c) => !c)}
          >
            {compact ? <Maximize2 className="size-3.5" /> : <Minimize2 className="size-3.5" />}
          </button>
        </div>

        {!stats ? (
          <div style={{ padding: "18px 8px", textAlign: "center", fontSize: 12, opacity: 0.65 }}>
            Reading live Windows telemetry…
          </div>
        ) : (
          <div style={{ display: "grid", gridTemplateColumns: compact ? "1fr 1fr" : "1fr 1fr", gap: 8 }}>
            <div style={{ padding: "10px 12px", borderRadius: 14, background: "rgba(255,255,255,0.06)", border: "1px solid rgba(255,255,255,0.1)" }}>
              <div className="aw-row-between" style={{ fontSize: 11, opacity: 0.7 }}>
                <span className="flex items-center gap-1.5"><Cpu className="size-3 text-emerald-400" /> CPU</span>
                <span className="island-num font-semibold">{stats.cpuPct.toFixed(0)}%</span>
              </div>
              {!compact && <Spark values={cpuHist} color="#34d399" />}
            </div>

            <div style={{ padding: "10px 12px", borderRadius: 14, background: "rgba(255,255,255,0.06)", border: "1px solid rgba(255,255,255,0.1)" }}>
              <div className="aw-row-between" style={{ fontSize: 11, opacity: 0.7 }}>
                <span className="flex items-center gap-1.5"><HardDrive className="size-3 text-sky-400" /> RAM</span>
                <span className="island-num font-semibold">{stats.ramPct.toFixed(0)}%</span>
              </div>
              <div style={{ fontSize: 10.5, opacity: 0.65, marginTop: 2 }} className="island-num">
                {stats.ramUsedGb.toFixed(1)} / {stats.ramTotalGb.toFixed(0)} GB
              </div>
              {!compact && <Spark values={ramHist} color="#38bdf8" />}
            </div>

            {!compact && (
              <>
                <div style={{ padding: "10px 12px", borderRadius: 14, background: "rgba(255,255,255,0.06)", border: "1px solid rgba(255,255,255,0.1)" }}>
                  <div className="aw-row-between" style={{ fontSize: 11, opacity: 0.7 }}>
                    <span className="flex items-center gap-1.5"><Wifi className="size-3 text-amber-400" /> Network</span>
                  </div>
                  <div className="island-num" style={{ fontSize: 12, fontWeight: 600, marginTop: 4 }}>
                    ↓ {stats.netDownKbps.toFixed(0)} KB/s · ↑ {stats.netUpKbps.toFixed(0)} KB/s
                  </div>
                </div>

                <div style={{ padding: "10px 12px", borderRadius: 14, background: "rgba(255,255,255,0.06)", border: "1px solid rgba(255,255,255,0.1)" }}>
                  <div className="aw-row-between" style={{ fontSize: 11, opacity: 0.7 }}>
                    <span className="flex items-center gap-1.5"><Battery className="size-3 text-rose-400" /> Battery & Disk</span>
                    <span className="island-num font-semibold">{stats.batteryPct >= 0 ? `${stats.batteryPct}%` : "AC"}</span>
                  </div>
                  <div className="island-num" style={{ fontSize: 11, opacity: 0.7, marginTop: 4 }}>
                    {stats.batteryState || "Power"} · Disk {stats.diskPct.toFixed(0)}% used
                  </div>
                </div>
                {(stats.diskMiBs != null || stats.gpuPct != null) &&
                  <div className="aw-row-between island-num" style={{gridColumn:"1 / -1",padding:"4px 10px",fontSize:12}}>
                    {stats.diskMiBs != null && <span>Disk I/O · {stats.diskMiBs.toFixed(1)} MiB/s</span>}
                    {stats.gpuPct != null && <span>GPU peak engine · {Math.round(stats.gpuPct)}%</span>}
                  </div>}
              </>
            )}
          </div>
        )}
      </div>
    );
  },
});
