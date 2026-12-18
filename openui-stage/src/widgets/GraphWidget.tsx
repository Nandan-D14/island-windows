import { remember, useWidgetState } from "../widgetState";
import React, { useEffect, useMemo, useRef, useState } from "react";
import { defineComponent } from "@openuidev/react-lang";
import { z } from "zod/v4";
import { ZoomIn, ZoomOut, RotateCcw, Plus, Trash2, TrendingUp } from "lucide-react";
import { compileMathExpression, numericalDerivative, type MathAst } from "../safeMath";
import { RangeSlider } from "@/components/liquid-glass/controls/RangeSlider";

const PALETTE = ["#38bdf8", "#34d399", "#fbbf24", "#fb7185", "#f8fafc"];

export const LiquidGraphWidget = defineComponent({
  name: "LiquidGraphWidget",
  description:
    "Interactive mathematical graphing calculator with multiple equations, adjustable variable sliders (a, b, c, k...), pan/zoom, crosshair coordinate inspection, and numerical derivative curve toggle.",
  props: z.object({
    title: z.string().optional(),
    equations: z
      .array(
        z.object({
          expr: z.string(),
          label: z.string().optional(),
          color: z.string().optional(),
        })
      )
      .optional(),
    variables: z
      .array(
        z.object({
          name: z.string(),
          label: z.string().optional(),
          value: z.number(),
          min: z.number().optional(),
          max: z.number().optional(),
          step: z.number().optional(),
        })
      )
      .optional(),
    showDerivative: z.boolean().optional(),
    xMin: z.number().optional(),
    xMax: z.number().optional(),
  }),
  component: ({ props }) => {
    const [eqs, setEqs] = useWidgetState("GraphWidget.eqs", () =>
      props.equations && props.equations.length > 0
        ? props.equations.map((e, i) => ({
            expr: e.expr,
            label: e.label || e.expr,
            color: e.color || PALETTE[i % PALETTE.length],
          }))
        : [{ expr: "a * sin(b * x) + c", label: "a·sin(bx)+c", color: PALETTE[0] }]
    );

    const [vars, setVars] = useWidgetState<Record<string, number>>("GraphWidget.vars", () => {
      const init: Record<string, number> = { a: 1.5, b: 1, c: 0 };
      if (props.variables) {
        for (const v of props.variables) {
          init[v.name.toLowerCase()] = v.value;
        }
      }
      return init;
    });

    const sliderDefs = useMemo(() => {
      if (props.variables && props.variables.length > 0) return props.variables;
      // Auto-detect common parameters a, b, c, k present in equations
      const text = eqs.map((e) => e.expr).join(" ").toLowerCase();
      const auto: { name: string; label?: string; value: number; min?: number; max?: number; step?: number }[] = [];
      for (const name of ["a", "b", "c", "k", "m"]) {
        if (new RegExp(`\\b${name}\\b`).test(text)) {
          auto.push({ name, value: vars[name] ?? 1, min: -5, max: 5, step: 0.1 });
        }
      }
      return auto;
    }, [props.variables, eqs, vars]);

    const [showDeriv, setShowDeriv] = useWidgetState("GraphWidget.showDeriv", Boolean(props.showDerivative));
    const [newExpr, setNewExpr] = useState("");
    const [viewport, setViewport] = useWidgetState("GraphWidget.viewport", () => ({
      cx: ((props.xMin ?? -6.28) + (props.xMax ?? 6.28)) / 2,
      cy: 0,
      spanX: Math.max(2, (props.xMax ?? 6.28) - (props.xMin ?? -6.28)),
    }));
    const [cursor, setHoverPt] = useState<{ px: number; py: number; x: number; y: number; dy: number } | null>(null);

    const canvasRef = useRef<HTMLCanvasElement | null>(null);
    const dragRef = useRef<{ active: boolean; x: number; y: number; cx: number; cy: number }>({
      active: false,
      x: 0,
      y: 0,
      cx: 0,
      cy: 0,
    });

    const compiled = useMemo(() => {
      return eqs.map((e) => {
        try {
          return { ...e, ast: compileMathExpression(e.expr) as MathAst, err: null as string | null };
        } catch (err: any) {
          return { ...e, ast: null as MathAst | null, err: err?.message || "Invalid" };
        }
      });
    }, [eqs]);

    const [selected, setSelected] = useWidgetState<number[]>("GraphWidget.selected", []);
    const pinned = useMemo(() => {
      const x = selected[0];
      const first = compiled.find(item => item.ast);
      if (!Number.isFinite(x) || !first?.ast) return null;
      const y = first.ast({ ...vars, x });
      if (!Number.isFinite(y)) return null;
      const dy = numericalDerivative(first.ast, x, vars);
      const px = 240 + (x - viewport.cx) * 480 / viewport.spanX;
      const py = 110 - (y - viewport.cy) * 480 / viewport.spanX;
      return {x,y,dy,px,py};
    }, [compiled, selected, viewport, vars]);
    useEffect(() => {
      remember("GraphWidget.point", pinned ? {x:pinned.x,y:pinned.y,slope:Number.isFinite(pinned.dy) ? pinned.dy : null} : null);
    }, [pinned]);
    const hoverPt = cursor ?? pinned;

    useEffect(() => {
      const c = canvasRef.current;
      const g = c?.getContext("2d");
      if (!c || !g) return;

      const w = c.width;
      const h = c.height;
      const spanY = viewport.spanX * (h / w);
      const x0 = viewport.cx - viewport.spanX / 2;
      const x1 = viewport.cx + viewport.spanX / 2;
      const y0 = viewport.cy - spanY / 2;
      const y1 = viewport.cy + spanY / 2;

      const toPx = (x: number) => ((x - x0) / viewport.spanX) * w;
      const toPy = (y: number) => h - ((y - y0) / spanY) * h;

      g.clearRect(0, 0, w, h);

      // Grid lines
      const rawStep = viewport.spanX / 8;
      const pow10 = Math.pow(10, Math.floor(Math.log10(rawStep)));
      const step = rawStep / pow10 < 2 ? pow10 : rawStep / pow10 < 5 ? 2 * pow10 : 5 * pow10;

      g.strokeStyle = "rgba(255,255,255,0.08)";
      g.lineWidth = 1;
      g.fillStyle = "rgba(255,255,255,0.42)";
      g.font = "10px 'Cascadia Code', monospace";

      for (let gx = Math.ceil(x0 / step) * step; gx <= x1; gx += step) {
        const px = toPx(gx);
        g.beginPath();
        g.moveTo(px, 0);
        g.lineTo(px, h);
        g.stroke();
        if (Math.abs(gx) > 1e-9) g.fillText(Number(gx.toFixed(2)).toString(), px + 3, Math.min(h - 6, Math.max(12, toPy(0) - 4)));
      }
      for (let gy = Math.ceil(y0 / step) * step; gy <= y1; gy += step) {
        const py = toPy(gy);
        g.beginPath();
        g.moveTo(0, py);
        g.lineTo(w, py);
        g.stroke();
        if (Math.abs(gy) > 1e-9) g.fillText(Number(gy.toFixed(2)).toString(), Math.min(w - 28, Math.max(4, toPx(0) + 4)), py - 3);
      }

      // Axes
      g.strokeStyle = "rgba(255,255,255,0.28)";
      g.lineWidth = 1.25;
      const axY = toPy(0);
      if (axY >= 0 && axY <= h) {
        g.beginPath();
        g.moveTo(0, axY);
        g.lineTo(w, axY);
        g.stroke();
      }
      const axX = toPx(0);
      if (axX >= 0 && axX <= w) {
        g.beginPath();
        g.moveTo(axX, 0);
        g.lineTo(axX, h);
        g.stroke();
      }

      // Plot each equation + optional derivative
      compiled.forEach((eq) => {
        if (!eq.ast) return;
        const plotCurve = (fn: (x: number) => number, color: string, dashed = false, width = 2.4) => {
          g.save();
          g.strokeStyle = color;
          g.lineWidth = width;
          if (dashed) g.setLineDash([5, 4]);
          g.beginPath();
          let penDown = false;
          let prevPy = 0;
          for (let px = 0; px <= w; px += 1.5) {
            const x = x0 + (px / w) * viewport.spanX;
            const y = fn(x);
            if (!Number.isFinite(y)) {
              penDown = false;
              continue;
            }
            const py = toPy(y);
            if (Math.abs(py - prevPy) > h * 0.9 && penDown) {
              penDown = false;
            }
            if (!penDown) {
              g.moveTo(px, py);
              penDown = true;
            } else {
              g.lineTo(px, py);
            }
            prevPy = py;
          }
          g.stroke();
          g.restore();
        };

        plotCurve((x) => eq.ast!({ ...vars, x }), eq.color, false, 2.4);
        if (showDeriv) {
          plotCurve((x) => numericalDerivative(eq.ast!, x, vars), "#fbbf24", true, 1.6);
        }
      });

      // Crosshair
      if (hoverPt) {
        g.save();
        g.strokeStyle = "rgba(56,189,248,0.45)";
        g.setLineDash([3, 3]);
        g.beginPath();
        g.moveTo(hoverPt.px, 0);
        g.lineTo(hoverPt.px, h);
        g.moveTo(0, hoverPt.py);
        g.lineTo(w, hoverPt.py);
        g.stroke();
        g.fillStyle = "#38bdf8";
        g.beginPath();
        g.arc(hoverPt.px, hoverPt.py, 4, 0, Math.PI * 2);
        g.fill();
        g.restore();
      }
    }, [compiled, vars, viewport, showDeriv, hoverPt]);

    const handleMouseMove = (e: React.MouseEvent<HTMLCanvasElement>) => {
      const c = canvasRef.current;
      if (!c) return;
      const rect = c.getBoundingClientRect();
      const px = ((e.clientX - rect.left) / rect.width) * c.width;
      const py = ((e.clientY - rect.top) / rect.height) * c.height;

      if (dragRef.current.active) {
        const dx = ((e.clientX - dragRef.current.x) / rect.width) * viewport.spanX;
        const spanY = viewport.spanX * (c.height / c.width);
        const dy = ((e.clientY - dragRef.current.y) / rect.height) * spanY;
        setViewport((v) => ({ ...v, cx: dragRef.current.cx - dx, cy: dragRef.current.cy + dy }));
        return;
      }

      const x0 = viewport.cx - viewport.spanX / 2;
      const x = x0 + (px / c.width) * viewport.spanX;
      const firstAst = compiled.find((item) => item.ast)?.ast;
      if (firstAst) {
        const y = firstAst({ ...vars, x });
        const dy = numericalDerivative(firstAst, x, vars);
        const spanY = viewport.spanX * (c.height / c.width);
        const y0 = viewport.cy - spanY / 2;
        const snapPy = Number.isFinite(y) ? c.height - ((y - y0) / spanY) * c.height : py;
        setHoverPt({ px, py: snapPy, x, y, dy });
      }
    };

    const addEquation = (e: React.FormEvent) => {
      e.preventDefault();
      const trimmed = newExpr.trim();
      if (!trimmed) return;
      setEqs((prev) => [...prev, { expr: trimmed, label: trimmed, color: PALETTE[prev.length % PALETTE.length] }]);
      setNewExpr("");
    };

    return (
      <div className="aw-root" style={{ padding: "12px 14px", gap: 10 }}>
        <div className="aw-row-between">
          <div className="aw-row-gap">
            <span className="aw-label">{props.title || "Graphing Lab"}</span>
            {hoverPt && Number.isFinite(hoverPt.y) && (
              <span className="aw-muted-mono island-num">
                ({hoverPt.x.toFixed(2)}, {hoverPt.y.toFixed(2)})
                {showDeriv && Number.isFinite(hoverPt.dy) ? ` · f'=${hoverPt.dy.toFixed(2)}` : ""}
              </span>
            )}
          </div>
          <div className="aw-row-gap">
            <button
              type="button"
              className={`bar-icon-btn ${showDeriv ? "is-active" : ""}`}
              title="Toggle derivative f'(x)"
              onClick={() => setShowDeriv((d) => !d)}
            >
              <TrendingUp className="size-3.5" />
            </button>
            <button
              type="button"
              className="bar-icon-btn"
              title="Zoom In"
              onClick={() => setViewport((v) => ({ ...v, spanX: Math.max(1, v.spanX * 0.72) }))}
            >
              <ZoomIn className="size-3.5" />
            </button>
            <button
              type="button"
              className="bar-icon-btn"
              title="Zoom Out"
              onClick={() => setViewport((v) => ({ ...v, spanX: Math.min(120, v.spanX * 1.38) }))}
            >
              <ZoomOut className="size-3.5" />
            </button>
            <button
              type="button"
              className="bar-icon-btn"
              title="Reset View"
              onClick={() => setViewport({ cx: 0, cy: 0, spanX: 12.56 })}
            >
              <RotateCcw className="size-3.5" />
            </button>
          </div>
        </div>

        <canvas
          ref={canvasRef}
          width={480}
          height={220}
          style={{
            width: "100%",
            height: 210,
            borderRadius: 14,
            background: "rgba(255,255,255,0.04)",
            border: "1px solid rgba(255,255,255,0.12)",
            cursor: dragRef.current.active ? "grabbing" : "crosshair",
          }}
          onMouseDown={(e) => {
            dragRef.current = { active: true, x: e.clientX, y: e.clientY, cx: viewport.cx, cy: viewport.cy };
          }}
          title="Click to select a point. Press Escape to clear."
          tabIndex={0}
          aria-label="Function plot"
          onKeyDown={e => { if (e.key === "Escape") setSelected([]); }}
          onMouseUp={e => {
            const drag = dragRef.current;
            if (drag.active && Math.hypot(e.clientX-drag.x, e.clientY-drag.y) < 4) {
              const rect = e.currentTarget.getBoundingClientRect();
              setSelected([viewport.cx + ((e.clientX-rect.left)/rect.width - 0.5)*viewport.spanX]);
            }
            dragRef.current.active = false;
          }}
          onMouseLeave={() => {
            dragRef.current.active = false;
            setHoverPt(null);
          }}
          onMouseMove={handleMouseMove}
          onWheel={(e) => {
            e.preventDefault();
            const factor = e.deltaY > 0 ? 1.14 : 0.88;
            setViewport((v) => ({ ...v, spanX: Math.max(0.8, Math.min(160, v.spanX * factor)) }));
          }}
        />

        {/* Equation chips */}
        <div style={{ display: "flex", flexDirection: "column", gap: 5 }}>
          {compiled.map((item, idx) => (
            <div key={idx} style={{ display: "flex", alignItems: "center", gap: 8, fontSize: 12 }}>
              <span style={{ width: 9, height: 9, borderRadius: 99, background: item.color, flexShrink: 0 }} />
              <input
                aria-label={`Equation ${idx + 1}`}
                value={item.expr}
                onChange={(e) =>
                  setEqs((prev) => prev.map((x, i) => (i === idx ? { ...x, expr: e.target.value } : x)))
                }
                style={{
                  flex: 1,
                  background: "rgba(255,255,255,0.06)",
                  border: item.err ? "1px solid rgba(251,113,133,0.65)" : "1px solid rgba(255,255,255,0.12)",
                  borderRadius: 8,
                  padding: "4px 8px",
                  color: "inherit",
                  fontFamily: "var(--island-font-mono)",
                  fontSize: 11.5,
                }}
              />
              {eqs.length > 1 && (
                <button
                  type="button"
                  className="bar-icon-btn"
                  aria-label="Remove equation"
                  onClick={() => setEqs((prev) => prev.filter((_, i) => i !== idx))}
                >
                  <Trash2 className="size-3" />
                </button>
              )}
            </div>
          ))}
          <form onSubmit={addEquation} style={{ display: "flex", gap: 6 }}>
            <input
              placeholder="Add equation e.g. cos(x) * exp(-0.1*x^2)"
              value={newExpr}
              onChange={(e) => setNewExpr(e.target.value)}
              style={{
                flex: 1,
                background: "rgba(255,255,255,0.04)",
                border: "1px solid rgba(255,255,255,0.1)",
                borderRadius: 8,
                padding: "4px 8px",
                color: "inherit",
                fontSize: 11.5,
              }}
            />
            <button type="submit" className="bar-icon-btn" aria-label="Add equation">
              <Plus className="size-3.5" />
            </button>
          </form>
        </div>

        {/* Variable sliders */}
        {sliderDefs.length > 0 && (
          <div style={{ display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(150px, 1fr))", gap: 8 }}>
            {sliderDefs.map((s) => {
              const key = s.name.toLowerCase();
              const val = vars[key] ?? s.value;
              return (
                <RangeSlider
                  key={s.name}
                  label={s.label || s.name}
                  value={val}
                  min={s.min ?? -5}
                  max={s.max ?? 5}
                  step={s.step ?? 0.1}
                  size="sm"
                  color="#38bdf8"
                  onChange={(nv) => setVars((prev) => ({ ...prev, [key]: Number(nv.toFixed(2)) }))}
                />
              );
            })}
          </div>
        )}
      </div>
    );
  },
});
