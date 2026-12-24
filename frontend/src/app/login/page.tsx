"use client";
import Image from "next/image";
import Link from "@/components/Link";
import { Suspense, useEffect, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import vornloLogo from "@/assets/vornlo-logo.png";
import { api, ApiError } from "@/lib/api";
import { SIGNED_OUT_KEY, useAuth, type SignInChallenge } from "@/lib/auth";
import { submitDemoRequest, type DemoRequestOutcome } from "@/lib/demoRequest";
import { useAction } from "@/lib/hooks";
import { LanguageSelect, rich, useT } from "@/lib/i18n";
import { Alert, Button, Field } from "@/components/ui";
import { CodeInput, RecoveryCodes, SetupInstructions, type TwoFactorSetup } from "@/components/security";
import s from "@/components/vornlo/vornlo.module.css";

type AuthBody = { accessToken: string };

/** Why this browser was signed out, shown once above the form. */
const SIGNED_OUT_NOTICE: Record<string, string> = {
  password: "Your password was changed. Sign in again with the new password.",
  session: "You signed out this device.",
  reset: "Your password was reset. Sign in with the new password.",
};

function LoginContent() {
  const { login, finishLogin, me, ready } = useAuth();
  const t = useT();
  const router = useRouter();
  const searchParams = useSearchParams();
  const isDemoMode = searchParams.get("mode") === "demo";

  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [showPassword, setShowPassword] = useState(false);
  const { busy, error, setError, run } = useAction();
  const [notice, setNotice] = useState<string | null>(null);
  const [challenge, setChallenge] = useState<SignInChallenge | null>(null);
  const [code, setCode] = useState("");
  const [useRecovery, setUseRecovery] = useState(false);
  const [recovery, setRecovery] = useState("");
  const [setup, setSetup] = useState<TwoFactorSetup | null>(null);
  // Forced setup: tokens arrive with the recovery codes, which are shown before continuing.
  const [enrolled, setEnrolled] = useState<{ codes: string[]; accessToken: string } | null>(null);

  // Demo mode state (when visiting /login?mode=demo)
  const [demoName, setDemoName] = useState("");
  const [demoCompany, setDemoCompany] = useState("");
  const [demoBusy, setDemoBusy] = useState(false);
  const [demoOutcome, setDemoOutcome] = useState<DemoRequestOutcome | null>(null);

  useEffect(() => {
    const reason = sessionStorage.getItem(SIGNED_OUT_KEY);
    sessionStorage.removeItem(SIGNED_OUT_KEY);
    setNotice(SIGNED_OUT_NOTICE[reason ?? ""] ?? null);
  }, []);

  useEffect(() => {
    if (!ready || !me || enrolled || isDemoMode) return;
    if (me.companies.length === 1) router.replace(`/c/${me.companies[0].id}/dashboard`);
    else router.replace("/companies");
  }, [ready, me, router, enrolled, isDemoMode]);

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
      if (!c) return;
      setChallenge(c);
      if (c.enrolmentRequired) {
        setSetup(await api<TwoFactorSetup>("/api/v1/auth/2fa/enrol/start", { method: "POST", body: { challengeToken: c.challengeToken } }));
      }
    });
  };

  const verify = (e: React.FormEvent) => {
    e.preventDefault();
    void guard(async () => {
      const r = await api<AuthBody>("/api/v1/auth/2fa/verify", {
        method: "POST",
        body: { challengeToken: challenge!.challengeToken, code: useRecovery ? null : code, recoveryCode: useRecovery ? recovery : null },
      });
      await finishLogin(r.accessToken);
    });
  };

  const enrol = (e: React.FormEvent) => {
    e.preventDefault();
    void guard(async () => {
      const r = await api<{ recoveryCodes: string[]; auth: AuthBody }>("/api/v1/auth/2fa/enrol/confirm", {
        method: "POST",
        body: { challengeToken: challenge!.challengeToken, code },
      });
      setEnrolled({ codes: r.recoveryCodes, accessToken: r.auth.accessToken });
    });
  };

  const submitDemo = async (e: React.FormEvent) => {
    e.preventDefault();
    setDemoBusy(true);
    try {
      const res = await submitDemoRequest({
        fullName: demoName,
        workEmail: email,
        companyName: demoCompany,
        focusArea: "Manufacturing ERP (Full Suite)",
        source: "vornlo-login-demo",
      });
      setDemoOutcome(res);
    } finally {
      setDemoBusy(false);
    }
  };

  const year = new Date().getFullYear();

  return (
    <div className={s.loginBody}>
      <main className={s.loginLayout}>
        <section className={s.loginVisual} aria-label={t("VORNLO platform overview")}>
          <div className={s.loginVisualGrid} aria-hidden="true" />
          <Link className={s.brand} href="/">
            <span className={s.brandLogoWrap}>
              <Image src={vornloLogo} alt="VORNLO logo" className={s.brandLogoImg} unoptimized priority />
            </span>
            <span>
              <span className={s.brandWord}>
                VORNLO<span className={s.reg}>®</span>
              </span>
              <span className={s.brandSub}>Manufacturing Technologies</span>
            </span>
          </Link>

          <div className={s.loginVisualCopy}>
            <div className={s.eyebrow}>
              <span className={s.eyebrowLine} /> <span dir="ltr">MANUFACTURING. REIMAGINED.</span>
            </div>
            <h1>
              {rich(t("Clarity for every {operation}"), { operation: <span>{t("operation.")}</span> })}
            </h1>
            <p>
              {t("Connect your production lines, inventory, quality controls, supply chain and financial ledgers in one intelligent ERP workspace.")}
            </p>
            <div className={s.loginFeature}>
              <span aria-hidden="true">✓</span> {t("One connected manufacturing & finance view")}
            </div>
            <div className={s.loginFeature}>
              <span aria-hidden="true">✓</span> {t("Role-based security with two-factor authentication")}
            </div>
            <div className={s.loginFeature}>
              <span aria-hidden="true">✓</span> {t("Designed to scale across branches & companies")}
            </div>
          </div>

          <div className={s.visualFooter}>VORNLO · MANUFACTURING TECHNOLOGIES</div>
        </section>

        <section className={s.loginPanel}>
          <Link className={s.backLink} href="/">{t("← Back to website")}</Link>

          <div className={`${s.loginCard} ${setup || enrolled ? s.loginCardWide : ""}`}>
            <Image className={s.loginLogo} src={vornloLogo} alt="VORNLO Manufacturing Technologies logo" unoptimized priority />

            {enrolled ? (
              <div className="stack">
                <div className={s.loginHeading}>
                  <span className={`${s.eyebrow} ${s.eyebrowLight}`}>{t("TWO-FACTOR ENABLED")}</span>
                  <h1>{t("Two-factor sign-in is on")}</h1>
                </div>
                <RecoveryCodes codes={enrolled.codes} />
                <Button
                  variant="primary"
                  busy={busy}
                  style={{ width: "100%" }}
                  onClick={() => void run(async () => { await finishLogin(enrolled.accessToken); setEnrolled(null); })}
                >
                  {t("I have saved my recovery codes — continue")}
                </Button>
              </div>
            ) : challenge?.enrolmentRequired ? (
              <form onSubmit={enrol} className="stack" noValidate>
                <div className={s.loginHeading}>
                  <span className={`${s.eyebrow} ${s.eyebrowLight}`}>{t("SECURITY SETUP")}</span>
                  <h1>{t("Set up two-factor sign-in")}</h1>
                  <p>{t("Your company requires two-factor sign-in. Set it up now to continue.")}</p>
                </div>
                <Alert>{error}</Alert>
                {setup && <SetupInstructions setup={setup} />}
                <CodeInput value={code} onChange={setCode} autoFocus />
                <Button variant="primary" type="submit" busy={busy} disabled={!setup || code.replace(/ /g, "").length !== 6} style={{ width: "100%" }}>
                  {t("Turn on and sign in")}
                </Button>
                <Button variant="ghost" type="button" onClick={() => restart()} style={{ width: "100%" }}>Cancel</Button>
              </form>
            ) : challenge ? (
              <form onSubmit={verify} className="stack" noValidate>
                <div className={s.loginHeading}>
                  <span className={`${s.eyebrow} ${s.eyebrowLight}`}>{t("VERIFICATION")}</span>
                  <h1>{t("Two-factor sign-in")}</h1>
                  <p>{t(useRecovery ? "Enter one of your recovery codes. Each works once." : "Enter the code from your authenticator app.")}</p>
                </div>
                <Alert>{error}</Alert>
                {useRecovery
                  ? <Field label={t("Recovery code")}><input autoComplete="off" autoFocus value={recovery} onChange={(e) => setRecovery(e.target.value)} /></Field>
                  : <CodeInput value={code} onChange={setCode} label={t("Authentication code")} autoFocus />}
                <Button variant="primary" type="submit" busy={busy} disabled={useRecovery ? !recovery.trim() : code.replace(/ /g, "").length !== 6} style={{ width: "100%" }}>
                  {t("Verify")}
                </Button>
                <div className="row gap-sm" style={{ justifyContent: "space-between" }}>
                  <Button variant="ghost" type="button" onClick={() => { setUseRecovery(!useRecovery); setError(null); }}>
                    {t(useRecovery ? "Use the authenticator app" : "Use a recovery code")}
                  </Button>
                  <Button variant="ghost" type="button" onClick={() => restart()}>Back</Button>
                </div>
              </form>
            ) : isDemoMode ? (
              <>
                <div className={s.loginHeading}>
                  <span className={`${s.eyebrow} ${s.eyebrowLight}`}>{t("PRODUCT WALKTHROUGH")}</span>
                  <h1>{t("Request a demo")}</h1>
                  <p>{t("Share your details and our manufacturing specialists will follow up.")}</p>
                </div>
                <form onSubmit={submitDemo} className={s.loginForm} noValidate>
                  <div>
                    <label htmlFor="demo-login-name" className={s.loginFieldLabel}>{t("Full name")}</label>
                    <input id="demo-login-name" className={s.loginInput} type="text" required placeholder="Anitha Krishnan" value={demoName} onChange={(e) => setDemoName(e.target.value)} />
                  </div>
                  <div>
                    <label htmlFor="demo-login-company" className={s.loginFieldLabel}>{t("Company name")}</label>
                    <input id="demo-login-company" className={s.loginInput} type="text" required placeholder="Apex Precision Manufacturing" value={demoCompany} onChange={(e) => setDemoCompany(e.target.value)} />
                  </div>
                  <div>
                    <label htmlFor="demo-login-email" className={s.loginFieldLabel}>{t("Work email")}</label>
                    <input id="demo-login-email" className={s.loginInput} type="email" required placeholder="you@company.com" value={email} onChange={(e) => setEmail(e.target.value)} />
                  </div>
                  {demoOutcome && (
                    <div
                      role="status"
                      aria-live="polite"
                      className={`${s.demoStatus} ${
                        demoOutcome.status === "submitted"
                          ? s.demoStatusOk
                          : demoOutcome.status === "error"
                            ? s.demoStatusError
                            : s.demoStatusInfo
                      }`}
                    >
                      <div>{t(demoOutcome.message)}</div>
                      {demoOutcome.status === "unconfigured" && (
                        <a href={demoOutcome.mailtoHref} className={s.demoMailLink}>{t("Send request via email")} <span className={s.arrow} aria-hidden="true">→</span></a>
                      )}
                    </div>
                  )}
                  <button className={`${s.button} ${s.buttonGold} ${s.loginSubmit}`} type="submit" disabled={demoBusy}>
                    {t(demoBusy ? "Sending…" : "Request a demo")} <span className={s.arrow} aria-hidden="true">→</span>
                  </button>
                </form>
                <div className={s.loginDivider}><span /><small>{t("ALREADY A CUSTOMER?")}</small><span /></div>
                <p className={s.loginHelp}>{t("Have an account?")} <Link href="/login">{t("Sign in to workspace")}</Link></p>
              </>
            ) : (
              <>
                <div className={s.loginHeading}>
                  <span className={`${s.eyebrow} ${s.eyebrowLight}`}>{t("SECURE WORKSPACE")}</span>
                  <h1>{t("Sign in")}</h1>
                  <p>{t("Use the account your administrator created for you.")}</p>
                  <LanguageSelect includeDefault={false} />
                </div>
                <form onSubmit={submit} className={s.loginForm} noValidate>
                  {notice && !error && <Alert kind="info">{t(notice)}</Alert>}
                  <Alert>{error}</Alert>
                  <div>
                    <label htmlFor="email" className={s.loginFieldLabel}>{t("Email")}</label>
                    <input
                      id="email"
                      name="email"
                      type="email"
                      className={s.loginInput}
                      placeholder="you@company.com"
                      autoComplete="username"
                      required
                      autoFocus
                      value={email}
                      onChange={(e) => setEmail(e.target.value)}
                    />
                  </div>
                  <div>
                    <div className={s.passwordHeader}>
                      <label htmlFor="password">{t("Password")}</label>
                      <Link href="/forgot-password" className={s.forgotLink}>{t("Forgot password?")}</Link>
                    </div>
                    <div className={s.passwordWrap}>
                      <input
                        id="password"
                        name="password"
                        type={showPassword ? "text" : "password"}
                        className={`${s.loginInput} ${s.passwordInput}`}
                        placeholder={t("Enter your password")}
                        autoComplete="current-password"
                        required
                        value={password}
                        onChange={(e) => setPassword(e.target.value)}
                      />
                      <button
                        type="button"
                        className={s.togglePassword}
                        aria-label={t(showPassword ? "Hide password" : "Show password")}
                        onClick={() => setShowPassword((v) => !v)}
                      >
                        {t(showPassword ? "Hide" : "Show")}
                      </button>
                    </div>
                  </div>
                  <button
                    className={`${s.button} ${s.buttonGold} ${s.loginSubmit}`}
                    type="submit"
                    disabled={busy || !email || !password}
                    aria-busy={busy || undefined}
                  >
                    {t(busy ? "Signing in…" : "Sign in")} <span className={s.arrow} aria-hidden="true">→</span>
                  </button>
                </form>

                <div className={s.loginDivider}><span /><small>{t("SECURE ACCESS")}</small><span /></div>
                <p className={s.loginHelp}>
                  {t("Need access to VORNLO?")} <Link href="/#request-demo">{t("Request a demo")}</Link>
                </p>
                <p className={s.loginNote}>
                  <span aria-hidden="true">▣</span> {t("Your sessions use encrypted HTTP-only cookies and optional TOTP two-factor sign-in.")}
                </p>
              </>
            )}
          </div>

          <footer className={s.loginFooter}>
            © {year} VORNLO Manufacturing Technologies · <Link href="/">{t("Home")}</Link>
          </footer>
        </section>
      </main>
    </div>
  );
}

export default function LoginPage() {
  return (
    <Suspense fallback={null}>
      <LoginContent />
    </Suspense>
  );
}
