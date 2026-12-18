import { useLayoutEffect, useState } from "react";
import { postNativeBridge } from "./widgetBus";

export type WidgetSnapshot = Record<string, unknown>;
let snapshot: WidgetSnapshot = {};
let streaming = false;
let pending: WidgetSnapshot = {};
let flushTimer: number | undefined;

export function restoreSnapshot(data: WidgetSnapshot = {}) {
  window.clearTimeout(flushTimer);
  pending = {};
  flushTimer = undefined;
  snapshot = { ...data };
}

export function readSnapshot() {
  return { ...snapshot };
}

export function setStreaming(value: boolean) {
  streaming = value;
}

export function flushSnapshot() {
  window.clearTimeout(flushTimer);
  flushTimer = undefined;
  if (Object.keys(pending).length) postNativeBridge({ type: "widget_state", state: pending });
  pending = {};
}

export function remember(key: string, value: unknown) {
  if (streaming || Object.is(snapshot[key], value)) return;
  snapshot[key] = value;
  pending[key] = value;
  // Coalesce rapid slider changes. A save or pin flushes synchronously.
  flushTimer ??= window.setTimeout(flushSnapshot, 50);
}

export function useWidgetState<T>(key: string, initial: T | (() => T), identity?: string) {
  const [fallback] = useState<T>(initial);
  const [signature] = useState(() => {
    const text = identity ?? JSON.stringify(fallback) ?? "";
    let hash = 5381;
    for (let i = 0; i < text.length; i++) hash = (hash * 33 ^ text.charCodeAt(i)) >>> 0;
    return hash;
  });
  const origin = key + ":initial";
  const [value, setValue] = useState<T>(() => {
    if (origin in snapshot && snapshot[origin] !== signature) return fallback;
    const stored = snapshot[key];
    if (stored == null || typeof stored !== typeof fallback || Array.isArray(stored) !== Array.isArray(fallback))
      return fallback;
    return stored as T;
  });
  useLayoutEffect(() => { remember(origin, signature); remember(key, value); }, [key, origin, signature, value]);
  return [value, setValue] as const;
}
