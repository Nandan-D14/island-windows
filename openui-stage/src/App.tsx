import React, { useEffect, useState, useCallback, useRef, useMemo } from "react";
import "./designTokens.css";
import "./study.css";
import { flushSnapshot, readSnapshot, remember, restoreSnapshot, setStreaming, type WidgetSnapshot } from "./widgetState";
import { ThemeProvider } from "@openuidev/react-ui";
import { Renderer } from "@openuidev/react-lang";
import {
  GlassStyles,
  GlassCard,
  GlassButton,
  setGlassTempo,
} from "@/components/liquid-glass";
import {
  Focus,
  Ellipsis,
  Copy,
  EyeOff,
  X,
  Star,
  Download,
  Code2,
  Minimize2,
  Maximize2,
  Layers,
  Trash2,
  Pin,
  Sparkles,
  RefreshCw,
  CopyPlus,
  Undo2,
  Redo2,
  Scaling,
  Send,
} from "lucide-react";
import { islandOpenUiLibrary } from "./islandLibrary";
import { WIDGET_THEMES, normalizeThemeId, type WidgetThemeId } from "./themes";
import {
  dispatchIncomingBus,
  setWidgetContext,
  setWorkspaceStateSnapshot,
} from "./widgetBus";

setGlassTempo("quick");

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage: (msg: unknown) => void;
        addEventListener: (type: string, fn: (e: { data: unknown }) => void) => void;
        removeEventListener: (type: string, fn: (e: { data: unknown }) => void) => void;
      };
    };
  }
}

interface SavedItem {
  id: string;
  title: string;
  size: string;
  model: string;
  savedAt: string;
  count: number;
  preview?: Array<{x:number;y:number;w:number;h:number;kind:string}>;
  pinned: boolean;
}

function LibraryPreview({item}:{item:SavedItem}) {
  const cards = item.preview ?? [];
  if (!cards.length) return null;
  const left = Math.min(...cards.map(c=>c.x)), top = Math.min(...cards.map(c=>c.y));
  const w = Math.max(1,...cards.map(c=>c.x+c.w-left));
  const h = Math.max(1,...cards.map(c=>c.y+c.h-top));
  const colors: Record<string,string> = {Focus:"#72ebc5",Checklist:"#ffb688",Flashcards:"#66ceff",StudyProgress:"#f9d256",
    ColorStudio:"#fa8892",Graph:"#52dfcd",Ambient:"#86bdfb",Groove:"#ffaa5e"};
  return <svg width="64" height="46" viewBox={`0 0 ${w} ${h}`} aria-hidden="true" style={{gridRow:"span 2"}}>
    {cards.map((c,i)=><g key={i} transform={`translate(${c.x-left} ${c.y-top}) scale(${c.w/100} ${c.h/80})`} color={colors[c.kind] ?? "#83bffd"}>
      <rect x="2" y="2" rx="12" width="96" height="76" fill="currentColor" fillOpacity=".18"/>
      {c.kind==="Focus" ? <circle cx="50" cy="40" r="25" fill="none" stroke="currentColor" strokeWidth="7" strokeDasharray="127 33"/> :
        /Graph|Groove|Metric|Monitor/.test(c.kind) ? <path d="M9 47 Q25 -6 49 40 T91 34" stroke="currentColor" fill="none" strokeWidth="6"/> :
        [0,1,2].map(n=><rect key={n} x="14" y={17+n*19} width={n===2?46:72} height="9" rx="4" fill="currentColor" opacity={1-n*.2}/>)}
    </g>)}
  </svg>;
}

type SizePreset = "small" | "medium" | "large" | "wide" | "app";

const SIZE_PRESET_CYCLE: SizePreset[] = ["small", "medium", "large", "wide", "app"];
const SIZE_PRESET_DIMS: Record<SizePreset, { w: number; h: number; label: string }> = {
  small: { w: 320, h: 262, label: "Small" },
  medium: { w: 440, h: 310, label: "Medium" },
  large: { w: 480, h: 460, label: "Large" },
  wide: { w: 660, h: 340, label: "Wide" },
  app: { w: 840, h: 580, label: "App" },
};

interface HistoryEntry {
  title: string;
  code: string;
  themeId: WidgetThemeId;
  state?: WidgetSnapshot;
}

interface IncomingPayload {
  type:
    | "render"
    | "clear"
    | "error"
    | "status"
    | "saved_list"
    | "toast"
    | "open_library"
    | "theme"
    | "bus_event"
    | "backdrop"
    | "workspace_context"
    | "pin_state"
    | "restore_state"
    | "rename"
    | "native_stats";
  renderId?: number;
  title?: string;
  code?: string;
  isStreaming?: boolean;
  model?: string;
  stepText?: string;
  message?: string;
  theme?: string;
  items?: SavedItem[];
  channel?: string;
  payload?: unknown;
  dataUrl?: string;
  workspaceId?: string;
  widgetId?: string;
  state?: WidgetSnapshot;
  workspaceState?: Record<string, unknown>;
  pinned?: boolean;
}

function postToHost(msg: Record<string, unknown>) {
  try {
    window.chrome?.webview?.postMessage(msg);
  } catch {
    // running outside WebView2
  }
}

