"use client";
import { createContext, useCallback, useContext, useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { Loading } from "@/components/ui";
import { api, resumeSession, setAccessToken, setSessionLostHandler } from "./api";
import type { Me } from "./types";

/** A sign-in whose password was right but which needs a second step (two-factor code, or setup required by a company). */
export type SignInChallenge = { challengeToken: string; challengeExpiresAt: string; enrolmentRequired: boolean };

type AuthState = {
  me: Me | null;
  ready: boolean;
  /** Signs in; returns the two-factor challenge when the account needs a second step (no tokens yet). */
  login: (email: string, password: string) => Promise<SignInChallenge | null>;
  /** Completes a sign-in with the access token from the second step. */
  finishLogin: (accessToken: string) => Promise<void>;
  logout: () => Promise<void>;
  /** Clears local sign-in state after the server has already ended this session (e.g. password changed). */
  signedOut: (reason?: "password" | "session") => void;
  reload: () => Promise<void>;
};

export const SIGNED_OUT_KEY = "rajex.signedOutReason";
const SESSION_HINT_KEY = "vornlo.hasSession";
const PUBLIC_PATHS = new Set(["/", "/login", "/forgot-password", "/reset-password"]);

const setSessionHint = (active: boolean) => {
  try {
    if (active) localStorage.setItem(SESSION_HINT_KEY, "1");
    else localStorage.removeItem(SESSION_HINT_KEY);
  } catch { /* ignore storage restrictions */ }
};

const hasSessionHint = (): boolean => {
  try { return localStorage.getItem(SESSION_HINT_KEY) === "1"; } catch { return false; }
};

const Ctx = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [me, setMe] = useState<Me | null>(null);
  const [ready, setReady] = useState(false);
  const [waiting, setWaiting] = useState(false);
  const router = useRouter();

  const reload = useCallback(async () => setMe(await api<Me>("/api/v1/auth/me")), []);

  useEffect(() => {
    setSessionLostHandler(() => { setSessionHint(false); setMe(null); setAccessToken(null); router.replace("/login"); });
    const isPublic = () => PUBLIC_PATHS.has(window.location.pathname);
    let gone = false;
    (async () => {
      if (!isPublic() || hasSessionHint()) {
        let answer = await resumeSession(reload);
        // A public page can be used meanwhile; any other waits for the server instead of asking for a password that may not be needed.
        while (answer === "busy" && !isPublic() && !gone) {
          setWaiting(true);
          await new Promise((done) => setTimeout(done, 5000));
          answer = await resumeSession(reload);
        }
        if (answer !== "busy") setSessionHint(answer === "renewed");
      }
      if (gone) return;
      setWaiting(false);
      setReady(true);
    })();
    return () => { gone = true; };
  }, [reload, router]);

  const finishLogin = useCallback(async (accessToken: string) => {
    setAccessToken(accessToken);
    setSessionHint(true);
    await reload();
  }, [reload]);

  const login = useCallback(async (email: string, password: string) => {
    const r = await api<{ accessToken?: string } & Partial<SignInChallenge> & { twoFactorRequired?: boolean }>("/api/v1/auth/login", { method: "POST", body: { email, password } });
    if (r.challengeToken) return { challengeToken: r.challengeToken, challengeExpiresAt: r.challengeExpiresAt!, enrolmentRequired: !!r.enrolmentRequired };
    await finishLogin(r.accessToken!);
    return null;
  }, [finishLogin]);

  const logout = useCallback(async () => {
    try { await api("/api/v1/auth/logout", { method: "POST", body: {} }); } finally {
      setSessionHint(false); setAccessToken(null); setMe(null); router.replace("/login");
    }
  }, [router]);

  const signedOut = useCallback((reason?: "password" | "session") => {
    // Kept for the sign-in page, which shows why the user was signed out. Not in the URL: a page's own "not signed in"
    // redirect can run first and would drop it.
    if (reason) sessionStorage.setItem(SIGNED_OUT_KEY, reason);
    setSessionHint(false);
    setAccessToken(null); setMe(null); router.replace("/login");
  }, [router]);

  return (
    <Ctx.Provider value={{ me, ready, login, finishLogin, logout, signedOut, reload }}>
      {waiting ? <Loading label="The server does not answer at the moment. This page opens by itself as soon as it does." /> : children}
    </Ctx.Provider>
  );
}

export function useAuth() {
  const c = useContext(Ctx);
  if (!c) throw new Error("useAuth outside AuthProvider");
  return c;
}
