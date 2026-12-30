// API client. The access token lives only in memory (never localStorage); the refresh token is an
// httpOnly cookie the browser sends to /api/v1/auth only. On a 401 the client refreshes once and retries.
// Every request says which language the screen is in; the server writes its errors and explanations in it.
import { requestLanguage, say } from "./language";

export type Problem = { title?: string; status?: number; code?: string; errors?: Record<string, string[]>; correlationId?: string };

export class ApiError extends Error {
  constructor(public status: number, public problem: Problem) {
    super(ApiError.describe(problem, status));
  }
  static describe(p: Problem, status: number): string {
    if (p.errors) {
      const first = Object.entries(p.errors).flatMap(([path, v]) => {
        const k = path.replace(/^\$\.?/, ""); // "$.lines[0].itemId" is the place in the request
        return v.map((m) => (k && !m.includes(k) ? `${k}: ${m}` : m));
      });
      if (first.length) return first.slice(0, 3).join(" ");
    }
    if (status === 429) return say("Too many requests. Please wait a moment and try again.");
    // The API always gives a title: this answer is from a server in front of it, which could not reach it.
    if (status >= 500 && !p.title) return say("The server is busy or restarting. Please try again in a moment.");
    const text = p.title ?? say("Request failed ({status}).", { status });
    // Server faults carry the correlation id so a support report can be matched to the log line.
    return status >= 500 && p.correlationId ? say("{text} Reference: {id}.", { text, id: p.correlationId }) : text;
  }
}

/** An answer that says nothing about the request itself: too many at the moment, or the server is restarting. */
const isBusy = (status: number) => status >= 500 || status === 429 || status === 408;
const pause = (ms: number) => new Promise((done) => setTimeout(done, ms));

/** "ended": the server says that this sign-in is over. "busy": it could not be asked, so the sign-in may well be good. */
export type Renewal = "renewed" | "ended" | "busy";
let accessToken: string | null = null;
let refreshing: Promise<Renewal> | null = null;
let onSessionLost: (() => void) | null = null;

export function setAccessToken(t: string | null) { accessToken = t; }
export function setSessionLostHandler(fn: () => void) { onSessionLost = fn; }

async function renew(): Promise<Renewal> {
  try {
    const r = await fetch("/api/v1/auth/refresh", { method: "POST", headers: { "content-type": "application/json" }, body: "{}", credentials: "same-origin" });
    if (isBusy(r.status)) return "busy";
    accessToken = r.ok ? (await r.json()).accessToken : null;
    return r.ok ? "renewed" : "ended";
  } catch { return "busy"; }
}

/** Gets a new access token with the refresh cookie. A server that is busy is asked again after 1, 2 and 4 seconds. */
export async function refreshSession(): Promise<Renewal> {
  refreshing ??= (async () => {
    try {
      let answer = await renew();
      for (let wait = 1000; answer === "busy" && wait <= 4000; wait *= 2) { await pause(wait); answer = await renew(); }
      return answer;
    } finally { setTimeout(() => (refreshing = null), 0); }
  })();
  return refreshing;
}

/** Signs in again with the refresh cookie when a page is opened: `load` reads who that is. Only the server's own word ends a sign-in. */
export async function resumeSession(load: () => Promise<void>): Promise<Renewal> {
  const answer = await refreshSession();
  if (answer !== "renewed") return answer;
  try { await load(); return answer; } catch (e) { return e instanceof ApiError && !isBusy(e.status) ? "ended" : "busy"; }
}

type Opts = { method?: string; body?: unknown; headers?: Record<string, string>; raw?: boolean };

export async function api<T = unknown>(path: string, opts: Opts = {}, retry = true): Promise<T> {
  const headers: Record<string, string> = { "accept-language": requestLanguage(), ...(opts.headers ?? {}) };
  // FormData (file uploads) is sent as-is so the browser sets the multipart boundary; everything else is JSON.
  const form = typeof FormData !== "undefined" && opts.body instanceof FormData;
  if (opts.body !== undefined && !form) headers["content-type"] = "application/json";
  if (accessToken) headers.authorization = `Bearer ${accessToken}`;
  const res = await fetch(path, {
    method: opts.method ?? "GET", headers, credentials: "same-origin",
    body: opts.body === undefined ? undefined : form ? (opts.body as FormData) : JSON.stringify(opts.body),
  });
  if (res.status === 401 && retry && !path.startsWith("/api/v1/auth/login")) {
    const answer = await refreshSession();
    if (answer === "renewed") return api<T>(path, opts, false);
    if (answer === "busy") throw new ApiError(503, {});
    onSessionLost?.();
  }
  if (!res.ok) {
    let p: Problem = {};
    try { p = await res.json(); } catch { /* non-JSON */ }
    throw new ApiError(res.status, p);
  }
  if (opts.raw) return res as unknown as T;
  if (res.status === 204) return undefined as T;
  return res.json() as Promise<T>;
}

/** Downloads a file (e.g. CSV export) using the authenticated client. */
export async function download(path: string, fallbackName: string) {
  const res = await api<Response>(path, { raw: true });
  const blob = await res.blob();
  const cd = res.headers.get("content-disposition") ?? "";
  const name = /filename\*?=(?:UTF-8'')?"?([^";]+)/i.exec(cd)?.[1] ?? fallbackName;
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url; a.download = decodeURIComponent(name); a.click();
  URL.revokeObjectURL(url);
}

export function qs(params: Record<string, string | number | boolean | null | undefined>) {
  const s = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== "") s.set(k, String(v));
  const str = s.toString();
  return str ? `?${str}` : "";
}

export function newIdempotencyKey() {
  return typeof crypto !== "undefined" && "randomUUID" in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`;
}
