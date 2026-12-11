"use client";
import Link from "next/link";
import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { api, ApiError } from "@/lib/api";
import { SIGNED_OUT_KEY, useAuth, type SignInChallenge } from "@/lib/auth";
import { useAction } from "@/lib/hooks";
import { Alert, Button, Field } from "@/components/ui";
import { CodeInput, RecoveryCodes, SetupInstructions, type TwoFactorSetup } from "@/components/security";

type AuthBody = { accessToken: string };

export default function LoginPage() {
  const { login, finishLogin, me, ready } = useAuth();
  const router = useRouter();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const { busy, error, setError, run } = useAction();
  const [notice, setNotice] = useState<string | null>(null);
  const [challenge, setChallenge] = useState<SignInChallenge | null>(null);
  const [code, setCode] = useState("");
  const [useRecovery, setUseRecovery] = useState(false);
  const [recovery, setRecovery] = useState("");
  const [setup, setSetup] = useState<TwoFactorSetup | null>(null);
  // Forced setup: tokens arrive with the recovery codes, which are shown before continuing.
  const [enrolled, setEnrolled] = useState<{ codes: string[]; accessToken: string } | null>(null);

  useEffect(() => {
    const reason = sessionStorage.getItem(SIGNED_OUT_KEY);
    sessionStorage.removeItem(SIGNED_OUT_KEY);
    setNotice(reason === "password" ? "Your password was changed. Sign in again with the new password."
      : reason === "session" ? "You signed out this device."
      : reason === "reset" ? "Your password was reset. Sign in with the new password." : null);
  }, []);

  useEffect(() => { if (ready && me && !enrolled) router.replace("/"); }, [ready, me, router, enrolled]);

  const restart = (message?: string) => {
    setChallenge(null); setSetup(null); setCode(""); setRecovery(""); setUseRecovery(false); setPassword("");
    setError(message ?? null);
  };
  // An expired or used challenge means starting again from the password.
  const guard = async (fn: () => Promise<void>) => {
    await run(async () => {
      try { await fn(); } catch (e) {
        if (e instanceof ApiError && e.problem.code === "auth.challenge_expired") { restart(e.message); return; }
        throw e;
      }
    });
  };

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    void run(async () => {
      const c = await login(email, password);
      if (!c) { router.replace("/"); return; }
      setChallenge(c);
      if (c.enrolmentRequired) setSetup(await api<TwoFactorSetup>("/api/v1/auth/2fa/enrol/start", { method: "POST", body: { challengeToken: c.challengeToken } }));
    });
  };

  const verify = (e: React.FormEvent) => {
    e.preventDefault();
    void guard(async () => {
      const r = await api<AuthBody>("/api/v1/auth/2fa/verify", { method: "POST",
        body: { challengeToken: challenge!.challengeToken, code: useRecovery ? null : code, recoveryCode: useRecovery ? recovery : null } });
      await finishLogin(r.accessToken);
      router.replace("/");
    });
  };

  const enrol = (e: React.FormEvent) => {
    e.preventDefault();
    void guard(async () => {
      const r = await api<{ recoveryCodes: string[]; auth: AuthBody }>("/api/v1/auth/2fa/enrol/confirm", { method: "POST",
        body: { challengeToken: challenge!.challengeToken, code } });
      setEnrolled({ codes: r.recoveryCodes, accessToken: r.auth.accessToken });
    });
  };

  return (
    <main className="auth-page">
      <div className="card auth-card" style={setup || enrolled ? { width: "min(480px, 100%)" } : undefined}>
        <div className="card-body">
          <div className="brand" style={{ padding: "0 0 18px" }}><span className="brand-mark">R</span>RAJEX ERP</div>

          {enrolled ? (
            <div className="stack">
              <h1 style={{ marginBottom: 4 }}>Two-factor sign-in is on</h1>
              <RecoveryCodes codes={enrolled.codes} />
              <Button variant="primary" busy={busy} style={{ width: "100%" }} onClick={() => void run(async () => { await finishLogin(enrolled.accessToken); router.replace("/"); })}>
                I have saved my recovery codes — continue</Button>
            </div>
          ) : challenge?.enrolmentRequired ? (
            <form onSubmit={enrol} className="stack" noValidate>
              <h1 style={{ marginBottom: 4 }}>Set up two-factor sign-in</h1>
              <p className="muted" style={{ marginTop: 0 }}>Your company requires two-factor sign-in. Set it up now to continue.</p>
              <Alert>{error}</Alert>
              {setup && <SetupInstructions setup={setup} />}
              <CodeInput value={code} onChange={setCode} autoFocus />
              <Button variant="primary" type="submit" busy={busy} disabled={!setup || code.replace(/ /g, "").length !== 6} style={{ width: "100%" }}>Turn on and sign in</Button>
              <Button variant="ghost" type="button" onClick={() => restart()} style={{ width: "100%" }}>Cancel</Button>
            </form>
          ) : challenge ? (
            <form onSubmit={verify} className="stack" noValidate>
              <h1 style={{ marginBottom: 4 }}>Two-factor sign-in</h1>
              <p className="muted" style={{ marginTop: 0 }}>{useRecovery ? "Enter one of your recovery codes. Each works once." : "Enter the code from your authenticator app."}</p>
              <Alert>{error}</Alert>
              {useRecovery
                ? <Field label="Recovery code"><input autoComplete="off" autoFocus value={recovery} onChange={(e) => setRecovery(e.target.value)} /></Field>
                : <CodeInput value={code} onChange={setCode} label="Authentication code" autoFocus />}
              <Button variant="primary" type="submit" busy={busy} disabled={useRecovery ? !recovery.trim() : code.replace(/ /g, "").length !== 6} style={{ width: "100%" }}>Verify</Button>
              <div className="row gap-sm" style={{ justifyContent: "space-between" }}>
                <Button variant="ghost" type="button" onClick={() => { setUseRecovery(!useRecovery); setError(null); }}>
                  {useRecovery ? "Use the authenticator app" : "Use a recovery code"}</Button>
                <Button variant="ghost" type="button" onClick={() => restart()}>Back</Button>
              </div>
            </form>
          ) : (
            <>
              <h1 style={{ marginBottom: 4 }}>Sign in</h1>
              <p className="muted" style={{ marginTop: 0 }}>Use the account your administrator created for you.</p>
              <form onSubmit={submit} className="stack" noValidate>
                {notice && !error && <Alert kind="info">{notice}</Alert>}
                <Alert>{error}</Alert>
                <Field label="Email"><input type="email" autoComplete="username" required autoFocus value={email} onChange={(e) => setEmail(e.target.value)} /></Field>
                <Field label="Password"><input type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} /></Field>
                <Button variant="primary" type="submit" busy={busy} disabled={!email || !password} style={{ width: "100%" }}>Sign in</Button>
                <div className="small" style={{ textAlign: "center" }}><Link href="/forgot-password">Forgot password?</Link></div>
              </form>
            </>
          )}
        </div>
      </div>
    </main>
  );
}
