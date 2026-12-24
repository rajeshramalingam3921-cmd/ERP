"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT, rich } from "@/lib/i18n";

type Key = { id: string; name: string; prefix: string; scopes: string[]; createdAt: string; expiresAt: string; revokedAt: string | null; lastUsedAt: string | null; useCount: number; status: string };
type Status = { emailConfigured: boolean; emailProvider: string; activeApiKeys: number; scopes: Record<string, string>; notAvailable: string[] };

const inDays = (d: number) => { const x = new Date(); x.setDate(x.getDate() + d); return x.toISOString().slice(0, 10); };

export default function IntegrationsPage() {
  const tl = useT();
  const c = useCompany();
  const base = `${c.base}/admin`;
  const status = useApi<Status>(`${base}/integrations`);
  const keys = useApi<Key[]>(`${base}/api-keys`);
  const act = useAction();
  const [open, setOpen] = useState(false);
  const [name, setName] = useState("");
  const [scopes, setScopes] = useState<string[]>([]);
  const [expires, setExpires] = useState(inDays(90));
  const [secret, setSecret] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);

  const create = async () => {
    const r = await act.run(() => api<{ key: Key; secret: string }>(`${base}/api-keys`, { method: "POST", body: { name, scopes, expiresOn: expires } }));
    if (r) { setOpen(false); setSecret(r.secret); setCopied(false); setName(""); setScopes([]); await Promise.all([keys.reload(), status.reload()]); }
  };
  const revoke = async (k: Key) => {
    if (!confirm(tl("Revoke \"{name}\"? Systems using it stop working at once.", { name: k.name }))) return;
    if (await act.run(() => api(`${base}/api-keys/${k.id}/revoke`, { method: "POST" }), tl("Key revoked."))) await Promise.all([keys.reload(), status.reload()]);
  };
  const s = status.data;

  return (
    <>
      <PageHeader title="API & integrations" subtitle="Read-only API keys for other systems, and what is connected to this server."
        actions={<Button variant="primary" onClick={() => { setOpen(true); act.setError(null); }}>{tl("New API key")}</Button>} />
      <Alert>{status.error ?? keys.error ?? (open ? null : act.error)}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {secret && <Alert kind="warning">
        <div><strong>{tl("Copy this key now. It is shown only once.")}</strong>{" "}{tl("Only a fingerprint of it is stored.")}</div>
        <code className="secret-once" data-testid="api-key-secret">{secret}</code>{" "}
        <Button onClick={() => { void navigator.clipboard?.writeText(secret).then(() => setCopied(true)); }}>{copied ? tl("Copied") : tl("Copy")}</Button>{" "}
        <Button variant="ghost" onClick={() => setSecret(null)}>{tl("I have saved it")}</Button>
      </Alert>}
      {s && <div className="grid grid-4">
        <div className="card stat"><div className="stat-label">{tl("E-mail (SMTP)")}</div><div className="stat-value"><Badge tone={s.emailConfigured ? "good" : "warn"}>{s.emailConfigured ? tl("Configured") : tl("Not configured")}</Badge></div></div>
        <div className="card stat"><div className="stat-label">{tl("Active API keys")}</div><div className="stat-value">{s.activeApiKeys}</div></div>
      </div>}
      <div className="card"><div className="card-head"><h3>{tl("API keys")}</h3></div><div className="card-body">
        {keys.loading && !keys.data ? <Loading /> : !keys.data?.length ? <Empty title="No API keys">{tl("Create one for each system that needs to read data.")}</Empty> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Name")}</th><th>{tl("Key starts")}</th><th>{tl("Scopes")}</th><th>{tl("Expires")}</th><th>{tl("Last used")}</th><th>{tl("Calls")}</th><th>{tl("Status")}</th><th /></tr></thead>
            <tbody>{keys.data.map((k) => (
              <tr key={k.id}>
                <td>{k.name}</td><td><code>vk_{k.prefix}_…</code></td><td className="small">{k.scopes.join(", ")}</td>
                <td>{date(k.expiresAt)}</td><td>{k.lastUsedAt ? dateTime(k.lastUsedAt) : tl("Never")}</td><td>{k.useCount}</td>
                <td><Badge tone={k.status === "Active" ? "good" : k.status === "Expired" ? "warn" : "bad"}>{k.status}</Badge></td>
                <td className="actions">{k.status === "Active" && <Button variant="danger" onClick={() => void revoke(k)}>{tl("Revoke")}</Button>}</td>
              </tr>))}
            </tbody>
          </table></div>
        )}
      </div></div>
      {s && <div className="card"><div className="card-head"><h3>{tl("How to call the API")}</h3></div><div className="card-body">
        <p className="small">{rich(tl("Send the key in the {header} header to {address} (add {paging}, at most 500 a page). The addresses are:"), { header: <code>X-Api-Key</code>, address: <code>/api/v1/integration/…</code>, paging: <code>?page=1&amp;pageSize=100</code> })}{" "}<code>items</code>, <code>customers</code>, <code>suppliers</code>, <code>stock</code>.{" "}
          {tl("Keys are read-only and see the whole company. No prices, values, balances, contacts or bank details are returned.")}</p>
        <ul className="small">{Object.entries(s.scopes).map(([k, v]) => <li key={k}><code>{k}</code> — {tl(v)}</li>)}</ul>
        <h4>{tl("Not available")}</h4>
        <ul className="small muted">{s.notAvailable.map((x) => <li key={x}>{tl(x)}</li>)}</ul>
      </div></div>}
      <Modal title="New API key" open={open} onClose={() => setOpen(false)}
        footer={<><Button onClick={() => setOpen(false)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} disabled={!name.trim() || scopes.length === 0} onClick={() => void create()}>{tl("Create key")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Name" required hint="The system that will use it, e.g. Warehouse app."><input value={name} maxLength={100} onChange={(e) => setName(e.target.value)} /></Field>
          <Field label="Expires on" required hint="At most one year from today."><input type="date" value={expires} min={inDays(1)} max={inDays(365)} onChange={(e) => setExpires(e.target.value)} /></Field>
        </div>
        <fieldset><legend>{tl("Scopes")}</legend>
          {s && Object.entries(s.scopes).map(([k, v]) => (
            <label key={k} className="check"><input type="checkbox" checked={scopes.includes(k)}
              onChange={(e) => setScopes(e.target.checked ? [...scopes, k] : scopes.filter((x) => x !== k))} /> <code>{k}</code> — {tl(v)}</label>
          ))}
        </fieldset>
      </Modal>
    </>
  );
}
