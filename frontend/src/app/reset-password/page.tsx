"use client";
import Link from "@/components/Link";
import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { api } from "@/lib/api";
import { SIGNED_OUT_KEY } from "@/lib/auth";
import { useAction } from "@/lib/hooks";
import { Alert, Button, Field } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function ResetPasswordPage() {
  const tl = useT();
  const router = useRouter();
  const [token, setToken] = useState("");
  const [fromLink, setFromLink] = useState(false);
  const [f, setF] = useState({ next: "", confirm: "" });
  const { busy, error, run } = useAction();
  // The token travels in the link's fragment (#token=…), which browsers never send to a server or put in referrers.
  useEffect(() => {
    const t = new URLSearchParams(window.location.hash.replace(/^#/, "")).get("token");
    if (t) {
      setToken(t); setFromLink(true);
      window.history.replaceState(null, "", window.location.pathname);
    }
  }, []);
  const mismatch = f.confirm !== "" && f.next !== f.confirm;
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    void run(async () => {
      await api("/api/v1/auth/password-reset/confirm", { method: "POST", body: { token: token.trim(), newPassword: f.next } });
      sessionStorage.setItem(SIGNED_OUT_KEY, "reset");
      router.replace("/login");
    });
  };
  return (
    <main className="auth-page">
      <div className="card auth-card">
        <div className="card-body">
          <div className="brand" style={{ padding: "0 0 18px" }}><span className="brand-mark">V</span>Vornlo</div>
          <h1 style={{ marginBottom: 4 }}>{tl("Choose a new password")}</h1>
          <p className="muted" style={{ marginTop: 0 }}>{tl("Setting a new password signs your account out on every device.")}</p>
          <form onSubmit={submit} className="stack" noValidate>
            <Alert>{error}</Alert>
            {!fromLink && <Field label="Reset code" hint="From the e-mail."><input autoComplete="off" value={token} onChange={(e) => setToken(e.target.value)} /></Field>}
            <Field label="New password" hint="Min 10 chars incl. 3 of: lower, upper, digit, symbol.">
              <input type="password" autoComplete="new-password" autoFocus value={f.next} onChange={(e) => setF({ ...f, next: e.target.value })} /></Field>
            <Field label="Confirm new password" error={mismatch ? tl("The passwords do not match.") : undefined}>
              <input type="password" autoComplete="new-password" value={f.confirm} onChange={(e) => setF({ ...f, confirm: e.target.value })} /></Field>
            <Button variant="primary" type="submit" busy={busy} disabled={!token.trim() || !f.next || f.next !== f.confirm} style={{ width: "100%" }}>{tl("Set new password")}</Button>
            <div className="row gap-sm" style={{ justifyContent: "space-between" }} >
              <Link href="/forgot-password" className="small">{tl("Ask for a new link")}</Link>
              <Link href="/login" className="small">{tl("Back to sign in")}</Link>
            </div>
          </form>
        </div>
      </div>
    </main>
  );
}
