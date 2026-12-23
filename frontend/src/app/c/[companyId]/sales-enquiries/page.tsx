"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseDecimal, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { ENQUIRY_SOURCES, type EnquiryStatus, type SalesEnquiry, type SalesEnquiryList } from "@/lib/phase2DocTypes";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";
import { CustomerSelect, SalespersonSelect, useCustomers, useSalespersons } from "@/components/sales";
import { ItemSelect, useItems } from "@/components/inventory";
import { SalesDocForm } from "@/components/SalesDocForm";
import { useT } from "@/lib/i18n";

const TONE: Record<EnquiryStatus, "info" | "good" | "bad" | "neutral"> = { Open: "info", Quoted: "good", Lost: "bad", Cancelled: "neutral" };
type LineRow = { key: number; itemId: string; description: string; quantity: string; uom: string; targetRate: string };
let lk = 0;
const blankLine = (): LineRow => ({ key: ++lk, itemId: "", description: "", quantity: "", uom: "NOS", targetRate: "" });

export default function SalesEnquiriesPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState<EnquiryStatus | "">("Open");
  const [search, setSearch] = useState("");
  const { data, error, loading, reload } = useApi<SalesEnquiryList>(`${c.base}/sales-enquiries${qs({ status: status || undefined, q: search.trim() || undefined })}`);
  const [editing, setEditing] = useState<SalesEnquiry | "new" | null>(null);
  const [viewing, setViewing] = useState<SalesEnquiry | null>(null);
  const [quoting, setQuoting] = useState<SalesEnquiry | null>(null);
  const [closing, setClosing] = useState<{ e: SalesEnquiry; to: "lost" | "cancel" } | null>(null);
  const canCreate = c.has("sales.create");

  return (
    <div className="stack">
      <PageHeader title="Sales Enquiries" subtitle="Requests for prices from customers and prospects, before a quotation. Prepare quotation turns an enquiry into a draft quotation and links the two."
        actions={canCreate && <Button variant="primary" onClick={() => setEditing("new")}>{tl("New enquiry")}</Button>} />
      <Alert>{error}</Alert>
      {data && (
        <div className="kpi-row" aria-label={tl("Enquiry summary")}>
          <div className="card stat"><div className="stat-label">{tl("Open enquiries")}</div><div className="stat-value">{data.summary.open}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Past required-by date")}</div><div className="stat-value">{data.summary.overdue}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Quoted")}</div><div className="stat-value">{data.summary.quoted}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Lost")}</div><div className="stat-value">{data.summary.lost}</div></div>
        </div>
      )}
      <div className="filters">
        <Field label="Status"><select aria-label={tl("Status")} value={status} onChange={(e) => setStatus(e.target.value as EnquiryStatus | "")}>
          <option value="">{tl("All")}</option>{(["Open", "Quoted", "Lost", "Cancelled"] as const).map((s) => <option key={s} value={s}>{tl(s)}</option>)}
        </select></Field>
        <Field label="Search"><input aria-label={tl("Search enquiries")} value={search} onChange={(e) => setSearch(e.target.value)} placeholder={tl("Number, subject or prospect")} maxLength={100} /></Field>
      </div>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.rows.length === 0 ? (
          <Empty title="No enquiries.">{canCreate ? tl("Record a customer's request for prices with New enquiry.") : tl("Enquiries recorded by the sales team appear here.")}</Empty>
        ) : (
          <div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Number")}</th><th>{tl("Date")}</th><th>{tl("Customer / prospect")}</th><th>{tl("Subject")}</th><th>{tl("Source")}</th><th>{tl("Required by")}</th><th>{tl("Status")}</th><th>{tl("Quotation")}</th></tr></thead>
            <tbody>{data.rows.map((e) => (
              <tr key={e.id} className="clickable" onClick={() => setViewing(e)}>
                <td>{e.number}</td><td>{date(e.enquiryDate)}</td>
                <td>{e.customerName ?? <>{e.prospectName} <Badge>{tl("Prospect")}</Badge></>}</td>
                <td>{e.subject}</td><td>{tl(e.source)}</td>
                <td>{date(e.requiredBy)}{e.overdue && <> <Badge tone="warn">{tl("Overdue")}</Badge></>}</td>
                <td><Badge tone={TONE[e.status]}>{e.status}</Badge></td>
                <td>{e.quotationNumber ?? ""}</td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </div>

      {viewing && <EnquiryDetail e={viewing} onClose={() => setViewing(null)} canCreate={canCreate}
        onEdit={() => { setEditing(viewing); setViewing(null); }} onQuote={() => { setQuoting(viewing); setViewing(null); }}
        onClose2={(to) => { setClosing({ e: viewing, to }); setViewing(null); }} />}
      {editing && <EnquiryForm existing={editing === "new" ? undefined : editing} onClose={() => setEditing(null)} onSaved={async () => { setEditing(null); await reload(); }} />}
      {quoting && (
        <Modal open title={tl("Prepare quotation from {number}", { number: quoting.number })} size="lg" onClose={() => setQuoting(null)}>
          {!quoting.customerId && <Alert kind="info">{tl("This enquiry is from a prospect. Choose the customer the quotation is for — set the prospect up as a customer first if needed.")}</Alert>}
          <SalesDocForm kind="quotation" enquiry={quoting} onSaved={(id) => router.push(`${c.path}/quotations/${id}`)} />
        </Modal>
      )}
      {closing && <CloseModal e={closing.e} to={closing.to} onClose={() => setClosing(null)} onDone={async () => { setClosing(null); await reload(); }} />}
    </div>
  );
}

function EnquiryDetail({ e, onClose, canCreate, onEdit, onQuote, onClose2 }: {
  e: SalesEnquiry; onClose: () => void; canCreate: boolean; onEdit: () => void; onQuote: () => void; onClose2: (to: "lost" | "cancel") => void;
}) {
  const tl = useT();
  const c = useCompany();
  const open = e.status === "Open" && canCreate;
  return (
    <Modal open title={tl("Enquiry {number}", { number: e.number })} size="lg" onClose={onClose} footer={open ? <>
      <Button variant="primary" onClick={onQuote}>{tl("Prepare quotation")}</Button>
      <Button onClick={onEdit}>{tl("Edit")}</Button>
      <Button onClick={() => onClose2("lost")}>{tl("Mark lost")}</Button>
      <Button variant="danger" onClick={() => onClose2("cancel")}>{tl("Cancel enquiry")}</Button>
    </> : undefined}>
      <div className="stack">
        <dl className="meta-list">
          <dt>{tl("Status")}</dt><dd><Badge tone={TONE[e.status]}>{e.status}</Badge>{e.closeReason && <span className="muted small"> — {e.closeReason}</span>}</dd>
          <dt>{e.customerId ? tl("Customer") : tl("Prospect")}</dt><dd>{e.customerName ?? e.prospectName}</dd>
          {(e.contactName || e.contactPhone || e.contactEmail) && <><dt>{tl("Contact")}</dt><dd>{[e.contactName, e.contactPhone, e.contactEmail].filter(Boolean).join(" · ")}</dd></>}
          <dt>{tl("Subject")}</dt><dd>{e.subject}</dd>
          <dt>{tl("Received")}</dt><dd>{date(e.enquiryDate)} · {tl(e.source)}</dd>
          {e.requiredBy && <><dt>{tl("Required by")}</dt><dd>{date(e.requiredBy)}</dd></>}
          {e.salespersonName && <><dt>{tl("Salesperson")}</dt><dd>{e.salespersonName}</dd></>}
          {e.quotationId && <><dt>{tl("Quotation")}</dt><dd><Link href={`${c.path}/quotations/${e.quotationId}`}>{e.quotationNumber}</Link> · {e.quotationStatus} · ₹{money(e.quotationTotal)}</dd></>}
          {e.notes && <><dt>{tl("Notes")}</dt><dd>{e.notes}</dd></>}
        </dl>
        <div className="table-wrap"><table className="table">
          <thead><tr><th>#</th><th>{tl("Item")}</th><th>{tl("Description")}</th><th className="num">{tl("Qty")}</th><th>{tl("UoM")}</th><th className="num">{tl("Target rate")}</th></tr></thead>
          <tbody>{e.lines.map((l) => <tr key={l.id}><td>{l.lineNo}</td><td>{l.itemCode ?? "—"}</td><td>{l.description}</td><td className="num">{qtyFmt(l.quantity)}</td><td>{l.uom}</td><td className="num">{money(l.targetRate)}</td></tr>)}</tbody>
        </table></div>
      </div>
    </Modal>
  );
}

function EnquiryForm({ existing, onClose, onSaved }: { existing?: SalesEnquiry; onClose: () => void; onSaved: () => Promise<void> }) {
  const tl = useT();
  const c = useCompany();
  const { customers } = useCustomers();
  const { salespersons } = useSalespersons();
  const { items } = useItems();
  const [branchId, setBranchId] = useState(existing?.branchId ?? defaultBranchId(c.branches));
  const [enquiryDate, setEnquiryDate] = useState(existing?.enquiryDate ?? todayIso());
  const [isProspect, setIsProspect] = useState(existing ? !existing.customerId : false);
  const [customerId, setCustomerId] = useState(existing?.customerId ?? "");
  const [prospectName, setProspectName] = useState(existing?.prospectName ?? "");
  const [contactName, setContactName] = useState(existing?.contactName ?? "");
  const [contactPhone, setContactPhone] = useState(existing?.contactPhone ?? "");
  const [contactEmail, setContactEmail] = useState(existing?.contactEmail ?? "");
  const [source, setSource] = useState(existing?.source ?? "Phone");
  const [subject, setSubject] = useState(existing?.subject ?? "");
  const [requiredBy, setRequiredBy] = useState(existing?.requiredBy ?? "");
  const [salespersonId, setSalespersonId] = useState(existing?.salespersonId ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const [lines, setLines] = useState<LineRow[]>(existing ? existing.lines.map((l) => ({ key: ++lk, itemId: l.itemId ?? "", description: l.description,
    quantity: String(l.quantity), uom: l.uom, targetRate: l.targetRate !== null ? String(l.targetRate) : "" })) : [blankLine()]);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const upd = (k: number, p: Partial<LineRow>) => setLines((ls) => ls.map((l) => (l.key === k ? { ...l, ...p } : l)));

  const save = () => {
    if (!isProspect && !customerId) return act.setError(tl("Choose the customer, or tick Prospect and give the name."));
    if (isProspect && !prospectName.trim()) return act.setError(tl("Give the prospect's name."));
    if (!subject.trim()) return act.setError(tl("Give the enquiry a subject."));
    const parsed = lines.map((l) => ({ q: parseDecimal(l.quantity, 3), r: l.targetRate.trim() === "" ? null : parseDecimal(l.targetRate, 4) }));
    for (const [i, l] of lines.entries()) {
      if (!l.itemId && !l.description.trim()) return act.setError(tl("Line {n}: choose an item or describe what is wanted.", { n: i + 1 }));
      if (!parsed[i].q) return act.setError(tl("Line {n}: quantity must be positive (max 3 decimals).", { n: i + 1 }));
      if (l.targetRate.trim() !== "" && parsed[i].r === null) return act.setError(tl("Line {n}: target rate is not a valid amount.", { n: i + 1 }));
    }
    void act.run(async () => {
      const body = {
        branchId, enquiryDate, customerId: isProspect ? null : customerId, prospectName: isProspect ? prospectName.trim() : null,
        contactName: contactName.trim() || null, contactPhone: contactPhone.trim() || null, contactEmail: contactEmail.trim() || null, source, subject: subject.trim(),
        requiredBy: requiredBy || null, salespersonId: salespersonId || null, notes: notes.trim() || null,
        lines: lines.map((l, i) => ({ itemId: l.itemId || null, description: l.description.trim() || null, quantity: parsed[i].q, uom: l.uom.trim() || null, targetRate: parsed[i].r })),
      };
      if (existing) await api(`${c.base}/sales-enquiries/${existing.id}`, { method: "PUT", body });
      else await api(`${c.base}/sales-enquiries`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      await onSaved();
    });
  };

  return (
    <Modal open title={existing ? tl("Edit enquiry {number}", { number: existing.number }) : tl("New enquiry")} size="lg" onClose={onClose}
      footer={<><Button onClick={onClose}>{tl("Close")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save enquiry")}</Button></>}>
      <div className="stack">
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <BranchSelect value={branchId} onChange={setBranchId} disabled={!!existing} />
          <Field label="Enquiry date"><input type="date" value={enquiryDate} onChange={(e) => setEnquiryDate(e.target.value)} /></Field>
          <Field label="Prospect (not yet a customer)"><input type="checkbox" aria-label={tl("Prospect")} checked={isProspect} onChange={(e) => setIsProspect(e.target.checked)} /></Field>
          {isProspect
            ? <Field label="Prospect name"><input aria-label={tl("Prospect name")} value={prospectName} onChange={(e) => setProspectName(e.target.value)} maxLength={200} /></Field>
            : <CustomerSelect value={customerId} onChange={setCustomerId} customers={customers} />}
          <Field label="Contact person"><input value={contactName} onChange={(e) => setContactName(e.target.value)} maxLength={100} /></Field>
          <Field label="Phone"><input value={contactPhone} onChange={(e) => setContactPhone(e.target.value)} maxLength={30} inputMode="tel" /></Field>
          <Field label="E-mail"><input type="email" value={contactEmail} onChange={(e) => setContactEmail(e.target.value)} maxLength={150} /></Field>
          <Field label="Source"><select aria-label={tl("Source")} value={source} onChange={(e) => setSource(e.target.value)}>{ENQUIRY_SOURCES.map((s) => <option key={s} value={s}>{tl(s)}</option>)}</select></Field>
          <Field label="Subject" wide><input aria-label={tl("Subject")} value={subject} onChange={(e) => setSubject(e.target.value)} maxLength={200} /></Field>
          <Field label="Required by"><input type="date" value={requiredBy} min={enquiryDate} onChange={(e) => setRequiredBy(e.target.value)} /></Field>
          <SalespersonSelect value={salespersonId} onChange={setSalespersonId} salespersons={salespersons} />
          <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={2000} /></Field>
        </div>
        <div className="table-wrap"><table className="lines-table">
          <thead><tr><th>#</th><th style={{ minWidth: 170 }}>{tl("Item")}</th><th style={{ minWidth: 200 }}>{tl("Description")}</th><th className="num">{tl("Qty")}</th><th>{tl("UoM")}</th><th className="num">{tl("Target rate")}</th><th /></tr></thead>
          <tbody>{lines.map((l, i) => (
            <tr key={l.key}>
              <td className="muted">{i + 1}</td>
              <td><ItemSelect ariaLabel={tl("Line {n} item", { n: i + 1 })} value={l.itemId} items={items} allowNone
                onChange={(it) => upd(l.key, it ? { itemId: it.id, description: l.description || it.name, uom: it.unitCode } : { itemId: "" })} /></td>
              <td><input aria-label={tl("Line {n} description", { n: i + 1 })} value={l.description} onChange={(e) => upd(l.key, { description: e.target.value })} maxLength={500} /></td>
              <td className="amount"><input aria-label={tl("Line {n} quantity", { n: i + 1 })} inputMode="decimal" value={l.quantity} onChange={(e) => upd(l.key, { quantity: e.target.value })} /></td>
              <td style={{ width: 80 }}><input aria-label={tl("Line {n} unit", { n: i + 1 })} value={l.uom} onChange={(e) => upd(l.key, { uom: e.target.value })} maxLength={20} /></td>
              <td className="amount"><input aria-label={tl("Line {n} target rate", { n: i + 1 })} inputMode="decimal" value={l.targetRate} onChange={(e) => upd(l.key, { targetRate: e.target.value })} placeholder={tl("optional")} /></td>
              <td><button className="icon-btn" aria-label={tl("Remove line {n}", { n: i + 1 })} disabled={lines.length <= 1} onClick={() => setLines(lines.filter((x) => x.key !== l.key))}>✕</button></td>
            </tr>
          ))}</tbody>
        </table></div>
        <div><Button variant="ghost" onClick={() => setLines([...lines, blankLine()])}>{tl("+ Add line")}</Button></div>
      </div>
    </Modal>
  );
}

function CloseModal({ e, to, onClose, onDone }: { e: SalesEnquiry; to: "lost" | "cancel"; onClose: () => void; onDone: () => Promise<void> }) {
  const tl = useT();
  const c = useCompany();
  const [reason, setReason] = useState("");
  const act = useAction();
  const go = () => {
    if (!reason.trim()) return act.setError(tl("Give the reason."));
    void act.run(async () => { await api(`${c.base}/sales-enquiries/${e.id}/${to}`, { method: "POST", body: { reason: reason.trim() } }); await onDone(); });
  };
  return (
    <Modal open title={to === "lost" ? tl("Mark {number} lost", { number: e.number }) : tl("Cancel {number}", { number: e.number })} onClose={onClose}
      footer={<><Button onClick={onClose}>{tl("Back")}</Button><Button variant={to === "lost" ? "primary" : "danger"} busy={act.busy} onClick={go}>{to === "lost" ? tl("Mark lost") : tl("Cancel enquiry")}</Button></>}>
      <Alert>{act.error}</Alert>
      <Field label={to === "lost" ? tl("Why was it lost?") : tl("Why cancel?")}><textarea aria-label={tl("Reason")} value={reason} onChange={(ev) => setReason(ev.target.value)} maxLength={500} /></Field>
    </Modal>
  );
}
