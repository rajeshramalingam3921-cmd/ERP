"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Paged, Requisition, Rfq, Supplier } from "@/lib/types";
import { Alert, Button, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

const addDays = (iso: string, n: number) => { const d = new Date(`${iso}T00:00:00Z`); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); };

/** Requests for quotation: send an approved requisition to several suppliers, then score their quotations. */
export default function RfqsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { data, error, loading } = useApi<Rfq[]>(`${c.base}/rfqs`);
  const canCreate = c.has("purchase.create");
  const reqs = useApi<Paged<Requisition>>(canCreate ? `${c.base}/purchase-requisitions?status=Approved&pageSize=100` : null);
  const sups = useApi<Paged<Supplier>>(canCreate ? `${c.base}/suppliers?pageSize=200` : null);
  const [requisitionId, setRequisitionId] = useState("");
  const [rfqDate, setRfqDate] = useState(todayIso());
  const [due, setDue] = useState(addDays(todayIso(), 7));
  const [weight, setWeight] = useState("40");
  const [minimum, setMinimum] = useState("60");
  const [terms, setTerms] = useState("");
  const [picked, setPicked] = useState<string[]>([]);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const w = parseDecimal(weight, 2); const m = parseDecimal(minimum, 2);

  const create = () => void act.run(async () => {
    const r = await api<Rfq>(`${c.base}/rfqs`, { method: "POST", headers: { "Idempotency-Key": key.current },
      body: { requisitionId, rfqDate, responseDueDate: due, technicalWeight: w, minimumTechnicalScore: m, terms: terms || null, supplierIds: picked } });
    router.push(`${c.path}/rfqs/${r.id}`);
  });

  return (
    <>
      <PageHeader title="Requests for quotation" subtitle="Invite several suppliers to quote for an approved requisition" />
      <p className="muted small">
        {tl("Issue the RFQ, print or send each supplier its copy, and record their answers as supplier quotations against the requisition. Score each bidder technically; price is scored against the lowest qualified bid. Awarding selects the winning quotation and raises a draft purchase order, which goes through the normal order approval. Awarding to anyone other than the best-ranked bidder needs a written reason.")}
      </p>
      {canCreate && (
        <div className="card"><div className="card-body">
          <div className="form-grid">
            <Field label="Requisition"><select aria-label={tl("Requisition")} value={requisitionId} onChange={(e) => setRequisitionId(e.target.value)}>
              <option value="">{tl("Choose…")}</option>{(reqs.data?.items ?? []).map((r) => <option key={r.id} value={r.id}>{r.number} · {date(r.requisitionDate)}</option>)}</select></Field>
            <Field label="RFQ date"><input type="date" value={rfqDate} onChange={(e) => setRfqDate(e.target.value)} /></Field>
            <Field label="Quotes due by"><input type="date" value={due} onChange={(e) => setDue(e.target.value)} /></Field>
            <Field label="Technical weight %" hint="Price gets the rest"><input inputMode="decimal" value={weight} onChange={(e) => setWeight(e.target.value)} /></Field>
            <Field label="Minimum technical score"><input inputMode="decimal" value={minimum} onChange={(e) => setMinimum(e.target.value)} /></Field>
            <Field label="Terms"><input value={terms} maxLength={2000} onChange={(e) => setTerms(e.target.value)} /></Field>
          </div>
          <fieldset className="field">
            <legend>{tl("Suppliers to invite")}</legend>
            <div className="checks" data-testid="rfq-suppliers">{(sups.data?.items ?? []).filter((s) => s.isActive).map((s) => (
              <label key={s.id} className="check"><input type="checkbox" checked={picked.includes(s.id)}
                onChange={(e) => setPicked((p) => e.target.checked ? [...p, s.id] : p.filter((x) => x !== s.id))} /> {s.code} · {s.name}</label>))}</div>
          </fieldset>
          <Alert>{act.error}</Alert>
          <Button variant="primary" busy={act.busy} disabled={!requisitionId || picked.length === 0 || w === null || m === null || w > 100 || m > 100} onClick={create}>{tl("Create RFQ")}</Button>
        </div></div>
      )}
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table data-testid="rfqs">
          <thead><tr><th>{tl("Number")}</th><th>{tl("Requisition")}</th><th>{tl("Date")}</th><th>{tl("Due")}</th><th className="num">{tl("Suppliers")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>{(data ?? []).length === 0 ? <tr><td colSpan={6} className="muted">{tl("No RFQs yet.")}</td></tr> : (data ?? []).map((r) => (
            <tr key={r.id}>
              <td><Link className="mono" href={`${c.path}/rfqs/${r.id}`}>{r.number ?? tl("Draft")}</Link></td><td>{r.requisitionNumber}</td>
              <td>{date(r.rfqDate)}</td><td>{date(r.responseDueDate)}</td><td className="num">{r.suppliers.length}</td><td><StatusBadge status={r.status} /></td>
            </tr>))}</tbody>
        </table></div></div>
      )}
    </>
  );
}