function getEdgeHitTest(x: number, y: number, w: number, h: number): { hit: number; cursor: string } {
  const m = 8;
  const L = x <= m;
  const R = x >= w - m;
  const T = y <= m;
  const B = y >= h - m;
  if (T && L) return { hit: 13, cursor: "nwse-resize" };
  if (T && R) return { hit: 14, cursor: "nesw-resize" };
  if (B && L) return { hit: 16, cursor: "nesw-resize" };
  if (B && R) return { hit: 17, cursor: "nwse-resize" };
  if (L) return { hit: 10, cursor: "ew-resize" };
  if (R) return { hit: 11, cursor: "ew-resize" };
  if (T) return { hit: 12, cursor: "ns-resize" };
  if (B) return { hit: 15, cursor: "ns-resize" };
  return { hit: 0, cursor: "" };
}

function extractReadableText(code: string): string {
  const matches = code.match(/"([^"\\]{3,160})"/g) || [];
  const lines: string[] = [];
  const seen = new Set<string>();
  for (const raw of matches) {
    const v = raw.slice(1, -1).replace(/\\n/g, " ").trim();
    if (
      v.startsWith("<") ||
      v.startsWith("http") ||
      /^(row|column|card|sunk|clear|grouped|stacked|donut|natural|primary|secondary|success|danger|warning|info|neutral|sm|md|lg|large-heavy|small-heavy)$/.test(
        v
      )
    )
      continue;
    if (!seen.has(v)) {
      seen.add(v);
      lines.push(v);
    }
  }
  return lines.join("\n");
}

