"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT, rich } from "@/lib/i18n";

type Key = { id: string; name: string; prefix: string; scopes: string[]; createdAt: string; expiresAt: string; revokedAt: string | null; lastUsedAt: string | null; useCount: number; status: string };
type Status = {
  emailConfigured: boolean; emailProvider: string; activeApiKeys: number;
  storageProvider?: string; storageConfigured?: boolean;
  gstPortalProvider?: string; gstPortalConfigured?: boolean;
  aiProvider?: string; aiConfigured?: boolean;
  scopes: Record<string, string>; notAvailable: string[];
};
type Webhook = {
  id: string; name: string; url: string; events: string[]; isActive: boolean;
  lastDeliveredAt: string | null; lastError: string | null; consecutiveFailures: number; createdAt: string;
};
type Delivery = {
  id: string; subscriptionId: string; subscriptionName: string; event: string; status: string;
  attempts: number; lastHttpStatus: number | null; lastError: string | null; nextAttemptAt: string; deliveredAt: string | null; createdAt: string;
};

const inDays = (d: number) => { const x = new Date(); x.setDate(x.getDate() + d); return x.toISOString().slice(0, 10); };

export default function IntegrationsPage() {
  const tl = useT();
  const c = useCompany();
  const base = `${c.base}/admin`;
  const status = useApi<Status>(`${base}/integrations`);
  const keys = useApi<Key[]>(`${base}/api-keys`);
  const webhooks = useApi<Webhook[]>(`${base}/webhooks`);
  const eventsList = useApi<string[]>(`${base}/webhooks/events`);
  const deliveries = useApi<Delivery[]>(`${base}/webhooks/deliveries`);
  const act = useAction();

  // API key modal
  const [open, setOpen] = useState(false);
  const [name, setName] = useState("");
  const [scopes, setScopes] = useState<string[]>([]);
  const [expires, setExpires] = useState(inDays(90));
  const [secret, setSecret] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);

  // Webhook modal
  const [whOpen, setWhOpen] = useState(false);
  const [whName, setWhName] = useState("");
  const [whUrl, setWhUrl] = useState("");
  const [whEvents, setWhEvents] = useState<string[]>(["sales_invoice.posted", "purchase_order.approved"]);
  const [whSecret, setWhSecret] = useState<string | null>(null);
  const [whCopied, setWhCopied] = useState(false);

  const create = async () => {
    const r = await act.run(() => api<{ key: Key; secret: string }>(`${base}/api-keys`, { method: "POST", body: { name, scopes, expiresOn: expires } }));
    if (r) { setOpen(false); setSecret(r.secret); setCopied(false); setName(""); setScopes([]); await Promise.all([keys.reload(), status.reload()]); }
  };
  const revoke = async (k: Key) => {
    if (!confirm(tl("Revoke \"{name}\"? Systems using it stop working at once.", { name: k.name }))) return;
    if (await act.run(() => api(`${base}/api-keys/${k.id}/revoke`, { method: "POST" }), tl("Key revoked."))) await Promise.all([keys.reload(), status.reload()]);
  };

  const createWebhook = async () => {
    const r = await act.run(() => api<{ webhook: Webhook; signingSecret: string }>(`${base}/webhooks`, {
      method: "POST", body: { name: whName, url: whUrl, events: whEvents },
    }), tl("Webhook created."));
    if (r) { setWhOpen(false); setWhSecret(r.signingSecret); setWhCopied(false); setWhName(""); setWhUrl(""); await webhooks.reload(); }
  };
  const toggleWebhook = async (w: Webhook) => {
    if (await act.run(() => api(`${base}/webhooks/${w.id}/toggle`, { method: "POST", body: { isActive: !w.isActive } }), tl("Webhook updated.")))
      await webhooks.reload();
  };
  const deleteWebhook = async (w: Webhook) => {
    if (!confirm(tl("Delete webhook \"{name}\"?", { name: w.name }))) return;
    if (await act.run(() => api(`${base}/webhooks/${w.id}`, { method: "DELETE" }), tl("Webhook deleted.")))
      await Promise.all([webhooks.reload(), deliveries.reload()]);
  };
  const testWebhook = async (w: Webhook) => {
    if (await act.run(() => api(`${base}/webhooks/${w.id}/test`, { method: "POST" }), tl("Test delivery queued.")))
      await deliveries.reload();
  };
  const retryDelivery = async (d: Delivery) => {
    if (await act.run(() => api(`${base}/webhooks/deliveries/${d.id}/retry`, { method: "POST" }), tl("Delivery re-queued.")))
      await deliveries.reload();
  };

  const s = status.data;

  return (
    <div className="stack">
      <PageHeader title="API & integrations" subtitle="Read-only API keys, HMAC-signed outgoing webhooks, and server connector status."
        actions={
          <div className="row gap-sm">
            <Button variant="secondary" onClick={() => { setWhOpen(true); act.setError(null); }}>{tl("New webhook")}</Button>
            <Button variant="primary" onClick={() => { setOpen(true); act.setError(null); }}>{tl("New API key")}</Button>
          </div>
        } />
      <Alert>{status.error ?? keys.error ?? webhooks.error ?? (open || whOpen ? null : act.error)}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {secret && <Alert kind="warning">
        <div><strong>{tl("Copy this key now. It is shown only once.")}</strong>{" "}{tl("Only a fingerprint of it is stored.")}</div>
        <code className="secret-once" data-testid="api-key-secret">{secret}</code>{" "}
        <Button onClick={() => { void navigator.clipboard?.writeText(secret).then(() => setCopied(true)); }}>{copied ? tl("Copied") : tl("Copy")}</Button>{" "}
        <Button variant="ghost" onClick={() => setSecret(null)}>{tl("I have saved it")}</Button>
      </Alert>}
      {whSecret && <Alert kind="warning">
        <div><strong>{tl("Copy this webhook signing secret now. It is shown only once.")}</strong>{" "}{tl("Verify the X-Vornlo-Signature HMAC-SHA256 header with it.")}</div>
        <code className="secret-once">{whSecret}</code>{" "}
        <Button onClick={() => { void navigator.clipboard?.writeText(whSecret).then(() => setWhCopied(true)); }}>{whCopied ? tl("Copied") : tl("Copy")}</Button>{" "}
        <Button variant="ghost" onClick={() => setWhSecret(null)}>{tl("I have saved it")}</Button>
      </Alert>}

      {s && <div className="grid grid-4">
        <div className="card stat"><div className="stat-label">{tl("E-mail (SMTP)")}</div><div className="stat-value"><Badge tone={s.emailConfigured ? "good" : "warn"}>{s.emailConfigured ? tl("Configured") : tl("Not configured")}</Badge></div></div>
        <div className="card stat"><div className="stat-label">{tl("File storage")}</div><div className="stat-value"><Badge tone={s.storageConfigured ? "good" : "warn"}>{s.storageProvider ?? tl("Local directory")}</Badge></div></div>
        <div className="card stat"><div className="stat-label">{tl("GST E-Invoice / GSP")}</div><div className="stat-value"><Badge tone={s.gstPortalConfigured ? "good" : "warn"}>{s.gstPortalConfigured ? (s.gstPortalProvider ?? tl("Live GSP")) : tl("Not configured")}</Badge></div></div>
        <div className="card stat"><div className="stat-label">{tl("AI assistant / OCR")}</div><div className="stat-value"><Badge tone={s.aiConfigured ? "good" : "warn"}>{s.aiConfigured ? (s.aiProvider ?? tl("Live LLM")) : tl("Built-in rules")}</Badge></div></div>
      </div>}

      <div className="card"><div className="card-head"><h3>{tl("Outgoing webhooks")}</h3></div><div className="card-body">
        {webhooks.loading && !webhooks.data ? <Loading /> : !webhooks.data?.length ? (
          <Empty title="No outgoing webhooks">{tl("Add an HTTPS endpoint to receive HMAC-signed JSON events when ERP documents post or approve.")}</Empty>
        ) : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Name")}</th><th>{tl("Endpoint URL")}</th><th>{tl("Events")}</th><th>{tl("Last delivered")}</th><th>{tl("Status")}</th><th /></tr></thead>
            <tbody>{webhooks.data.map((w) => (
              <tr key={w.id}>
                <td><strong>{w.name}</strong></td>
                <td className="mono small">{w.url}</td>
                <td className="small">{w.events.join(", ")}</td>
                <td className="small">
                  {w.lastDeliveredAt ? dateTime(w.lastDeliveredAt) : tl("Never")}
                  {w.lastError && <div className="muted small">{w.lastError}</div>}
                </td>
                <td><Badge tone={w.isActive ? "good" : "neutral"}>{w.isActive ? tl("Active") : tl("Paused")}</Badge></td>
                <td className="actions">
                  <Button variant="secondary" busy={act.busy} onClick={() => void testWebhook(w)}>{tl("Test")}</Button>
                  <Button variant="ghost" onClick={() => void toggleWebhook(w)}>{w.isActive ? tl("Pause") : tl("Resume")}</Button>
                  <Button variant="danger" onClick={() => void deleteWebhook(w)}>{tl("Delete")}</Button>
                </td>
              </tr>))}
            </tbody>
          </table></div>
        )}
      </div></div>

      {(deliveries.data?.length ?? 0) > 0 && (
        <div className="card"><div className="card-head"><h3>{tl("Recent webhook deliveries")}</h3></div><div className="card-body">
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Time")}</th><th>{tl("Webhook")}</th><th>{tl("Event")}</th><th>{tl("Status")}</th><th className="num">{tl("Attempts")}</th><th>{tl("Response")}</th><th /></tr></thead>
            <tbody>{deliveries.data!.map((d) => (
              <tr key={d.id}>
                <td className="small">{dateTime(d.createdAt)}</td>
                <td>{d.subscriptionName}</td>
                <td className="mono small">{d.event}</td>
                <td><Badge tone={d.status === "Delivered" ? "good" : d.status === "Pending" ? "info" : "bad"}>{d.status}</Badge></td>
                <td className="num">{d.attempts}</td>
                <td className="small muted">{d.lastHttpStatus ? `HTTP ${d.lastHttpStatus}` : ""}{d.lastError ? ` ${d.lastError}` : ""}</td>
                <td className="actions">{d.status !== "Delivered" && <Button variant="ghost" busy={act.busy} onClick={() => void retryDelivery(d)}>{tl("Retry")}</Button>}</td>
              </tr>))}
            </tbody>
          </table></div>
        </div></div>
      )}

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
        {s.notAvailable.length > 0 && <>
          <h4>{tl("Not available")}</h4>
          <ul className="small muted">{s.notAvailable.map((x) => <li key={x}>{tl(x)}</li>)}</ul>
        </>}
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

      <Modal title={tl("New outgoing webhook")} open={whOpen} onClose={() => setWhOpen(false)}
        footer={<><Button onClick={() => setWhOpen(false)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} disabled={!whName.trim() || !whUrl.trim() || whEvents.length === 0} onClick={() => void createWebhook()}>{tl("Create webhook")}</Button></>}>
        <div className="stack">
          <Alert>{act.error}</Alert>
          <Field label="Name" required><input value={whName} maxLength={120} onChange={(e) => setWhName(e.target.value)} placeholder={tl("ERP to WMS sync")} /></Field>
          <Field label="HTTPS URL" required hint="Public HTTPS endpoint (private/localhost addresses are blocked)."><input value={whUrl} maxLength={500} onChange={(e) => setWhUrl(e.target.value)} placeholder="https://hooks.example.com/vornlo" /></Field>
          <fieldset><legend>{tl("Events")}</legend>
            {(eventsList.data ?? []).map((ev) => (
              <label key={ev} className="check"><input type="checkbox" checked={whEvents.includes(ev)}
                onChange={(e) => setWhEvents(e.target.checked ? [...whEvents, ev] : whEvents.filter((x) => x !== ev))} /> <code>{ev}</code></label>
            ))}
          </fieldset>
        </div>
      </Modal>
    </div>
  );
}
