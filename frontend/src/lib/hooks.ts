"use client";
import { useCallback, useEffect, useRef, useState } from "react";
import { api, ApiError } from "./api";
import { useI18n } from "./i18n";

/**
 * Fetches `path` (skips when null). Ignores stale responses when the path changes quickly.
 * `written`: the answer holds lines the server wrote (reasons, explanations, notifications), so it is loaded again when the reader
 * changes the language. Not for data a form is filled from: that would undo what the user has typed.
 */
export function useApi<T>(path: string | null, { written = false } = {}) {
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(!!path);
  const seq = useRef(0);

  const load = useCallback(async (target: string | null) => {
    if (!target) { setLoading(false); return; }
    const id = ++seq.current;
    setLoading(true); setError(null);
    try {
      const d = await api<T>(target);
      if (id === seq.current) setData(d);
    } catch (e) {
      if (id === seq.current) setError(e instanceof ApiError ? e.message : "Could not reach the server.");
    } finally {
      if (id === seq.current) setLoading(false);
    }
  }, []);

  const current = useRef(path);
  const { reader } = useI18n();
  const language = written ? reader : null;
  useEffect(() => { current.current = path; void load(path); }, [path, load, language]);
  // Reloads what is on screen now: an action that was started before the user changed a tab or filter ends with this call too.
  const reload = useCallback(() => load(current.current), [load]);
  return { data, error, loading, reload, setData };
}

/** Loads again when the reader comes back to this window or tab, and at each of the `events`: for a list that other people change too. */
export function useReloadOnReturn(reload: () => unknown, ...events: string[]) {
  const names = events.join(" ");
  useEffect(() => {
    let last = 0;
    // Coming back to a tab is reported twice, as "focus" and as "visibilitychange"; one answer is enough.
    const back = () => { if (document.visibilityState === "visible" && Date.now() - last > 1000) { last = Date.now(); void reload(); } };
    const news = () => void reload();
    window.addEventListener("focus", back);
    document.addEventListener("visibilitychange", back);
    const list = names.split(" ").filter(Boolean);
    for (const n of list) window.addEventListener(n, news);
    return () => {
      window.removeEventListener("focus", back);
      document.removeEventListener("visibilitychange", back);
      for (const n of list) window.removeEventListener(n, news);
    };
  }, [reload, names]);
}

type Tell = (error: string | null) => void;
/** The dialogs that are open, the one on top last. */
const dialogs: Tell[] = [];
/** An open dialog covers the page behind it: while it is open, `tell` gets what goes wrong as well. Returns the way out. */
export function listenOnTop(tell: Tell) {
  dialogs.push(tell);
  return () => { dialogs.splice(dialogs.indexOf(tell), 1); };
}

/** Runs a mutation, tracking busy/error state. Prevents double submission while busy. The success message can depend on the answer. */
export function useAction() {
  const [busy, setBusy] = useState(false);
  const [error, setPageError] = useState<string | null>(null);
  const setError = useCallback((e: string | null) => { setPageError(e); dialogs.at(-1)?.(e); }, []);
  const [notice, setNotice] = useState<string | null>(null);
  const running = useRef(false);
  const run = useCallback(async <T,>(fn: () => Promise<T>, successMessage?: string | ((result: T) => string)): Promise<T | undefined> => {
    if (running.current) return undefined;
    running.current = true; setBusy(true); setError(null); setNotice(null);
    try {
      const res = await fn();
      if (successMessage) setNotice(typeof successMessage === "string" ? successMessage : successMessage(res));
      return res;
    }
    catch (e) { setError(e instanceof ApiError ? e.message : "Could not reach the server."); return undefined; }
    finally { running.current = false; setBusy(false); }
  }, [setError]);
  return { busy, error, setError, notice, setNotice, run };
}
