// Typed Inter-Widget & Workspace Synchronization Bus
// Supports workspace isolation, event deduplication, shared state store, and clean teardown.

export type BusEventKind =
  | "note"
  | "beat"
  | "pattern"
  | "toggle_play"
  | "fx_patch"
  | "fx_state"
  | "study_tasks"
  | "study_session"
  | "study_quiz"
  | "study_progress"
  | "workspace_state"
  | "custom";

export interface TypedBusPayload {
  kind: BusEventKind | string;
  eventId?: string;
  sourceWidgetId?: string;
  workspaceId?: string;
  ts?: number;
  [key: string]: unknown;
}

type BusListener = (channel: string, payload: TypedBusPayload) => void;
type StateListener = (state: Record<string, unknown>) => void;

const listeners = new Set<BusListener>();
const stateListeners = new Set<StateListener>();
const recentEventIds = new Set<string>();
const RECENT_CAP = 128;

let currentWorkspaceId = "default";
let currentWidgetId = `w-${Math.random().toString(36).slice(2, 8)}`;
let sharedWorkspaceState: Record<string, unknown> = {};
let eventSeq = 0;
const studySnapshots = new Map<string, { channel: string; payload: TypedBusPayload }>();

export function setWidgetContext(workspaceId?: string, widgetId?: string) {
  if (workspaceId?.trim() && workspaceId !== currentWorkspaceId) {
    currentWorkspaceId = workspaceId.trim();
    recentEventIds.clear();
    studySnapshots.clear();
    sharedWorkspaceState = {};
  }
  if (widgetId && widgetId.trim()) currentWidgetId = widgetId.trim();
}

export function getWidgetContext() {
  return { workspaceId: currentWorkspaceId, widgetId: currentWidgetId };
}

export function getWorkspaceState(): Record<string, unknown> {
  return sharedWorkspaceState;
}

export function setWorkspaceStateSnapshot(next: Record<string, unknown>) {
  sharedWorkspaceState = { ...next };
  stateListeners.forEach((fn) => {
    try {
      fn(sharedWorkspaceState);
    } catch {
      // ignore
    }
  });
}

export function patchWorkspaceState(patch: Record<string, unknown>, channel = "workspace") {
  sharedWorkspaceState = { ...sharedWorkspaceState, ...patch };
  stateListeners.forEach((fn) => {
    try {
      fn(sharedWorkspaceState);
    } catch {
      // ignore
    }
  });
  emitWidgetBus(channel, {
    kind: "workspace_state",
    patch,
    state: sharedWorkspaceState,
  });
}

export function subscribeWorkspaceState(fn: StateListener): () => void {
  stateListeners.add(fn);
  try {
    fn(sharedWorkspaceState);
  } catch {
    // ignore
  }
  return () => stateListeners.delete(fn);
}

export function emitWidgetBus(channel: string, payload: TypedBusPayload | Record<string, unknown>) {
  const obj: TypedBusPayload =
    payload && typeof payload === "object" ? { ...(payload as TypedBusPayload), kind: String((payload as any).kind || "custom") } : { kind: "custom", value: payload };

  if (["study_tasks", "study_quiz", "study_session"].includes(obj.kind)) {
    studySnapshots.set(obj.kind, { channel, payload: { ...obj } });
  }
  if (!obj.eventId) {
    obj.eventId = `${currentWidgetId}-${++eventSeq}-${Date.now()}`;
  }
  if (!obj.sourceWidgetId) obj.sourceWidgetId = currentWidgetId;
  if (!obj.workspaceId) obj.workspaceId = currentWorkspaceId;
  if (!obj.ts) obj.ts = Date.now();

  try {
    window.chrome?.webview?.postMessage({
      type: "bus_emit",
      channel: String(channel || "default"),
      workspaceId: obj.workspaceId,
      widgetId: obj.sourceWidgetId,
      payload: obj,
    });
  } catch {
    // outside WebView2
  }
}

export function dispatchIncomingBus(channel: string, payload: unknown) {
  const obj: TypedBusPayload =
    payload && typeof payload === "object" ? (payload as TypedBusPayload) : { kind: "custom", value: payload };

  if (obj.workspaceId && obj.workspaceId !== currentWorkspaceId) return;
  if (obj.kind === "request_study_snapshot") {
    for (const saved of studySnapshots.values()) emitWidgetBus(saved.channel, saved.payload);
    return;
  }

  // Deduplicate identical event IDs
  if (obj.eventId) {
    if (recentEventIds.has(obj.eventId)) return;
    recentEventIds.add(obj.eventId);
    if (recentEventIds.size > RECENT_CAP) {
      const first = recentEventIds.values().next().value;
      if (first) recentEventIds.delete(first);
    }
  }

  if (obj.kind === "workspace_state" && obj.patch && typeof obj.patch === "object") {
    sharedWorkspaceState = { ...sharedWorkspaceState, ...(obj.patch as Record<string, unknown>) };
    stateListeners.forEach((fn) => {
      try {
        fn(sharedWorkspaceState);
      } catch {
        // ignore
      }
    });
  }

  listeners.forEach((fn) => {
    try {
      fn(channel, obj);
    } catch {
      // ignore listener errors
    }
  });
}

export function subscribeWidgetBus(fn: BusListener): () => void {
  listeners.add(fn);
  return () => listeners.delete(fn);
}

export function downloadToWindows(filename: string, data: string, isBase64 = true) {
  try {
    if (!window.chrome?.webview) throw new Error("No native bridge");
    window.chrome.webview.postMessage({
      type: "download_file",
      filename,
      data,
      isBase64,
    });
  } catch {
    // fallback browser download
    try {
      const a = document.createElement("a");
      a.href = isBase64 ? `data:application/octet-stream;base64,${data}` : `data:text/plain;charset=utf-8,${encodeURIComponent(data)}`;
      a.download = filename;
      a.click();
    } catch {
      // ignore
    }
  }
}

export function postNativeBridge(msg: Record<string, unknown>) {
  try {
    window.chrome?.webview?.postMessage(msg);
  } catch {
    // outside WebView2
  }
}
