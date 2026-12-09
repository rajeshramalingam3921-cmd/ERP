"use client";
import { createContext, useCallback, useContext, useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { api, refreshSession, setAccessToken, setSessionLostHandler } from "./api";
import type { Me } from "./types";

type AuthState = {
  me: Me | null;
  ready: boolean;
  login: (email: string, password: string) => Promise<void>;
  logout: () => Promise<void>;
  /** Clears local sign-in state after the server has already ended this session (e.g. password changed). */
  signedOut: (reason?: "password" | "session") => void;
  reload: () => Promise<void>;
};

export const SIGNED_OUT_KEY = "rajex.signedOutReason";

const Ctx = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [me, setMe] = useState<Me | null>(null);
  const [ready, setReady] = useState(false);
  const router = useRouter();

  const reload = useCallback(async () => setMe(await api<Me>("/api/v1/auth/me")), []);

  useEffect(() => {
    setSessionLostHandler(() => { setMe(null); setAccessToken(null); router.replace("/login"); });
    (async () => {
      try { if (await refreshSession()) await reload(); } catch { setMe(null); } finally { setReady(true); }
    })();
  }, [reload, router]);

  const login = useCallback(async (email: string, password: string) => {
    const r = await api<{ accessToken: string }>("/api/v1/auth/login", { method: "POST", body: { email, password } });
    setAccessToken(r.accessToken);
    await reload();
  }, [reload]);

  const logout = useCallback(async () => {
    try { await api("/api/v1/auth/logout", { method: "POST", body: {} }); } finally {
      setAccessToken(null); setMe(null); router.replace("/login");
    }
  }, [router]);

  const signedOut = useCallback((reason?: "password" | "session") => {
    // Kept for the sign-in page, which shows why the user was signed out. Not in the URL: a page's own "not signed in"
    // redirect can run first and would drop it.
    if (reason) sessionStorage.setItem(SIGNED_OUT_KEY, reason);
    setAccessToken(null); setMe(null); router.replace("/login");
  }, [router]);

  return <Ctx.Provider value={{ me, ready, login, logout, signedOut, reload }}>{children}</Ctx.Provider>;
}

export function useAuth() {
  const c = useContext(Ctx);
  if (!c) throw new Error("useAuth outside AuthProvider");
  return c;
}
