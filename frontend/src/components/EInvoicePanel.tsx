"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { EInvoiceReadiness, EInvoiceState, GstPortalLog } from "@/lib/types";
import { Alert, Badge, Button, Field, Modal } from "./ui";
import { PORTAL_OPERATION_LABEL } from "./tax";
import { useT } from "@/lib/i18n";

const OUTCOME_TONE: Record<string, "good" | "warn" | "bad" | "neutral"> = { Succeeded: "good", Rejected: "warn", Failed: "bad", NotConfigured: "neutral" };
const OUTCOME_LABEL: Record<string, string> = { Succeeded: "Succeeded", Rejected: "Rejected by portal", Failed: "Failed", NotConfigured: "Not configured" };
const MODES = ["Road", "Rail", "Air", "Ship"] as const;

/**
 * E-invoice (IRN) and e-way bill for a posted sales invoice. Every action goes to the configured GST service provider; numbers are
 * shown only as the provider returned them. Without a provider the server refuses, and the attempt is listed in the log.
 */
export function EInvoicePanel({ invoiceId, posted, onChanged }: { invoiceId: string; posted: boolean; onChanged: () => void }) {
  const tl = useT();
  const c = useCompany();
  const base = `${c.base}/sales-invoices/${invoiceId}`;
  const { data: st, setData: setSt } = useApi<EInvoiceState>(`${base}/einvoice`);
  const { data: ready, reload: reloadReady } = useApi<EInvoiceReadiness>(posted ? `${base}/einvoice/readiness` : null, { written: true });
  const { data: log, reload: reloadLog } = useApi<GstPortalLog[]>(`${base}/einvoice/log`, { written: true });
  const [dialog, setDialog] = useState<null | "cancelIrn" | "ewb" | "cancelEwb">(null);
  const [cancel, setCancel] = useState({ reasonCode: "", remark: "" });
  const [ewb, setEwb] = useState({ mode: "Road", distanceKm: "", transporterId: "", transporterName: "", vehicleNumber: "", transportDocumentNumber: "", transportDocumentDate: "" });
  const act = useAction();
  if (!st) return null;

  const run = (path: string, body: unknown = {}) => act.run(async () => {
    try {
      const r = await api<EInvoiceState>(`${base}/${path}`, { method: "POST", body });
      setSt(r); setDialog(null); onChanged();
    } finally { void reloadLog(); void reloadReady(); }
  });
  const canGenerate = c.has("sales.invoice");
  const canEwb = c.has("sales.deliver") || c.has("sales.invoice");
  const canCancel = c.has("sales.approve");
  const irnActive = st.eInvoiceStatus === "Active";
  const ewbActive = st.ewayBillStatus === "Active";
  const sendEwb = () => {
    const km = Number(ewb.distanceKm);
    if (!Number.isInteger(km) || km < 0) return act.setError(tl("Distance must be a whole number of kilometres."));
    void run("eway-bill/generate", { mode: ewb.mode, distanceKm: km, transporterId: ewb.transporterId.trim() || null, transporterName: ewb.transporterName.trim() || null,
      vehicleNumber: ewb.vehicleNumber.trim() || null, transportDocumentNumber: ewb.transportDocumentNumber.trim() || null, transportDocumentDate: ewb.transportDocumentDate || null });
  };

  return (
    <div className="card no-print">
      <div className="card-head"><h2>{tl("E-invoice & e-way bill")}</h2></div>
      <div className="card-body stack">
        <Alert>{dialog === null && act.error}</Alert>
        {ready && !ready.providerConfigured && <Alert kind="info">{tl("No GST service provider is connected, so IRNs and e-way bills cannot be generated from here yet. Attempts are refused and logged; nothing is simulated.")}</Alert>}
        <dl className="meta-list">
          <dt>{tl("E-invoice")}</dt><dd>{st.eInvoiceStatus === "None" ? <span className="muted">{tl("Not generated")}</span> : <Badge tone={irnActive ? "good" : "neutral"}>{irnActive ? tl("Active") : tl("Cancelled")}</Badge>}</dd>
          {st.irn && <><dt>{tl("IRN")}</dt><dd className="mono small" style={{ wordBreak: "break-all" }}>{st.irn}</dd>
            <dt>{tl("Ack. no. / date")}</dt><dd className="small">{st.irnAckNumber} · {dateTime(st.irnAckDate)}</dd></>}
          {st.irnCancelledAt && <><dt>{tl("IRN cancelled")}</dt><dd className="small">{dateTime(st.irnCancelledAt)}</dd></>}
          <dt>{tl("E-way bill")}</dt><dd>{st.ewayBillStatus === "None" ? <span className="muted">{tl("Not generated")}</span> : <Badge tone={ewbActive ? "good" : "neutral"}>{ewbActive ? tl("Active") : tl("Cancelled")}</Badge>}</dd>
          {st.ewayBillNumber && <><dt>{tl("EWB no.")}</dt><dd className="mono">{st.ewayBillNumber}</dd>
            <dt>{tl("Valid until")}</dt><dd className="small">{st.ewayBillValidUntil ? dateTime(st.ewayBillValidUntil) : "—"}</dd></>}
        </dl>
        {ready && !ready.ready && st.eInvoiceStatus === "None" && <div className="small">
          <strong>{tl("Not ready for e-invoicing:")}</strong>
          <ul style={{ margin: "4px 0", paddingLeft: 18 }}>{ready.issues.map((i) => <li key={i}>{tl(i)}</li>)}</ul>
        </div>}
        <div className="row gap-sm" style={{ flexWrap: "wrap" }}>
          {posted && st.eInvoiceStatus === "None" && canGenerate && <Button variant="primary" busy={act.busy} onClick={() => void run("einvoice/generate")}>{tl("Generate IRN")}</Button>}
          {posted && !ewbActive && canEwb && <Button busy={act.busy} onClick={() => { act.setError(null); setDialog("ewb"); }}>{tl("Generate e-way bill")}</Button>}
          {ewbActive && canCancel && <Button variant="ghost" onClick={() => { act.setError(null); setCancel({ reasonCode: "", remark: "" }); setDialog("cancelEwb"); }}>{tl("Cancel e-way bill")}</Button>}
          {irnActive && canCancel && <Button variant="ghost" disabled={ewbActive} title={ewbActive ? tl("Cancel the e-way bill first") : undefined}
            onClick={() => { act.setError(null); setCancel({ reasonCode: "", remark: "" }); setDialog("cancelIrn"); }}>{tl("Cancel IRN")}</Button>}
        </div>
        {log && log.length > 0 && <details>
          <summary className="small">{tl("Portal attempts ({count})", { count: log.length })}</summary>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("When")}</th><th>{tl("Action")}</th><th>{tl("Outcome")}</th><th>{tl("Provider")}</th><th>{tl("Detail")}</th></tr></thead>
            <tbody>{log.map((l) => (
              <tr key={l.id}><td className="small">{dateTime(l.at)}</td><td>{tl(PORTAL_OPERATION_LABEL[l.operation] ?? l.operation)}</td>
                <td><Badge tone={OUTCOME_TONE[l.outcome]}>{OUTCOME_LABEL[l.outcome] ?? l.outcome}</Badge></td><td className="small">{l.provider}</td>
                <td className="small">{l.reference ?? [l.errorCode, l.message].filter(Boolean).join(": ")}</td></tr>
            ))}</tbody>
          </table></div>
        </details>}
      </div>
      <Modal title={dialog === "cancelIrn" ? tl("Cancel IRN") : tl("Cancel e-way bill")} open={dialog === "cancelIrn" || dialog === "cancelEwb"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} disabled={!cancel.reasonCode.trim() || !cancel.remark.trim()}
          onClick={() => void run(dialog === "cancelIrn" ? "einvoice/cancel" : "eway-bill/cancel", { reasonCode: cancel.reasonCode.trim(), remark: cancel.remark.trim() })}>{tl("Send cancellation")}</Button></>}>
        <Alert>{act.error}</Alert>
        <p className="muted" style={{ marginTop: 0 }}>{tl("The cancellation is sent to the portal through the provider. The portal limits when and why a document can be cancelled.")}</p>
        <div className="form-grid">
          <Field label="Reason code" hint="As the portal / provider defines it."><input value={cancel.reasonCode} maxLength={10} onChange={(e) => setCancel({ ...cancel, reasonCode: e.target.value })} /></Field>
          <Field label="Remark" wide><input value={cancel.remark} maxLength={100} onChange={(e) => setCancel({ ...cancel, remark: e.target.value })} /></Field>
        </div>
      </Modal>
      <Modal title="Generate e-way bill" open={dialog === "ewb"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy} onClick={sendEwb}>{tl("Generate")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Mode"><select value={ewb.mode} onChange={(e) => setEwb({ ...ewb, mode: e.target.value })}>{MODES.map((m) => <option key={m} value={m}>{tl(m)}</option>)}</select></Field>
          <Field label="Distance (km)"><input inputMode="numeric" value={ewb.distanceKm} onChange={(e) => setEwb({ ...ewb, distanceKm: e.target.value.replace(/\D/g, "") })} /></Field>
          <Field label="Vehicle number" hint="Road transport, or give the transporter ID."><input value={ewb.vehicleNumber} maxLength={20} onChange={(e) => setEwb({ ...ewb, vehicleNumber: e.target.value.toUpperCase() })} /></Field>
          <Field label="Transporter ID"><input value={ewb.transporterId} maxLength={15} onChange={(e) => setEwb({ ...ewb, transporterId: e.target.value.toUpperCase() })} /></Field>
          <Field label="Transporter name"><input value={ewb.transporterName} maxLength={100} onChange={(e) => setEwb({ ...ewb, transporterName: e.target.value })} /></Field>
          <Field label="Transport document no." hint="LR / RR / airway bill / bill of lading."><input value={ewb.transportDocumentNumber} maxLength={30} onChange={(e) => setEwb({ ...ewb, transportDocumentNumber: e.target.value })} /></Field>
          <Field label="Transport document date"><input type="date" value={ewb.transportDocumentDate} onChange={(e) => setEwb({ ...ewb, transportDocumentDate: e.target.value })} /></Field>
        </div>
      </Modal>
    </div>
  );
}
