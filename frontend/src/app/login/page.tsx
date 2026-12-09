"use client";
import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { SIGNED_OUT_KEY, useAuth } from "@/lib/auth";
import { useAction } from "@/lib/hooks";
import { Alert, Button, Field } from "@/components/ui";

export default function LoginPage() {
  const { login, me, ready } = useAuth();
  const router = useRouter();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const { busy, error, run } = useAction();
  const [notice, setNotice] = useState<string | null>(null);
  useEffect(() => {
    const reason = sessionStorage.getItem(SIGNED_OUT_KEY);
    sessionStorage.removeItem(SIGNED_OUT_KEY);
    setNotice(reason === "password" ? "Your password was changed. Sign in again with the new password."
      : reason === "session" ? "You signed out this device." : null);
  }, []);

  useEffect(() => { if (ready && me) router.replace("/"); }, [ready, me, router]);

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    void run(async () => { await login(email, password); router.replace("/"); });
  };

  return (
    <main className="auth-page">
      <div className="card auth-card">
        <div className="card-body">
          <div className="brand" style={{ padding: "0 0 18px" }}><span className="brand-mark">R</span>RAJEX ERP</div>
          <h1 style={{ marginBottom: 4 }}>Sign in</h1>
          <p className="muted" style={{ marginTop: 0 }}>Use the account your administrator created for you.</p>
          <form onSubmit={submit} className="stack" noValidate>
            {notice && !error && <Alert kind="info">{notice}</Alert>}
            <Alert>{error}</Alert>
            <Field label="Email"><input type="email" autoComplete="username" required autoFocus value={email} onChange={(e) => setEmail(e.target.value)} /></Field>
            <Field label="Password"><input type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} /></Field>
            <Button variant="primary" type="submit" busy={busy} disabled={!email || !password} style={{ width: "100%" }}>Sign in</Button>
          </form>
        </div>
      </div>
    </main>
  );
}
