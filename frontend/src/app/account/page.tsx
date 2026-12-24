"use client";
import Link from "@/components/Link";
import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useAction, useApi } from "@/lib/hooks";
import type { UserSession } from "@/lib/types";
import { Alert, Button, Field, Loading, PageHeader } from "@/components/ui";
import { SessionTable } from "@/components/sessions";
import { TwoFactorCard } from "@/components/security";
import { useT } from "@/lib/i18n";

export default function AccountPage() {
  const tl = useT();
  const { me, ready } = useAuth();
  const router = useRouter();
  useEffect(() => { if (ready && !me) router.replace("/login"); }, [ready, me, router]);
  if (!me) return <Loading />;
  return (
    <main className="content" style={{ margin: "0 auto", maxWidth: 1000 }}>
      <PageHeader title="Your account" subtitle={`${me.user.fullName} (${me.user.email})`} actions={<Link className="btn btn-ghost" href="/companies">{tl("Back to companies")}</Link>} />
      <Devices />
      <TwoFactorCard />
      <ChangePassword />
    </main>
  );
}

function Devices() {
  const tl = useT();
  const sessions = useApi<UserSession[]>("/api/v1/auth/sessions");
  const act = useAction();
  const [done, setDone] = useState<string | null>(null);
  const { signedOut } = useAuth();
  const others = (sessions.data ?? []).filter((s) => !s.current).length;
  const end = (s: UserSession) => void act.run(async () => {
    setDone(null);
    await api(`/api/v1/auth/sessions/${s.id}`, { method: "DELETE" });
    if (s.current) { signedOut("session"); return; }
    setDone(tl("Signed out {deviceName}.", { deviceName: s.deviceName }));
    await sessions.reload();
  });
  const endOthers = () => void act.run(async () => {
    setDone(null);
    const r = await api<{ revoked: number }>("/api/v1/auth/sessions/revoke-others", { method: "POST" });
    setDone(tl("Signed out {count} other device(s).", { count: r.revoked }));
    await sessions.reload();
  });
  return (
    <div className="card">
      <div className="card-head"><h2>{tl("Signed-in devices")}</h2>
        {others > 0 && <Button variant="danger" busy={act.busy} onClick={endOthers}>{tl("Sign out all other devices")}</Button>}</div>
      <p className="muted small">{tl("Browsers and phones signed in to your account. If a device is lost or you do not recognise one, sign it out and change your password.")}</p>
      <Alert>{sessions.error ?? act.error}</Alert>
      {done && <Alert kind="success">{done}</Alert>}
      {sessions.loading && !sessions.data ? <Loading /> : <SessionTable sessions={sessions.data ?? []} onEnd={end} busy={act.busy} />}
    </div>
  );
}

function ChangePassword() {
  const tl = useT();
  const [f, setF] = useState({ current: "", next: "", confirm: "" });
  const act = useAction();
  const { signedOut } = useAuth();
  const mismatch = f.confirm !== "" && f.next !== f.confirm;
  const submit = () => void act.run(async () => {
    await api("/api/v1/auth/change-password", { method: "POST", body: { currentPassword: f.current, newPassword: f.next } });
    // Changing the password signs out every device, this one included.
    signedOut("password");
  });
  return (
    <div className="card">
      <div className="card-head"><h2>{tl("Change password")}</h2></div>
      <p className="muted small">{tl("Changing your password signs you out on every device, including this one.")}</p>
      <Alert>{act.error}</Alert>
      <div className="form-grid">
        <Field label="Current password"><input type="password" autoComplete="current-password" value={f.current} onChange={(e) => setF({ ...f, current: e.target.value })} /></Field>
        <div />
        <Field label="New password" hint="Min 10 chars incl. 3 of: lower, upper, digit, symbol.">
          <input type="password" autoComplete="new-password" value={f.next} onChange={(e) => setF({ ...f, next: e.target.value })} /></Field>
        <Field label="Confirm new password" error={mismatch ? tl("The passwords do not match.") : undefined}>
          <input type="password" autoComplete="new-password" value={f.confirm} onChange={(e) => setF({ ...f, confirm: e.target.value })} /></Field>
      </div>
      <div className="card-body row gap-sm" style={{ paddingTop: 0 }}>
        <Button variant="primary" busy={act.busy} disabled={!f.current || !f.next || f.next !== f.confirm} onClick={submit}>{tl("Change password")}</Button>
      </div>
    </div>
  );
}
