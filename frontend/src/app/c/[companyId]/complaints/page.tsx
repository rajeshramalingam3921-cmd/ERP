"use client";
import Link from "@/components/Link";
import { useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, parseDecimal, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { ComplaintParties, ComplaintParty, ComplaintStatus, QualityComplaint, QualityComplaintList, Severity } from "@/lib/phase2DocTypes";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";
import { ItemSelect, useItems } from "@/components/inventory";

const TONE: Record<ComplaintStatus, "info" | "warn" | "good" | "neutral"> = { Open: "info", Investigating: "warn", Resolved: "good", Cancelled: "neutral" };
const SEV_TONE: Record<Severity, "neutral" | "warn" | "bad"> = { Minor: "neutral", Major: "warn", Critical: "bad" };

export default function ComplaintsPage() {
  const c = useCompany();
  const [status, setStatus] = useState<ComplaintStatus | "">("");
  const [party, setParty] = useState<ComplaintParty | "">("");
  const { data, error, loading, reload } = useApi<QualityComplaintList>(`${c.base}/quality/complaints${qs({ status: status || undefined, party: party || undefined })}`);
  const [editing, setEditing] = useState<QualityComplaint | "new" | null>(null);
  const [viewing, setViewing] = useState<QualityComplaint | null>(null);
  const manage = c.has("quality.manage");
  const refresh = async (updated?: QualityComplaint) => { await reload(); if (updated) setViewing(updated); };

  return (
    <div className="stack">
      <PageHeader title="Complaints" subtitle="Customer complaints about what we supplied, and our complaints against suppliers: investigate, raise a non-conformance for the material, and record the resolution."
        actions={manage && <Button variant="primary" onClick={() => setEditing("new")}>New complaint</Button>} />
      <Alert>{error}</Alert>
      {data && (
        <div className="kpi-row" aria-label="Complaint summary">
          <div className="card stat"><div className="stat-label">Open</div><div className="stat-value">{data.summary.open}</div></div>
          <div className="card stat"><div className="stat-label">Under investigation</div><div className="stat-value">{data.summary.investigating}</div></div>
          <div className="card stat"><div className="stat-label">Critical, not closed</div><div className="stat-value">{data.summary.critical}</div></div>
          <div className="card stat"><div className="stat-label">Resolved (last 90 days)</div><div className="stat-value">{data.summary.resolvedInRange}</div>
            <div className="muted small">{data.summary.averageDaysToResolve !== null ? `${data.summary.averageDaysToResolve} days on average` : "None resolved"}</div></div>
        </div>
      )}
      <div className="filters">
        <Field label="Status"><select aria-label="Status" value={status} onChange={(e) => setStatus(e.target.value as ComplaintStatus | "")}>
          <option value="">Open, and received in the last 90 days</option>{(["Open", "Investigating", "Resolved", "Cancelled"] as const).map((s) => <option key={s} value={s}>{s}</option>)}
        </select></Field>
        <Field label="From"><select aria-label="Party" value={party} onChange={(e) => setParty(e.target.value as ComplaintParty | "")}>
          <option value="">Customers and suppliers</option><option value="Customer">Customer complaints</option><option value="Supplier">Against suppliers</option>
        </select></Field>
      </div>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.rows.length === 0 ? (
          <Empty title="No complaints.">{manage ? "Record one with New complaint." : "Complaints recorded by quality appear here."}</Empty>
        ) : (
          <div className="table-wrap"><table className="table">
            <thead><tr><th>Number</th><th>Received</th><th>From / against</th><th>Title</th><th>Item</th><th>Severity</th><th>Status</th><th>NCR</th><th className="num">Days</th></tr></thead>
            <tbody>{data.rows.map((x) => (
              <tr key={x.id} className="clickable" onClick={() => setViewing(x)}>
                <td>{x.number}</td><td>{date(x.receivedDate)}</td>
                <td>{x.partyName} <Badge>{x.party}</Badge></td><td>{x.title}</td><td>{x.itemCode ?? ""}</td>
                <td><Badge tone={SEV_TONE[x.severity]}>{x.severity}</Badge></td><td><Badge tone={TONE[x.status]}>{x.status}</Badge></td>
                <td>{x.ncrNumber ?? ""}</td><td className="num">{x.daysOpen}</td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      {viewing && <ComplaintDetail x={viewing} manage={manage} onClose={() => setViewing(null)} onChanged={refresh} onEdit={() => { setEditing(viewing); setViewing(null); }} />}
      {editing && <ComplaintForm existing={editing === "new" ? undefined : editing} onClose={() => setEditing(null)} onSaved={async () => { setEditing(null); await reload(); }} />}
    </div>
  );
}

type Step = "investigate" | "resolve" | "cancel" | null;

function ComplaintDetail({ x, manage, onClose, onChanged, onEdit }: {
  x: QualityComplaint; manage: boolean; onClose: () => void; onChanged: (u?: QualityComplaint) => Promise<void>; onEdit: () => void;
}) {
  const c = useCompany();
  const act = useAction();
  const [step, setStep] = useState<Step>(null);
  const [text, setText] = useState("");
  const [resolvedDate, setResolvedDate] = useState(todayIso());
  const active = x.status === "Open" || x.status === "Investigating";
  const post = (path: string, body?: object) => void act.run(async () => {
    const u = await api<QualityComplaint>(`${c.base}/quality/complaints/${x.id}/${path}`, { method: "POST", body: body ?? {} });
    setStep(null); setText(""); await onChanged(u);
  });
  const submit = () => {
    if (!text.trim()) return act.setError(step === "investigate" ? "Record the root cause." : step === "resolve" ? "Record what was done." : "Give the reason.");
    if (step === "investigate") post("investigate", { rootCause: text.trim() });
    else if (step === "resolve") post("resolve", { resolution: text.trim(), resolvedDate });
    else post("cancel", { reason: text.trim() });
  };
  return (
    <Modal open title={`Complaint ${x.number}`} size="lg" onClose={onClose} footer={manage && active && !step ? <>
      <Button onClick={() => { setStep("investigate"); setText(x.rootCause ?? ""); }}>{x.rootCause ? "Update root cause" : "Investigate"}</Button>
      {!x.nonConformanceId && <Button busy={act.busy} onClick={() => post("ncr")}>Raise NCR</Button>}
      <Button variant="primary" disabled={!x.rootCause} title={x.rootCause ? undefined : "Record the root cause first"} onClick={() => { setStep("resolve"); setText(""); }}>Resolve</Button>
      <Button onClick={onEdit}>Edit</Button>
      <Button variant="danger" onClick={() => { setStep("cancel"); setText(""); }}>Cancel complaint</Button>
    </> : undefined}>
      <div className="stack">
        <Alert>{act.error}</Alert>
        <dl className="meta-list">
          <dt>Status</dt><dd><Badge tone={TONE[x.status]}>{x.status}</Badge> <Badge tone={SEV_TONE[x.severity]}>{x.severity}</Badge></dd>
          <dt>{x.party === "Customer" ? "Customer" : "Supplier"}</dt><dd>{x.partyName}</dd>
          <dt>Received</dt><dd>{date(x.receivedDate)}{x.reference && ` · reference ${x.reference}`}</dd>
          <dt>Title</dt><dd>{x.title}</dd>
          {x.description && <><dt>Description</dt><dd>{x.description}</dd></>}
          {x.itemId && <><dt>Item</dt><dd>{x.itemCode} {x.itemName}{x.quantityAffected !== null && ` · ${qtyFmt(x.quantityAffected)} affected`}</dd></>}
          {x.rootCause && <><dt>Root cause</dt><dd>{x.rootCause}</dd></>}
          {x.nonConformanceId && <><dt>Non-conformance</dt><dd><Link href={`${c.path}/ncrs/${x.nonConformanceId}`}>{x.ncrNumber}</Link> · {x.ncrStatus}</dd></>}
          {x.resolution && <><dt>Resolution</dt><dd>{x.resolution} ({date(x.resolvedDate)})</dd></>}
          {x.cancelReason && <><dt>Cancelled</dt><dd>{x.cancelReason}</dd></>}
          <dt>Days open</dt><dd>{x.daysOpen}</dd>
        </dl>
        {step && (
          <div className="card"><div className="card-body stack">
            <Field label={step === "investigate" ? "Root cause found" : step === "resolve" ? "What was done for the complainant" : "Reason for cancelling"}>
              <textarea aria-label={step === "investigate" ? "Root cause" : step === "resolve" ? "Resolution" : "Reason"} value={text} onChange={(e) => setText(e.target.value)} maxLength={step === "cancel" ? 500 : 2000} />
            </Field>
            {step === "resolve" && <Field label="Resolved on"><input type="date" value={resolvedDate} min={x.receivedDate} onChange={(e) => setResolvedDate(e.target.value)} /></Field>}
            <div className="row-actions"><Button onClick={() => setStep(null)}>Back</Button>
              <Button variant={step === "cancel" ? "danger" : "primary"} busy={act.busy} onClick={submit}>{step === "investigate" ? "Save root cause" : step === "resolve" ? "Mark resolved" : "Cancel complaint"}</Button></div>
          </div></div>
        )}
      </div>
    </Modal>
  );
}

function ComplaintForm({ existing, onClose, onSaved }: { existing?: QualityComplaint; onClose: () => void; onSaved: () => Promise<void> }) {
  const c = useCompany();
  const { data: parties } = useApi<ComplaintParties>(`${c.base}/quality/complaints/parties`);
  const { items } = useItems();
  const [branchId, setBranchId] = useState(existing?.branchId ?? defaultBranchId(c.branches));
  const [party, setParty] = useState<ComplaintParty>(existing?.party ?? "Customer");
  const [partyId, setPartyId] = useState(existing?.customerId ?? existing?.supplierId ?? "");
  const [itemId, setItemId] = useState(existing?.itemId ?? "");
  const [reference, setReference] = useState(existing?.reference ?? "");
  const [receivedDate, setReceivedDate] = useState(existing?.receivedDate ?? todayIso());
  const [title, setTitle] = useState(existing?.title ?? "");
  const [description, setDescription] = useState(existing?.description ?? "");
  const [severity, setSeverity] = useState<Severity>(existing?.severity ?? "Major");
  const [qty, setQty] = useState(existing?.quantityAffected !== null && existing?.quantityAffected !== undefined ? String(existing.quantityAffected) : "");
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const choices = party === "Customer" ? parties?.customers ?? [] : parties?.suppliers ?? [];

  const save = () => {
    if (!partyId) return act.setError(party === "Customer" ? "Choose the customer who complained." : "Choose the supplier.");
    if (!title.trim()) return act.setError("Give the complaint a title.");
    const q = qty.trim() === "" ? null : parseDecimal(qty, 3);
    if (qty.trim() !== "" && !q) return act.setError("Quantity affected must be positive (max 3 decimals).");
    void act.run(async () => {
      const body = { branchId, party, customerId: party === "Customer" ? partyId : null, supplierId: party === "Supplier" ? partyId : null, itemId: itemId || null,
        reference: reference.trim() || null, receivedDate, title: title.trim(), description: description.trim() || null, severity, quantityAffected: q };
      if (existing) await api(`${c.base}/quality/complaints/${existing.id}`, { method: "PUT", body });
      else await api(`${c.base}/quality/complaints`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      await onSaved();
    });
  };
  return (
    <Modal open title={existing ? `Edit ${existing.number}` : "New complaint"} size="lg" onClose={onClose}
      footer={<><Button onClick={onClose}>Close</Button><Button variant="primary" busy={act.busy} onClick={save}>Save complaint</Button></>}>
      <Alert>{act.error}</Alert>
      <div className="form-grid">
        <BranchSelect value={branchId} onChange={setBranchId} disabled={!!existing} />
        <Field label="Complaint from"><select aria-label="Complaint from" value={party} onChange={(e) => { setParty(e.target.value as ComplaintParty); setPartyId(""); }}>
          <option value="Customer">A customer</option><option value="Supplier">Us, against a supplier</option></select></Field>
        <Field label={party === "Customer" ? "Customer" : "Supplier"}><select aria-label={party === "Customer" ? "Customer" : "Supplier"} value={partyId} onChange={(e) => setPartyId(e.target.value)}>
          <option value="">— Choose —</option>{choices.map((p) => <option key={p.id} value={p.id}>{p.code} — {p.name}</option>)}</select></Field>
        <Field label="Received on"><input type="date" value={receivedDate} onChange={(e) => setReceivedDate(e.target.value)} /></Field>
        <Field label="Title" wide><input aria-label="Title" value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} /></Field>
        <Field label="Description" wide><textarea value={description} onChange={(e) => setDescription(e.target.value)} maxLength={2000} /></Field>
        <Field label="Item"><ItemSelect ariaLabel="Item" value={itemId} items={items} allowNone onChange={(it) => setItemId(it?.id ?? "")} /></Field>
        <Field label="Quantity affected"><input inputMode="decimal" value={qty} onChange={(e) => setQty(e.target.value)} placeholder="optional" /></Field>
        <Field label="Reference" hint="Invoice, delivery, GRN or batch the complaint is about"><input value={reference} onChange={(e) => setReference(e.target.value)} maxLength={100} /></Field>
        <Field label="Severity"><select aria-label="Severity" value={severity} onChange={(e) => setSeverity(e.target.value as Severity)}>
          {(["Minor", "Major", "Critical"] as const).map((s) => <option key={s}>{s}</option>)}</select></Field>
      </div>
    </Modal>
  );
}