function isPureWidgetCode(code: string): boolean {
  const t = (code || "").trim();
  return (
    /Liquid(Groove|FxRack|Piano|Drum|AudioDeck|Clock|Ambient|Focus|Calc|Checklist|Metric|Controls|Graph|DataAnalytics|Flashcards|StudyProgress|Brief|Forces|SystemMonitor|ColorStudio|Travel)Widget\s*\(/.test(
      t
    ) ||
    (t.includes("InteractiveCanvas(") &&
      !t.includes("OverviewCardBlock") &&
      !t.includes("Table(") &&
      !t.includes("LineChart(") &&
      !t.includes("BarChart(") &&
      !t.includes("Tabs("))
  );
}

export default function App() {
  const [solo, setSolo] = useState(false);
  const [title, setTitle] = useState("Island Widget");
  const [code, setCode] = useState<string>("");
  const [isStreaming, setIsStreaming] = useState(false);
  const [model, setModel] = useState("");
  const [stepText, setStepText] = useState("");
  const [themeId, setThemeId] = useState<WidgetThemeId>("crystal");
  const [collapsed, setCollapsed] = useState(false);
  const [pinned, setPinned] = useState(false);
  const [sizePreset, setSizePreset] = useState<SizePreset>("medium");
  const [showCode, setShowCode] = useState(false);
  const [showMorph, setShowMorph] = useState(false);
  const [morphPrompt, setMorphPrompt] = useState("");
  const [renameId, setRenameId] = useState("");
  const [revision, setRevision] = useState(0);
  const [showLibrary, setShowLibrary] = useState(false);
  const [savedItems, setSavedItems] = useState<SavedItem[]>([]);
  const [toast, setToast] = useState<string | null>(null);
  const [errMsg, setErrMsg] = useState<string | null>(null);
  const [edgeCursor, setEdgeCursor] = useState<string>("");
  const [ctxMenu, setCtxMenu] = useState<{ x: number; y: number } | null>(null);
  const [backdropUrl, setBackdropUrl] = useState<string>("");

  const [undoStack, setUndoStack] = useState<HistoryEntry[]>([]);
  const [redoStack, setRedoStack] = useState<HistoryEntry[]>([]);

  const shellCardRef = useRef<HTMLDivElement | null>(null);
  const morphInputRef = useRef<HTMLInputElement | null>(null);
  const lastCommittedRef = useRef<HistoryEntry | null>(null);

  const nudgeGlass = useCallback(() => {
    requestAnimationFrame(() => {
      const host = shellCardRef.current?.querySelector("[data-glass-host]");
      host?.dispatchEvent(new Event("glass-measure"));
    });
  }, []);

  const formStateRef = useRef<Record<string, unknown>>({});
  const renderIdRef = useRef<number>(0);
  const pendingEdit = useRef<{prior: HistoryEntry | null; candidate: HistoryEntry; rid: number} | null>(null);
  const lastValidationIdRef = useRef<number>(-1);
  const lastErrorsRef = useRef<string[]>([]);
  const isStreamingRef = useRef<boolean>(false);
  const contentMeasureRef = useRef<HTMLDivElement | null>(null);

  const activeTheme = WIDGET_THEMES[themeId] || WIDGET_THEMES.crystal;
  const compact = /Liquid(Focus|Checklist|Ambient)Widget\s*\(/.test(code) && (code.match(/\w+\s*\(/g)?.length ?? 0) <= 2 && !showCode && !errMsg && !isStreaming;
  const pureWidget = isPureWidgetCode(code) && !showCode && !errMsg;

  const cardOptics = useMemo(
    () => ({
      bendMode: "radial" as const,
      tintColor: activeTheme.cardTintColor,
      borderColor: activeTheme.cardBorderColor,
      borderAlpha: activeTheme.mode === "light" ? 0 : activeTheme.cardBorderAlpha,
      borderWidth: 0.8,
      outlineColor: "#000000",
      outlineAlpha: 0,
      outlineWidth: 0,
      frostMix: 0.65,
      frostEdge: 0.65,
      saturation: 1.05,
      refraction: 0.45,
      bendDepth: 0.45,
      bendCurve: 14,
      light: 0,
      dark: {
        tintColor: activeTheme.cardTintColor,
        tint: activeTheme.cardTint,
        borderColor: activeTheme.cardBorderColor,
        borderAlpha: activeTheme.cardBorderAlpha,
        outlineColor: "#000000",
        outlineAlpha: 0,
      },
    }),
    [activeTheme]
  );

  useEffect(() => {
    document.documentElement.classList.toggle("dark", activeTheme.mode === "dark");
    document.documentElement.style.colorScheme = activeTheme.mode;
  }, [activeTheme.mode]);

  const flashToast = useCallback((msg: string) => {
    setToast(msg);
    setTimeout(() => setToast((cur) => (cur === msg ? null : cur)), 2200);
  }, []);

  // Bridge sandboxed iframe events
  useEffect(() => {
    const onWinMsg = (e: MessageEvent) => {
      if (!e.data || typeof e.data !== "object") return;
      if (![...document.querySelectorAll("iframe.interactive-frame")].some(frame => (frame as HTMLIFrameElement).contentWindow === e.source)) return;
      if (e.data.type === "island_download") {
        if (typeof e.data.filename !== "string" || typeof e.data.data !== "string" ||
            !window.confirm("Save “"+e.data.filename.slice(0,100)+"” to Downloads?")) return;
        postToHost({
          type: "download_file",
          filename: e.data.filename,
          data: e.data.data,
          isBase64: Boolean(e.data.isBase64),
        });
        flashToast("Download requested");
      } else if (e.data.type === "island_bus_emit") {
        postToHost({
          type: "bus_emit",
          channel: e.data.channel || "default",
          payload: e.data.payload ?? null,
        });
      } else if (e.data.type === "island_drag") {
        postToHost({ type: "drag" });
      } else if (e.data.type === "island_contextmenu") {
        const x = Math.min(Number(e.data.x) || 20, window.innerWidth - 224);
        const y = Math.min(Number(e.data.y) || 20, window.innerHeight - 310);
        setCtxMenu({ x: Math.max(8, x), y: Math.max(8, y) });
      }
    };
    window.addEventListener("message", onWinMsg);
    return () => window.removeEventListener("message", onWinMsg);
  }, [flashToast]);

  useEffect(() => {
    const onMessage = (e: { data: unknown }) => {
      const data = (typeof e.data === "string" ? JSON.parse(e.data) : e.data) as IncomingPayload;
      if (!data || typeof data !== "object") return;
      if (data.type === "restore_state") {
        restoreSnapshot(data.state);
        formStateRef.current = data.state?.form as WidgetSnapshot ?? {};
        setRevision(n => n + 1);
      } else if (data.type === "rename") {
        if (data.title) setTitle(data.title);
      } else if (data.type === "render") {
        renderIdRef.current = data.renderId ?? 0;
        lastErrorsRef.current = [];
        const nextTitle = data.title || title;
        const nextTheme = data.theme ? normalizeThemeId(data.theme) : themeId;
        const nextStreaming = typeof data.isStreaming === "boolean" ? data.isStreaming : false;

        setStreaming(nextStreaming);
        if (!nextStreaming && typeof data.code === "string" && data.code.trim()) {
          const prior = pendingEdit.current?.prior ?? (lastCommittedRef.current ?
            { ...lastCommittedRef.current, state: readSnapshot() } : null);
          const candidate = { title: nextTitle, code: data.code, themeId: nextTheme };
          if (renderIdRef.current > 0) {
            // Hold a repair candidate outside history until the renderer accepts it.
            pendingEdit.current = {prior, candidate, rid:renderIdRef.current};
            if (prior?.state) restoreSnapshot(prior.state);
            setRevision(n => n + 1);
          } else {
            pendingEdit.current = null;
            if (prior && prior.code !== data.code) {
              setRevision(n => n + 1);
              setUndoStack(s => [...s.slice(-19), prior]);
              setRedoStack([]);
            }
            lastCommittedRef.current = candidate;
          }
        }

        if (data.title) setTitle(data.title);
        if (typeof data.code === "string") setCode(data.code);
        if (typeof data.isStreaming === "boolean") {
          setIsStreaming(data.isStreaming);
          isStreamingRef.current = data.isStreaming;
        }
        if (typeof data.model === "string") setModel(data.model);
        if (typeof data.stepText === "string") setStepText(data.stepText);
        if (data.theme) setThemeId(nextTheme);
        if (data.workspaceId || data.widgetId) setWidgetContext(data.workspaceId, data.widgetId);
        setCollapsed(false);
        setErrMsg(null);
      } else if (data.type === "workspace_context") {
        setWidgetContext(data.workspaceId, data.widgetId);
        if (data.workspaceState && typeof data.workspaceState === "object") {
          setWorkspaceStateSnapshot(data.workspaceState);
        }
      } else if (data.type === "pin_state" && typeof data.pinned === "boolean") {
        setPinned(data.pinned);
      } else if (data.type === "native_stats") {
        dispatchIncomingBus("system_stats", { kind: "native_stats", ...(data.payload as object) });
      } else if (data.type === "bus_event") {
        if (data.channel === "window_focus") {
          setSolo((data.payload as {active:boolean}).active);
          return;
        }
        dispatchIncomingBus(data.channel || "default", data.payload);
        const frames = document.querySelectorAll("iframe.interactive-frame");
        frames.forEach((f) => {
          try {
            (f as HTMLIFrameElement).contentWindow?.postMessage(
              { type: "island_bus_event", channel: data.channel, payload: data.payload },
              "*"
            );
          } catch {
            // ignore
          }
        });
      } else if (data.type === "backdrop" && typeof data.dataUrl === "string") {
        setBackdropUrl(data.dataUrl);
      } else if (data.type === "status") {
        if (typeof data.stepText === "string") setStepText(data.stepText);
        if (typeof data.model === "string") setModel(data.model);
      } else if (data.type === "theme" && data.theme) {
        setThemeId(normalizeThemeId(data.theme));
      } else if (data.type === "saved_list" && Array.isArray(data.items)) {
        setSavedItems(data.items);
      } else if (data.type === "open_library") {
        setShowLibrary(true);
        postToHost({ type: "list_saved" });
      } else if (data.type === "toast" && data.message) {
        flashToast(data.message);
      } else if (data.type === "clear") {
        setCode("");
        setIsStreaming(false);
        isStreamingRef.current = false;
        setStepText("");
        setErrMsg(null);
      } else if (data.type === "error") {
        setIsStreaming(false);
        isStreamingRef.current = false;
        setStepText("");
        setStreaming(false);
        const previous = pendingEdit.current?.prior ?? lastCommittedRef.current;
        pendingEdit.current = null;
        if (previous) {
          if (previous.state) {
            restoreSnapshot(previous.state);
            formStateRef.current = previous.state.form as WidgetSnapshot ?? {};
          }
          setRevision(n => n + 1);
          setCode(previous.code);
          setTitle(previous.title);
          setThemeId(previous.themeId);
          postToHost({ type: "local_edit", ...previous, theme: previous.themeId, state: readSnapshot() });
          flashToast(data.message || "Edit failed");
        } else setErrMsg(data.message || "Failed to generate OpenUI");
      }
    };

    window.chrome?.webview?.addEventListener("message", onMessage);

    return () => {
      window.chrome?.webview?.removeEventListener("message", onMessage);
    };
  }, [flashToast, themeId, title]);

  useEffect(() => { postToHost({ type: "ready" }); }, []);

  // Dynamic auto-sizing: widget tightly hugs its content
  useEffect(() => {
    const el = contentMeasureRef.current;
    if (!el || collapsed) return;
    let timer: ReturnType<typeof setTimeout> | null = null;
    const ro = new ResizeObserver(() => {
      if (timer) clearTimeout(timer);
      timer = setTimeout(() => {
        const rectH = el.getBoundingClientRect().height;
        const body = el.parentElement!;
        const style = getComputedStyle(body);
        const extra = body.offsetTop + parseFloat(style.paddingTop) + parseFloat(style.paddingBottom) + 2;
        const h = Math.ceil(Math.max(rectH, el.scrollHeight) + extra);
        postToHost({ type: "auto_size", height: h });
      }, 75);
    });
    ro.observe(el);
    return () => {
      if (timer) clearTimeout(timer);
      ro.disconnect();
    };
  }, [code, showCode, collapsed, pureWidget, compact, showMorph]);

  const handleErrors = useCallback((errors: any[]) => {
    const list = (errors || [])
      .filter((er) => er && er.severity !== "warning")
      .map((er) => er.message || er.code || String(er));
    lastErrorsRef.current = list;
  }, []);

  const handleParseResult = useCallback((result: any) => {
    if (isStreamingRef.current) return;
    const rid = renderIdRef.current;
    if (rid <= 0 || lastValidationIdRef.current === rid) return;

    const metaErrors: string[] = [];
    if (result?.meta?.errors && Array.isArray(result.meta.errors)) {
      for (const e of result.meta.errors) {
        if (e?.severity === "warning") continue;
        metaErrors.push(e?.message || e?.code || JSON.stringify(e));
      }
    }
    const merged = Array.from(new Set([...lastErrorsRef.current, ...metaErrors]));
    const hasRoot = Boolean(result?.root);
    lastValidationIdRef.current = rid;
    const attempt = pendingEdit.current;
    if (attempt?.rid === rid && hasRoot && !merged.length) {
      pendingEdit.current = null;
      const { prior, candidate } = attempt;
      if (prior && prior.code !== candidate.code) {
        setUndoStack(s => [...s.slice(-19), prior]);
        setRedoStack([]);
      }
      lastCommittedRef.current = candidate;
    }

    postToHost({ type: "validation", renderId: rid, hasRoot, errors: merged });
  }, []);

  const handleAction = useCallback((event: any) => {
    postToHost({
      type: "openui_action",
      event: {
        type: event?.type ?? "custom",
        humanFriendlyMessage: event?.humanFriendlyMessage ?? "",
        params: event?.params ?? {},
        formState: formStateRef.current,
      },
    });
  }, []);

  const handleStateUpdate = useCallback((state: Record<string, unknown>) => {
    formStateRef.current = state;
    if (!/password|secret|api[_ -]?key|token/i.test(code)) remember("form", state);
  }, [code]);

  const handleCopyContent = () => {
    const txt = showCode ? code : extractReadableText(code) || code;
    postToHost({ type: "copy_text", text: txt });
    flashToast("Copied ✓");
  };

  const handleSave = () => {
    if (!code.trim()) return;
    flushSnapshot();
    postToHost({
      type: "save_creation",
      title,
      code,
      size: sizePreset,
      model,
      theme: themeId,
      pinned,
      state: formStateRef.current,
    });

  };

  const handleExport = () => {
    if (!code.trim()) return;
    postToHost({ type: "export_file", title, code });
    flashToast("Exported ✓");
  };

  const handleDuplicate = () => {
    if (!code.trim()) return;
    postToHost({ type: "duplicate", title: `${title} Copy`, code, theme: themeId });
    flashToast("Duplicated ✓");
  };

  const handleRefresh = () => {
    if (!title.trim()) return;
    if (code.includes("LiquidBriefWidget(")) { setRevision(n => n+1); return; }
    postToHost({ type: "refresh_widget", title, code, theme: themeId });
    flashToast("Refreshing…");
  };

  const togglePin = () => {
    const next = !pinned;
    flushSnapshot();
    postToHost({ type: "pin", pinned: next });
  };

  const cycleSizePreset = () => {
    const idx = SIZE_PRESET_CYCLE.indexOf(sizePreset);
    const next = SIZE_PRESET_CYCLE[(idx + 1) % SIZE_PRESET_CYCLE.length];
    setSizePreset(next);
    const dims = SIZE_PRESET_DIMS[next];
    postToHost({ type: "resize_preset", preset: next, width: dims.w, height: dims.h });
    flashToast(`Size: ${dims.label}`);
  };

  const restoreEdit = (entry: HistoryEntry) => {
    restoreSnapshot(entry.state);
    formStateRef.current = entry.state?.form as WidgetSnapshot ?? {};
    setRevision(n => n + 1);
    postToHost({ type: "local_edit", title: entry.title, code: entry.code, theme: entry.themeId, state: entry.state });
  };

  const handleUndo = useCallback(() => {
    if (undoStack.length === 0) return;
    const prev = undoStack[undoStack.length - 1];
    const current: HistoryEntry = { title, code, themeId, state: readSnapshot() };
    restoreEdit(prev);
    setUndoStack((s) => s.slice(0, -1));
    setRedoStack((s) => [...s.slice(-19), current]);
    lastCommittedRef.current = prev;
    setTitle(prev.title);
    setCode(prev.code);
    setThemeId(prev.themeId);
    flashToast("Undid edit");
  }, [undoStack, title, code, themeId, flashToast]);

  const handleRedo = useCallback(() => {
    if (redoStack.length === 0) return;
    const next = redoStack[redoStack.length - 1];
    const current: HistoryEntry = { title, code, themeId, state: readSnapshot() };
    restoreEdit(next);
    setRedoStack((s) => s.slice(0, -1));
    setUndoStack((s) => [...s.slice(-19), current]);
    lastCommittedRef.current = next;
    setTitle(next.title);
    setCode(next.code);
    setThemeId(next.themeId);
    flashToast("Redid edit");
  }, [redoStack, title, code, themeId, flashToast]);

  const submitMorph = (e: React.FormEvent) => {
    e.preventDefault();
    const q = morphPrompt.trim();
    if (!q) return;
    postToHost({
      type: "edit_with_ai",
      instruction: q,
      currentTitle: title,
      currentCode: code,
      theme: themeId,
      formState: formStateRef.current,
    });
    setMorphPrompt("");
    setShowMorph(false);
    flashToast("Morphing widget…");
  };

  const toggleCollapse = () => {
    const next = !collapsed;
    setCollapsed(next);
    postToHost({ type: "collapse", collapsed: next });
  };

  // Keyboard shortcuts on the active widget
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        if (ctxMenu) setCtxMenu(null);
        else if (showMorph) setShowMorph(false);
        else if (showLibrary) setShowLibrary(false);
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "e") {
        e.preventDefault();
        setShowMorph((v) => {
          const next = !v;
          if (next) setTimeout(() => morphInputRef.current?.focus(), 40);
          return next;
        });
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "z" && !e.shiftKey) {
        if (document.activeElement?.tagName !== "INPUT" && document.activeElement?.tagName !== "TEXTAREA") {
          e.preventDefault();
          handleUndo();
        }
      } else if ((e.ctrlKey || e.metaKey) && (e.key.toLowerCase() === "y" || (e.shiftKey && e.key.toLowerCase() === "z"))) {
        if (document.activeElement?.tagName !== "INPUT" && document.activeElement?.tagName !== "TEXTAREA") {
          e.preventDefault();
          handleRedo();
        }
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "s") {
        e.preventDefault();
        if (e.shiftKey) {
          flushSnapshot();
          postToHost({ type: "library_command", action: "save_workspace" });
        } else handleSave();
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [ctxMenu, showMorph, showLibrary, handleUndo, handleRedo, pinned, model, sizePreset]);

  const handleShellMouseMove = (e: React.MouseEvent) => {
    const { cursor } = getEdgeHitTest(e.clientX, e.clientY, window.innerWidth, window.innerHeight);
    if (cursor !== edgeCursor) setEdgeCursor(cursor);
  };

  const handleShellMouseDown = (e: React.MouseEvent) => {
    postToHost({ type: "activate" });
    if (e.button !== 0) return;
    const { hit } = getEdgeHitTest(e.clientX, e.clientY, window.innerWidth, window.innerHeight);
    if (hit > 0) {
      e.preventDefault();
      postToHost({ type: "edge_resize", hitTest: hit });
      return;
    }
    const target = e.target as HTMLElement;
    if (
      target.closest(
        "button,input,select,textarea,a,canvas,[role='slider'],[role='switch'],[role='checkbox'],[role='radio'],[role='tab'],[role='menuitem'],.hover-glass-bar,.morph-bar,.ctx-glass-menu,.library-drawer"
      )
    ) {
      return;
    }
    e.preventDefault();
    postToHost({ type: "drag" });
  };

  const handleDragMouseDown = (e: React.MouseEvent) => {
    if (e.button !== 0) return;
    if ((e.target as HTMLElement).closest(".hover-glass-bar,button")) return;
    e.preventDefault();
    e.stopPropagation();
    postToHost({ type: "drag" });
  };

  const handleContextMenu = (e: React.MouseEvent) => {
    e.preventDefault();
    const x = Math.min(e.clientX, window.innerWidth - 224);
    const y = Math.min(e.clientY, window.innerHeight - 360);
    setCtxMenu({ x: Math.max(8, x), y: Math.max(8, y) });
  };

  return (
    <ThemeProvider
      mode={activeTheme.mode}
      darkTheme={activeTheme.mode === "dark" ? activeTheme.openUiTheme : undefined}
      lightTheme={activeTheme.mode === "light" ? activeTheme.openUiTheme : undefined}
    >
      <GlassStyles />
      <div className="widget-stage-root" ref={shellCardRef}>
        {backdropUrl && (
          <img
            src={backdropUrl}
            alt=""
            aria-hidden
            className="desktop-backdrop-img"
            onLoad={nudgeGlass}
          />
        )}

        <GlassCard
          role="group"
          aria-label={title}
          material="clear"
          live={false}
          tint={activeTheme.cardTint}
          blur={activeTheme.cardBlur}
          optics={cardOptics}
          className={`widget-shell ${compact && !collapsed ? "compact-isle" : ""} theme-${themeId} ${collapsed ? "is-collapsed" : ""} ${pinned ? "is-pinned" : ""} rounded-[28px]`}
          style={{
            color: activeTheme.textColor,
            cursor: edgeCursor || undefined,
          }}
          onMouseMove={handleShellMouseMove}
          onMouseDown={handleShellMouseDown}
          onContextMenu={handleContextMenu}
        >
          {/* Contextual Drag Header — hidden cleanly when idle on compact widgets, revealed on hover/focus */}
          <div
            className={`widget-top-bar ${collapsed ? "collapsed-bar" : ""}`}
            onMouseDown={handleDragMouseDown}
            onDoubleClick={toggleCollapse}
          >
            <div className="handle-left">
              <span className="drag-pill" />
              {isStreaming && <span className="stream-dot" />}
              <span className="handle-title">{title}</span>
              {isStreaming && stepText && <span className="stream-pill">{stepText}</span>}
            </div>

            <div className={`hover-glass-bar ${collapsed || showMorph ? "pinned-vis" : ""}`}>
              <button
                className={`bar-icon-btn ${showMorph ? "is-active" : ""}`}
                title="Edit with AI (Ctrl+E)"
                aria-label="Edit with AI"
                onClick={() => {
                  setShowMorph((v) => {
                    const next = !v;
                    if (next) setTimeout(() => morphInputRef.current?.focus(), 40);
                    return next;
                  });
                }}
              >
                <Sparkles className="size-3.5" />
              </button>
              {!collapsed && <>
                <button className={`bar-icon-btn ${solo?"is-active":""}`} aria-label={solo?"Restore other widgets":"Focus this widget"}
                  title={solo?"Restore other widgets":"Focus this widget"} aria-pressed={solo} onClick={()=>postToHost({type:"solo"})}>
                  <Focus size={15}/>
                </button>
                <button className="bar-icon-btn" title="More actions" aria-label="More actions"
                  onClick={()=>setCtxMenu({x: Math.max(4,window.innerWidth-230), y:Math.min(42,Math.max(6,window.innerHeight-430))})}>
                  <Ellipsis size={17}/>
                </button>
              </>}
              <button
                className="bar-icon-btn"
                title={collapsed ? "Expand" : "Collapse"}
                aria-label={collapsed ? "Expand" : "Collapse"}
                onClick={toggleCollapse}
              >
                {collapsed ? <Maximize2 className="size-3.5" /> : <Minimize2 className="size-3.5" />}
              </button>
              <button className="bar-icon-btn danger" title="Close" aria-label="Close" onClick={() => postToHost({ type: "close" })}>
                <X className="size-3.5" />
              </button>
            </div>
          </div>

          {/* Inline Morph-with-AI Prompt Bar */}
          {showMorph && !collapsed && (
            <form className="morph-bar" onSubmit={submitMorph}>
              <Sparkles className="size-3.5 text-sky-400 shrink-0" />
              <input
                ref={morphInputRef}
                className="morph-input"
                placeholder="Edit with AI… e.g. 'compare with ETH', 'make it smaller', 'switch to donut'"
                value={morphPrompt}
                onChange={(e) => setMorphPrompt(e.target.value)}
              />
              <button type="submit" className="morph-send" aria-label="Apply AI edit">
                <Send className="size-3" /> Apply
              </button>
            </form>
          )}

          {/* Single Unified Content Surface */}
          {!collapsed && (
            <div className={`widget-body ${pureWidget ? "pure-widget" : ""}`}>
              <div ref={contentMeasureRef}>
                {errMsg ? (
                  <div className="err-banner">{errMsg}</div>
                ) : showCode ? (
                  <pre className="code-view">{code || "// Waiting for OpenUI Lang..."}</pre>
                ) : !code.trim() ? (
                  <div className="loading-box">
                    <div className="loading-head">
                      <span className="stream-dot" />
                      <div className="loading-label">
                        {stepText || (isStreaming ? "Shaping liquid glass…" : "Ready")}
                      </div>
                    </div>
                    <div className="skeleton" style={{ width: "44%", height: 20 }} />
                    <div className="grid grid-cols-2 gap-3">
                      <div className="skeleton" style={{ height: 64 }} />
                      <div className="skeleton" style={{ height: 64 }} />
                    </div>
                    <div className="skeleton" style={{ height: 108 }} />
                  </div>
                ) : (
                  <Renderer
                    key={revision + (isStreaming ? "-partial" : "-final")}
                    initialState={formStateRef.current}
                    response={code}
                    library={islandOpenUiLibrary}
                    isStreaming={isStreaming}
                    onAction={handleAction}
                    onStateUpdate={handleStateUpdate}
                    onError={handleErrors}
                    onParseResult={handleParseResult}
                  />
                )}
              </div>
            </div>
          )}

          {/* Liquid Glass Right-Click Context Menu */}
          {ctxMenu && (
            <div
              className="ctx-backdrop"
              onClick={() => setCtxMenu(null)}
              onContextMenu={(e) => {
                e.preventDefault();
                setCtxMenu(null);
              }}
            >
              <GlassCard
                material="clear"
                tint={0.82}
                blur={4}
                optics={{
                  tintColor: "#000000",
                  borderColor: "#ffffff",
                  borderAlpha: 0.16,
                  outlineAlpha: 0,
                  dark: { tintColor: "#000000", tint: 0.82, borderColor: "#ffffff", borderAlpha: 0.16, outlineAlpha: 0 },
                }}
                className="ctx-glass-menu rounded-[20px] p-1.5"
                style={{ position: "fixed", left: ctxMenu.x, top: ctxMenu.y, width: 218, maxWidth: "calc(100vw - 12px)", maxHeight: window.innerHeight - ctxMenu.y - 8 }}
                onClick={(e) => e.stopPropagation()}
              >
                <button
                  className="ctx-item"
                  onClick={() => {
                    setShowMorph(true);
                    setCtxMenu(null);
                    setTimeout(() => morphInputRef.current?.focus(), 40);
                  }}
                >
                  <span className="flex items-center gap-2"><Sparkles className="size-3.5 text-sky-400" /> Edit with AI</span>
                  <span className="opacity-50 text-[10px]">Ctrl+E</span>
                </button>
                {undoStack.length>0 && <button className="ctx-item" onClick={()=>{handleUndo();setCtxMenu(null)}}><Undo2 size={14}/>Undo</button>}
                {redoStack.length>0 && <button className="ctx-item" onClick={()=>{handleRedo();setCtxMenu(null)}}><Redo2 size={14}/>Redo</button>}
                <button className="ctx-item" onClick={() => { handleCopyContent(); setCtxMenu(null); }}>
                  <span className="flex items-center gap-2"><Copy className="size-3.5 opacity-80" /> Copy Content</span>
                </button>
                <button className="ctx-item" title={pinned ? "Remove from desktop and stop restoring on startup" : "Save and restore on startup. Hidden while using apps. Win+D shows the desktop."} onClick={() => { togglePin(); setCtxMenu(null); }}>
                  <span className="flex items-center gap-2"><Pin className="size-3.5 opacity-80" /> {pinned ? "Float above apps" : "Pin to desktop"}</span>
                </button>
                <button className="ctx-item" onClick={() => { cycleSizePreset(); setCtxMenu(null); }}>
                  <span className="flex items-center gap-2"><Scaling className="size-3.5 opacity-80" /> Size: {SIZE_PRESET_DIMS[sizePreset].label}</span>
                </button>
                <button className="ctx-item" onClick={() => { handleDuplicate(); setCtxMenu(null); }}>
                  <span className="flex items-center gap-2"><CopyPlus className="size-3.5 opacity-80" /> Duplicate</span>
                </button>
                <button className="ctx-item" onClick={() => { handleRefresh(); setCtxMenu(null); }}>
                  <span className="flex items-center gap-2"><RefreshCw className="size-3.5 opacity-80" /> Refresh</span>
                </button>
                <button className="ctx-item" onClick={() => { handleSave(); setCtxMenu(null); }}>
                  <span className="flex items-center gap-2"><Star className="size-3.5 opacity-80" /> Save Widget</span>
                </button>
                <button className="ctx-item" onClick={() => {
                  flushSnapshot();
                  postToHost({ type: "library_command", action: "save_workspace" });
                  setCtxMenu(null);
                }}>
                  <span className="flex items-center gap-2"><Layers className="size-3.5" /> Save workspace</span>
                </button>
                <button className="ctx-item" onClick={() => { handleExport(); setCtxMenu(null); }}>
                  <span className="flex items-center gap-2"><Download className="size-3.5 opacity-80" /> Export File</span>
                </button>
                <button
                  className="ctx-item"
                  onClick={() => {
                    setShowLibrary(true);
                    postToHost({ type: "list_saved" });
                    setCtxMenu(null);
                  }}
                >
                  <span className="flex items-center gap-2"><Layers className="size-3.5 opacity-80" /> Saved ({savedItems.length})</span>
                </button>
                <button className="ctx-item" onClick={() => { setShowCode((v) => !v); setCtxMenu(null); }}>
                  <span className="flex items-center gap-2"><Code2 className="size-3.5 opacity-80" /> {showCode ? "Visual View" : "Inspect OpenUI"}</span>
                </button>
                <button className="ctx-item" onClick={() => { toggleCollapse(); setCtxMenu(null); }}>
                  <span className="flex items-center gap-2">
                    {collapsed ? <Maximize2 className="size-3.5 opacity-80" /> : <Minimize2 className="size-3.5 opacity-80" />}
                    {collapsed ? "Expand" : "Collapse"}
                  </span>
                </button>

                <div className="ctx-sep" />
                <div className="px-2.5 py-0.5 text-[10px] font-medium opacity-60">Glass Finish</div>
                <div className="ctx-themes">
                  {Object.values(WIDGET_THEMES).map((t) => (
                    <button
                      key={t.id}
                      className={`theme-swatch ${themeId === t.id ? "active" : ""}`}
                      style={{ background: t.swatch }}
                      aria-label={t.name}
                      onClick={() => {
                        setThemeId(t.id);
                        flashToast(t.name);
                        setCtxMenu(null);
                      }}
                    />
                  ))}
                </div>
                <div className="ctx-sep" />
                <button className="ctx-item" onClick={() => { postToHost({ type: "hide" }); setCtxMenu(null); }}>
                  <span className="flex items-center gap-2"><EyeOff className="size-3.5 opacity-80" /> Hide Widget</span>
                </button>
                <button className="ctx-item danger" onClick={() => { postToHost({ type: "close" }); setCtxMenu(null); }}>
                  <span className="flex items-center gap-2"><X className="size-3.5 opacity-80" /> Close Widget</span>
                </button>
              </GlassCard>
            </div>
          )}

          {/* Saved Widgets Drawer */}
          {showLibrary && (
            <div className="library-backdrop" onClick={() => setShowLibrary(false)}>
              <GlassCard
                material="clear"
                tint={0.86}
                blur={4}
                optics={{
                  tintColor: "#000000",
                  borderColor: "#ffffff",
                  borderAlpha: 0.16,
                  outlineAlpha: 0,
                  dark: { tintColor: "#000000", tint: 0.86, borderColor: "#ffffff", borderAlpha: 0.16, outlineAlpha: 0 },
                }}
                className="library-drawer rounded-l-[28px] rounded-r-none"
                onClick={(e) => e.stopPropagation()}
              >
                <div className="library-head">
                  <span className="text-[13px] font-semibold flex items-center gap-1.5">
                    <Star className="size-3.5" /> Saved Widgets
                  </span>
                  <button className="library-action" onClick={() => postToHost({ type: "library_command", action: "import" })}>Import</button>
                  <GlassButton size="sm" material="clear" onClick={() => setShowLibrary(false)}>
                    <X className="size-3.5" />
                  </GlassButton>
                </div>
                <div className="library-list">
                  {savedItems.length === 0 ? (
                    <div className="p-5 text-center opacity-70 text-[12px]">
                      Right-click any widget → <b>Save Widget</b> to keep it here.
                    </div>
                  ) : (
                    savedItems.map((it) => (
                      <div key={it.id} className="library-item">
                        {renameId === it.id ? (
                          <form onSubmit={event => {
                            event.preventDefault();
                            const name = new FormData(event.currentTarget).get("name");
                            postToHost({ type: "library_command", action: "rename", id: it.id, name });
                            setRenameId("");
                          }}>
                            <input aria-label="Item name" autoFocus required maxLength={80} name="name" defaultValue={it.title}/>
                            <button className="library-action">Save</button>
                          </form>
                        ) : (
                          <button className="library-open" onClick={() => {
                            postToHost({ type: "library_command", action: "open", id: it.id });
                            setShowLibrary(false);
                          }}>
                            <LibraryPreview item={it}/>
                            <strong>{it.title}{it.count > 1 ? " · "+it.count+" widgets" : ""}</strong>
                            <small>{it.pinned ? "Desktop · " : ""}{it.model || "OpenUI"} · {it.savedAt}</small>
                          </button>
                        )}
                        <div className="flex gap-1.5 mt-2">
                          <button className="library-action" onClick={() => setRenameId(it.id)}>Rename</button>
                          <button className="library-action" onClick={() => postToHost({ type: "library_command", action: "export", id: it.id })}>Export</button>
                          <button className="library-action" aria-label={"Delete " + it.title} onClick={() => { if (window.confirm("Delete “"+it.title+"” from your library?")) postToHost({ type: "delete_saved", id: it.id }); }}><Trash2 size={14}/></button>
                        </div>
                      </div>
                    ))
                  )}
                </div>
              </GlassCard>
            </div>
          )}

          {toast && <div className="glass-toast">{toast}</div>}
        </GlassCard>
      </div>
    </ThemeProvider>
  );
}
