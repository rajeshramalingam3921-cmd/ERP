"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api } from "@/lib/api";
import { useAction } from "@/lib/hooks";
import { Alert, Button, Field } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Answer = { message: string; emailConfigured: boolean };

export default function ForgotPasswordPage() {
  const tl = useT();
  const [email, setEmail] = useState("");
  const [answer, setAnswer] = useState<Answer | null>(null);
  const { busy, error, run } = useAction();
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    void run(async () => setAnswer(await api<Answer>("/api/v1/auth/password-reset/request", { method: "POST", body: { email } })));
  };
  return (
    <main className="auth-page">
      <div className="card auth-card">
        <div className="card-body">
          <div className="brand" style={{ padding: "0 0 18px" }}><span className="brand-mark">V</span>Vornlo</div>
          <h1 style={{ marginBottom: 4 }}>{tl("Forgot password")}</h1>
          {answer ? (
            <div className="stack">
              <Alert kind="success">{answer.message}</Alert>
              {!answer.emailConfigured && <Alert kind="warning">{tl("This server cannot send e-mail yet (no e-mail provider is configured), so the message is waiting and will not arrive until one is set up. Ask your administrator to help you sign in.")}</Alert>}
              <p className="small muted" style={{ margin: 0 }}>{tl("Open the link in the e-mail on this or any device. The link works once.")}</p>
              <div className="row gap-sm" style={{ justifyContent: "space-between" }}>
                <Link href="/reset-password">{tl("I have a reset code")}</Link>
                <Link href="/login">{tl("Back to sign in")}</Link>
              </div>
            </div>
          ) : (
            <form onSubmit={submit} className="stack" noValidate>
              <p className="muted" style={{ marginTop: 0 }}>{tl("Enter the e-mail address of your account. We will send a link to choose a new password.")}</p>
              <Alert>{error}</Alert>
              <Field label="Email"><input type="email" autoComplete="username" required autoFocus value={email} onChange={(e) => setEmail(e.target.value)} /></Field>
              <Button variant="primary" type="submit" busy={busy} disabled={!email.includes("@")} style={{ width: "100%" }}>{tl("Send reset link")}</Button>
              <div className="small" style={{ textAlign: "center" }}><Link href="/login">{tl("Back to sign in")}</Link></div>
            </form>
          )}
        </div>
      </div>
    </main>
  );
}
