import { useWidgetState } from "../widgetState";
import React, { useMemo, useState } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { z } from "zod/v4";
import { ArrowUpDown, Download, Upload, Search } from "lucide-react";
import { downloadToWindows, subscribeWidgetBus } from "../widgetBus";

type ChartKind = "bar" | "line" | "area" | "pie" | "donut";

const COLORS = ["#38bdf8", "#34d399", "#fbbf24", "#fb7185", "#e2e8f0", "#60a5fa", "#2dd4bf"];

import { readTable } from "../sheet";
import { csvField } from "../csv";

export const LiquidDataAnalyticsWidget = defineComponent({
  name: "LiquidDataAnalyticsWidget",
  description:
    "Smart Data Analytics widget supporting CSV/TSV/XLSX drag-and-drop file parsing, interactive bar/line/area/pie/donut charts, column selection, text filtering, sortable table, summary statistics (count/sum/avg/min/max), and CSV/JSON export.",
  props: z.object({
    title: z.string().optional(),
    columns: z.array(z.string()),
    rows: z.array(z.record(z.string(), z.union([z.string(), z.number(), z.boolean(), z.null()]))),
    chartType: z.enum(["bar", "line", "area", "pie", "donut"]).optional(),
    labelCol: z.string().optional(),
    valueCol: z.string().optional(),
  }),
  component: ({ props }) => {
    const [columns, setColumns] = useWidgetState<string[]>("DataAnalyticsWidget.columns", () => props.columns || []);
    const [rawRows, setRawRows] = useWidgetState<Record<string, unknown>[]>("DataAnalyticsWidget.rawRows", () => props.rows || []);
    const [chartType, setChartType] = useWidgetState<ChartKind>("DataAnalyticsWidget.chartType", props.chartType || "bar");
    React.useEffect(() => subscribeWidgetBus((channel, p) => {
      if (channel === "workspace" && p.kind === "set_chart" &&
        ["bar","line","area","pie","donut"].includes(String(p.chartType))) setChartType(p.chartType as ChartKind);
    }), []);
    const [filter, setFilter] = useWidgetState("DataAnalyticsWidget.filter", "");
    const [sortCol, setSortCol] = useWidgetState<string>("DataAnalyticsWidget.sortCol", "");
    const [sortAsc, setSortAsc] = useWidgetState("DataAnalyticsWidget.sortAsc", true);
    const [importError, setImportError] = useState("");
    const [hoverIdx, setHoverIdx] = useState<number | null>(null);

    const numericCols = useMemo(
      () =>
        columns.filter((c) =>
          rawRows.some((r) => typeof r[c] === "number" || (typeof r[c] === "string" && Number.isFinite(Number(r[c]))))
        ),
      [columns, rawRows]
    );

    const [labelCol, setLabelCol] = useWidgetState("DataAnalyticsWidget.labelCol", () => props.labelCol || columns[0] || "");
    const [valueCol, setValueCol] = useWidgetState("DataAnalyticsWidget.valueCol", () => props.valueCol || numericCols[0] || columns[1] || columns[0] || "");

    const filteredRows = useMemo(() => {
      const q = filter.trim().toLowerCase();
      let list = q
        ? rawRows.filter((r) => columns.some((c) => String(r[c] ?? "").toLowerCase().includes(q)))
        : [...rawRows];
      if (sortCol) {
        list.sort((a, b) => {
          const va = a[sortCol];
          const vb = b[sortCol];
          const na = Number(va);
          const nb = Number(vb);
          const cmp = Number.isFinite(na) && Number.isFinite(nb) ? na - nb : String(va ?? "").localeCompare(String(vb ?? ""));
          return sortAsc ? cmp : -cmp;
        });
      }
      return list;
    }, [rawRows, columns, filter, sortCol, sortAsc]);

    const chartData = useMemo(() => {
      return filteredRows.slice(0, 24).map((r, i) => ({
        label: String(r[labelCol] ?? `#${i + 1}`),
        value: Number(r[valueCol]) || 0,
      }));
    }, [filteredRows, labelCol, valueCol]);

    const summary = useMemo(() => {
      const nums = filteredRows.filter(r => r[valueCol] != null && String(r[valueCol]).trim()).map((r) => Number(r[valueCol])).filter((n) => Number.isFinite(n));
      if (nums.length === 0) return { count: filteredRows.length, sum: 0, avg: 0, min: 0, max: 0 };
      const sum = nums.reduce((a, b) => a + b, 0);
      return {
        count: nums.length,
        sum,
        avg: sum / nums.length,
        min: Math.min(...nums),
        max: Math.max(...nums),
      };
    }, [filteredRows, valueCol]);

    const handleFile = async (file?: File) => {
      if (!file) return;
      let parsed;
      try {
        parsed = await readTable(file);
        setImportError("");
        setFilter("");
        setSortCol("");
      } catch (error) {
        setImportError(error instanceof Error ? error.message : "Could not open this file.");
        return;
      }
      if (parsed.headers.length > 0 && parsed.rows.length > 0) {
        setColumns(parsed.headers);
        setRawRows(parsed.rows);
        setLabelCol(parsed.headers[0]);
        const numCol = parsed.headers.find((h) => parsed.rows.some(row => typeof row[h] === "number"));
        setValueCol(numCol || parsed.headers[1] || parsed.headers[0]);
      }
    };

    const exportCsv = () => {
      const lines = [
        columns.map(csvField).join(","),
        ...filteredRows.map(r => columns.map(c => csvField(r[c])).join(",")),
      ].join("\n");
      downloadToWindows("island-analytics.csv", lines, false);
    };

    const maxVal = Math.max(1, ...chartData.map((d) => Math.abs(d.value)));
    const totalVal = Math.max(1e-9, chartData.reduce((a, b) => a + Math.max(0, b.value), 0));

    return (
      <div className="aw-root" style={{ padding: "12px 14px", gap: 10 }} onDragOver={(e) => e.preventDefault()} onDrop={e => { e.preventDefault(); void handleFile(e.dataTransfer.files[0]); }}>
        {importError && <span role="alert">{importError}</span>}
        <div className="aw-row-between" style={{ flexWrap: "wrap", gap: 6 }}>
          <div className="aw-row-gap">
            <span className="aw-label">{props.title || "Data Analytics"}</span>
            <span className="aw-muted-mono island-num">{filteredRows.length} rows</span>
          </div>
          <div className="aw-row-gap">
            {(["bar", "line", "area", "pie", "donut"] as ChartKind[]).map((k) => (
              <button
                key={k}
                type="button"
                className={`bar-icon-btn ${chartType === k ? "is-active" : ""}`}
                style={{ width: "auto", padding: "0 7px", fontSize: 10.5, textTransform: "capitalize" }}
                onClick={() => setChartType(k)}
              >
                {k}
              </button>
            ))}
            <button type="button" className="bar-icon-btn" aria-label="Export JSON" title="Export JSON"
              onClick={() => downloadToWindows("island-analytics.json", JSON.stringify(filteredRows, null, 2), false)}>
              <span style={{fontSize:11,fontWeight:600}}>{"{ }"}</span>
            </button>
            <button type="button" className="bar-icon-btn" title="Export CSV" aria-label="Export CSV" onClick={exportCsv}>
              <Download className="size-3.5" />
            </button>
          </div>
        </div>

        {/* Summary KPI Strip */}
        <div style={{ display: "grid", gridTemplateColumns: "repeat(4, 1fr)", gap: 6 }}>
          {[
            { k: "Sum", v: summary.sum.toLocaleString(undefined, { maximumFractionDigits: 1 }) },
            { k: "Avg", v: summary.avg.toLocaleString(undefined, { maximumFractionDigits: 1 }) },
            { k: "Min", v: summary.min.toLocaleString(undefined, { maximumFractionDigits: 1 }) },
            { k: "Max", v: summary.max.toLocaleString(undefined, { maximumFractionDigits: 1 }) },
          ].map((s) => (
            <div
              key={s.k}
              style={{
                padding: "6px 8px",
                borderRadius: 10,
                background: "rgba(255,255,255,0.06)",
                border: "1px solid rgba(255,255,255,0.1)",
              }}
            >
              <div style={{ fontSize: 10, opacity: 0.58 }}>{s.k}</div>
              <div className="island-num" style={{ fontSize: 14, fontWeight: 600 }}>{s.v}</div>
            </div>
          ))}
        </div>

        {/* Controls: Column selectors + Filter */}
        <div style={{ display: "flex", gap: 6, flexWrap: "wrap", alignItems: "center" }}>
          <select
            aria-label="Label column"
            value={labelCol}
            onChange={(e) => setLabelCol(e.target.value)}
            style={{ background: "rgba(255,255,255,0.08)", border: "1px solid rgba(255,255,255,0.14)", borderRadius: 8, padding: "4px 6px", color: "inherit", fontSize: 11 }}
          >
            {columns.map((c) => <option key={c} value={c} style={{ color: "#111" }}>{c}</option>)}
          </select>
          <select
            aria-label="Value column"
            value={valueCol}
            onChange={(e) => setValueCol(e.target.value)}
            style={{ background: "rgba(255,255,255,0.08)", border: "1px solid rgba(255,255,255,0.14)", borderRadius: 8, padding: "4px 6px", color: "inherit", fontSize: 11 }}
          >
            {(numericCols.length > 0 ? numericCols : columns).map((c) => <option key={c} value={c} style={{ color: "#111" }}>{c}</option>)}
          </select>
          <div style={{ flex: 1, minWidth: 110, display: "flex", alignItems: "center", gap: 5, background: "rgba(255,255,255,0.06)", border: "1px solid rgba(255,255,255,0.12)", borderRadius: 8, padding: "3px 8px" }}>
            <Search className="size-3 opacity-60" />
            <input
              aria-label="Filter rows"
              placeholder="Filter… or drop a sheet"
              value={filter}
              onChange={(e) => setFilter(e.target.value)}
              style={{ flex: 1, minWidth: 0, background: "transparent", border: "none", outline: "none", color: "inherit", fontSize: 11 }}
            />
          </div>
          <label className="bar-icon-btn" title="Open CSV, TSV or XLSX" style={{ cursor: "pointer" }}>
            <Upload className="size-3.5" />
            <input
              type="file"
              accept=".csv,.tsv,.txt,.xlsx"
              style={{ display: "none" }}
              onChange={(e) => {
                void handleFile(e.target.files?.[0]);
                e.target.value = "";
              }}
            />
          </label>
        </div>

        {/* SVG Chart */}
        {chartData.length > 0 && (
          <div style={{ position: "relative", borderRadius: 14, background: "rgba(255,255,255,0.04)", border: "1px solid rgba(255,255,255,0.1)", padding: "8px 10px" }}>
            {hoverIdx !== null && chartData[hoverIdx] && (
              <div style={{ position: "absolute", top: 6, right: 10, fontSize: 11, fontWeight: 600, color: "#38bdf8" }} className="island-num">
                {chartData[hoverIdx].label}: {chartData[hoverIdx].value.toLocaleString()}
              </div>
            )}
            {chartType === "pie" || chartType === "donut" ? (
              <div style={{ display: "flex", alignItems: "center", gap: 14 }}>
                <svg viewBox="0 0 140 140" style={{ width: 130, height: 130, flexShrink: 0 }}>
                  {(() => {
                    let acc = 0;
                    return chartData.slice(0, 7).map((d, i) => {
                      const val = Math.max(0, d.value);
                      const frac = val / totalVal;
                      const a0 = acc * Math.PI * 2 - Math.PI / 2;
                      acc += frac;
                      const a1 = acc * Math.PI * 2 - Math.PI / 2;
                      const r = 56;
                      const ir = chartType === "donut" ? 32 : 0;
                      const large = frac > 0.5 ? 1 : 0;
                      const x0 = 70 + r * Math.cos(a0), y0 = 70 + r * Math.sin(a0);
                      const x1 = 70 + r * Math.cos(a1), y1 = 70 + r * Math.sin(a1);
                      const path = ir > 0
                        ? `M ${70 + ir * Math.cos(a0)} ${70 + ir * Math.sin(a0)} L ${x0} ${y0} A ${r} ${r} 0 ${large} 1 ${x1} ${y1} L ${70 + ir * Math.cos(a1)} ${70 + ir * Math.sin(a1)} A ${ir} ${ir} 0 ${large} 0 ${70 + ir * Math.cos(a0)} ${70 + ir * Math.sin(a0)} Z`
                        : `M 70 70 L ${x0} ${y0} A ${r} ${r} 0 ${large} 1 ${x1} ${y1} Z`;
                      return (
                        <path
                          key={i}
                          d={path}
                          fill={COLORS[i % COLORS.length]}
                          opacity={hoverIdx === null || hoverIdx === i ? 0.92 : 0.45}
                          onMouseEnter={() => setHoverIdx(i)}
                          onMouseLeave={() => setHoverIdx(null)}
                        />
                      );
                    });
                  })()}
                </svg>
                <div style={{ display: "flex", flexDirection: "column", gap: 4, flex: 1, minWidth: 0 }}>
                  {chartData.slice(0, 7).map((d, i) => (
                    <div key={i} style={{ display: "flex", justifyContent: "space-between", fontSize: 11, gap: 6 }}>
                      <span style={{ display: "flex", alignItems: "center", gap: 6, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }}>
                        <span style={{ width: 8, height: 8, borderRadius: 99, background: COLORS[i % COLORS.length], flexShrink: 0 }} />
                        {d.label}
                      </span>
                      <span className="island-num" style={{ opacity: 0.78 }}>{Math.round((Math.max(0, d.value) / totalVal) * 100)}%</span>
                    </div>
                  ))}
                </div>
              </div>
            ) : (
              <svg viewBox="0 0 420 130" style={{ width: "100%", height: 128 }}>
                {chartType === "bar" &&
                  chartData.map((d, i) => {
                    const bw = 400 / chartData.length;
                    const bh = Math.max(3, (Math.abs(d.value) / maxVal) * 96);
                    const x = 10 + i * bw + bw * 0.14;
                    const y = 108 - bh;
                    return (
                      <g key={i} onMouseEnter={() => setHoverIdx(i)} onMouseLeave={() => setHoverIdx(null)}>
                        <rect
                          x={x}
                          y={y}
                          width={Math.max(4, bw * 0.72)}
                          height={bh}
                          rx={4}
                          fill={COLORS[i % COLORS.length]}
                          opacity={hoverIdx === null || hoverIdx === i ? 0.9 : 0.45}
                        />
                        <text x={x + Math.max(4, bw * 0.72) / 2} y={124} textAnchor="middle" fill="rgba(255,255,255,0.55)" fontSize="9">
                          {d.label.slice(0, 6)}
                        </text>
                      </g>
                    );
                  })}
                {(chartType === "line" || chartType === "area") && (() => {
                  const pts = chartData.map((d, i) => ({
                    x: 14 + (chartData.length === 1 ? 196 : (i / (chartData.length - 1)) * 392),
                    y: 108 - (d.value / maxVal) * 92,
                  }));
                  const linePath = pts.map((p, i) => `${i === 0 ? "M" : "L"}${p.x.toFixed(1)},${p.y.toFixed(1)}`).join(" ");
                  const areaPath = `${linePath} L${pts[pts.length - 1].x.toFixed(1)},108 L${pts[0].x.toFixed(1)},108 Z`;
                  return (
                    <>
                      {chartType === "area" && <path d={areaPath} fill="rgba(56,189,248,0.22)" />}
                      <path d={linePath} fill="none" stroke="#38bdf8" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round" />
                      {pts.map((p, i) => (
                        <circle
                          key={i}
                          cx={p.x}
                          cy={p.y}
                          r={hoverIdx === i ? 5 : 3}
                          fill="#38bdf8"
                          onMouseEnter={() => setHoverIdx(i)}
                          onMouseLeave={() => setHoverIdx(null)}
                        />
                      ))}
                    </>
                  );
                })()}
              </svg>
            )}
          </div>
        )}

        {/* Sortable Table */}
        <div style={{ maxHeight: 156, overflowY: "auto", borderRadius: 12, border: "1px solid rgba(255,255,255,0.1)" }}>
          <table style={{ width: "100%", borderCollapse: "collapse", fontSize: 11.5 }}>
            <thead>
              <tr style={{ background: "rgba(255,255,255,0.06)", position: "sticky", top: 0 }}>
                {columns.map((c) => (
                  <th
                    key={c}
                    onClick={() => {
                      if (sortCol === c) setSortAsc(!sortAsc);
                      else {
                        setSortCol(c);
                        setSortAsc(true);
                      }
                    }}
                    style={{ textAlign: "left", padding: "6px 8px", cursor: "pointer", fontWeight: 600, whiteSpace: "nowrap" }}
                  >
                    <span style={{ display: "inline-flex", alignItems: "center", gap: 4 }}>
                      {c} <ArrowUpDown className="size-2.5 opacity-50" />
                    </span>
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {filteredRows.slice(0, 40).map((r, ri) => (
                <tr key={ri} style={{ borderTop: "1px solid rgba(255,255,255,0.07)" }}>
                  {columns.map((c) => (
                    <td key={c} className="island-num" style={{ padding: "5px 8px", opacity: 0.88 }}>
                      {String(r[c] ?? "")}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    );
  },
});
