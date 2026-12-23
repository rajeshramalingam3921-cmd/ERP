"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseDecimal, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Rfq, RfqEvaluation, RfqStanding } from "@/lib/types";
import { Alert, Badge, Button, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";

const STANDING: Record<RfqStanding, { label: string; tone: "neutral" | "good" | "warn" | "bad" | "info" }> = {
  Ranked: { label: "Ranked", tone: "good" }, PendingTechnical: { label: "Technical score due", tone: "info" }, Disqualified: { label: "Below technical minimum", tone: "bad" },
  Partial: { label: "Does not cover every line", tone: "warn" }, Expired: { label: "Quotation expired", tone: "warn" }, NoResponse: { label: "No quotation yet", tone: "neutral" },
  Declined: { label: "Declined", tone: "neutral" },
};

type ScoreDraft = { score: string; notes: string; declined: boolean };

export default function RfqPage() {
  const c = useCompany();
  const { id } = useParams<{ id: string }>();
  const rfq = useApi<Rfq>(`${c.base}/rfqs/${id}`);
  const ev = useApi<RfqEvaluation>(rfq.data && rfq.data.status !== "Draft" ? `${c.base}/rfqs/${id}/evaluation` : null);
  const act = useAction();
  const [scores, setScores] = useState<Record<string, ScoreDraft>>({});
  const [award, setAward] = useState<{ supplierId: string; reason: string; orderDate: string } | null>(null);
  const [cancelReason, setCancelReason] = useState("");
  const [printFor, setPrintFor] = useState<string | null>(null);
  const canEdit = c.has("purchase.create");
  const r = rfq.data;

  useEffect(() => {
    if (!r) return;
    setScores(Object.fromEntries(r.suppliers.map((s) => [s.supplierId, { score: s.technicalScore?.toString() ?? "", notes: s.evaluationNotes ?? "", declined: s.declined }])));
  }, [r]);
  useEffect(() => { if (printFor) { window.print(); setPrintFor(null); } }, [printFor]);

  const refresh = async () => { await rfq.reload(); await ev.reload(); };
  const post = (path: string, body: unknown, msg: string) => void act.run(async () => { await api(`${c.base}/rfqs/${id}/${path}`, { method: "POST", body }); await refresh(); }, msg);
  const saveScores = () => void act.run(async () => {
    await api(`${c.base}/rfqs/${id}/evaluation`, { method: "PUT", body: { scores: Object.entries(scores).map(([supplierId, s]) => ({
      supplierId, technicalScore: s.declined || s.score.trim() === "" ? null : parseDecimal(s.score, 2), notes: s.notes || null, declined: s.declined })) } });
    await refresh();
  }, "Scores saved.");
  const badScore = Object.values(scores).some((s) => !s.declined && s.score.trim() !== "" && (parseDecimal(s.score, 2) === null || (parseDecimal(s.score, 2) ?? 0) > 100));

  if (rfq.loading && !r) return <Loading />;
  if (!r) return <Alert>{rfq.error}</Alert>;
  const best = ev.data?.bestSupplierId;
  const printing = r.suppliers.find((s) => s.supplierId === printFor);
  return (
    <>
      <div className="no-print">
        <PageHeader title={`RFQ ${r.number ?? "(draft)"}`} subtitle={`Requisition ${r.requisitionNumber} · quotes due ${date(r.responseDueDate)} · technical ${r.technicalWeight}% / price ${100 - r.technicalWeight}%`} />
        <div className="toolbar">
          <StatusBadge status={r.status} />
          {canEdit && r.status === "Draft" && <Button variant="primary" busy={act.busy} onClick={() => post("issue", undefined, "RFQ issued.")}>Issue</Button>}
          {canEdit && (r.status === "Draft" || r.status === "Issued") && (
            <>
              <input aria-label="Cancel reason" placeholder="Reason to cancel" value={cancelReason} maxLength={500} onChange={(e) => setCancelReason(e.target.value)} />
              <Button variant="danger" disabled={!cancelReason.trim()} busy={act.busy} onClick={() => post("cancel", { reason: cancelReason }, "RFQ cancelled.")}>Cancel RFQ</Button>
            </>
          )}
          <Link href={`${c.path}/supplier-quotations`}>Record a supplier quotation →</Link>
        </div>
        <Alert>{act.error}</Alert>
        <Alert kind="success">{act.notice}</Alert>
        {r.awardReason && <Alert kind="info">Award reason: {r.awardReason}</Alert>}
        {r.cancelReason && <Alert kind="info">Cancelled: {r.cancelReason}</Alert>}

        <div className="grid grid-2">
          <div className="card"><div className="card-body">
            <h3>Items</h3>
            <table><thead><tr><th>#</th><th>Description</th><th className="num">Quantity</th></tr></thead>
              <tbody>{r.lines.map((l) => <tr key={l.lineNo}><td>{l.lineNo}</td><td>{l.description}</td><td className="num">{qtyFmt(l.quantity)} {l.uom}</td></tr>)}</tbody></table>
            {r.terms && <p className="small">Terms: {r.terms}</p>}
          </div></div>
          <div className="card"><div className="card-body">
            <h3>Invited suppliers</h3>
            <table><tbody>{r.suppliers.map((s) => (
              <tr key={s.supplierId}><td>{s.code} · {s.name}<div className="muted small">{s.email ?? ""}</div></td>
                <td className="actions">{r.status !== "Draft" && <Button variant="ghost" onClick={() => setPrintFor(s.supplierId)}>Print RFQ</Button>}</td></tr>))}</tbody></table>
          </div></div>
        </div>

        {ev.data && (
          <div className="card"><div className="table-wrap"><table data-testid="rfq-evaluation">
            <thead><tr><th>Rank</th><th>Supplier</th><th>Quotation</th><th className="num">Taxable value</th><th className="num">Delivery days</th>
              <th className="num">Technical (0–100)</th><th className="num">Price score</th><th className="num">Weighted</th><th>Standing</th><th>Notes</th><th></th></tr></thead>
            <tbody>{ev.data.rows.map((row) => {
              const s = scores[row.supplierId] ?? { score: "", notes: "", declined: false };
              const editable = canEdit && r.status === "Issued";
              const set = (p: Partial<ScoreDraft>) => setScores((x) => ({ ...x, [row.supplierId]: { ...s, ...p } }));
              return (
                <tr key={row.supplierId} data-testid={`eval-${row.supplierName}`}>
                  <td>{row.rank ?? "—"}{row.supplierId === best && " ★"}</td>
                  <td>{row.supplierName}</td>
                  <td>{row.quotationNumber ? <>{row.quotationNumber}<div className="muted small">{date(row.quotationDate!)}{row.late && " · late"}</div></> : "—"}</td>
                  <td className="num">{row.taxableAmount === null ? "—" : money(row.taxableAmount)}</td>
                  <td className="num">{row.maxDeliveryDays ?? "—"}</td>
                  <td className="num">{editable ? <input aria-label={`${row.supplierName} technical score`} inputMode="decimal" size={5} value={s.score} disabled={s.declined}
                    onChange={(e) => set({ score: e.target.value })} /> : row.technicalScore ?? "—"}</td>
                  <td className="num">{row.commercialScore ?? "—"}</td>
                  <td className="num"><strong>{row.weightedScore ?? "—"}</strong></td>
                  <td><Badge tone={STANDING[row.standing].tone}>{STANDING[row.standing].label}</Badge></td>
                  <td>{editable ? (
                    <>
                      <input aria-label={`${row.supplierName} notes`} value={s.notes} maxLength={1000} onChange={(e) => set({ notes: e.target.value })} />
                      <label className="check small"><input type="checkbox" checked={s.declined} onChange={(e) => set({ declined: e.target.checked })} /> Declined</label>
                    </>) : row.evaluationNotes ?? ""}</td>
                  <td className="actions">{editable && row.standing === "Ranked" && <Button variant="secondary" onClick={() => setAward({ supplierId: row.supplierId, reason: "", orderDate: todayIso() })}>Award…</Button>}</td>
                </tr>
              );
            })}</tbody>
          </table></div>
          {canEdit && r.status === "Issued" && <div className="card-body"><Button busy={act.busy} disabled={badScore} onClick={saveScores}>Save scores</Button></div>}
          </div>
        )}

        {award && (
          <div className="card"><div className="card-body">
            <h3>Award to {ev.data?.rows.find((x) => x.supplierId === award.supplierId)?.supplierName}</h3>
            <div className="form-grid">
              <Field label="Order date"><input type="date" value={award.orderDate} onChange={(e) => setAward({ ...award, orderDate: e.target.value })} /></Field>
              <Field label="Reason" hint={award.supplierId === best ? "Optional for the best-ranked supplier" : "Required: this supplier is not ranked first"}>
                <input aria-label="Award reason" value={award.reason} maxLength={500} onChange={(e) => setAward({ ...award, reason: e.target.value })} /></Field>
            </div>
            <Button variant="primary" busy={act.busy} disabled={award.supplierId !== best && !award.reason.trim()}
              onClick={() => { post("award", { supplierId: award.supplierId, orderDate: award.orderDate, reason: award.reason || null }, "Awarded: a draft purchase order was raised."); setAward(null); }}>
              Award and raise draft order</Button>
            <Button variant="ghost" onClick={() => setAward(null)}>Close</Button>
          </div></div>
        )}
      </div>

      {printing && (
        <div className="print-only">
          <h2>{c.company.legalName || c.company.name}</h2>
          {c.company.address && <p>{c.company.address}</p>}
          {c.company.gstin && <p>GSTIN {c.company.gstin}</p>}
          <h3>Request for quotation {r.number}</h3>
          <p>Date {date(r.rfqDate)} · Please quote by <strong>{date(r.responseDueDate)}</strong>{r.requiredBy && <> · Required by {date(r.requiredBy)}</>}</p>
          <p>To: <strong>{printing.name}</strong>{printing.address && <><br />{printing.address}</>}{printing.gstin && <><br />GSTIN {printing.gstin}</>}</p>
          <table><thead><tr><th>#</th><th>Description</th><th>Quantity</th><th>Unit</th><th>Rate</th><th>GST %</th><th>Delivery (days)</th></tr></thead>
            <tbody>{r.lines.map((l) => <tr key={l.lineNo}><td>{l.lineNo}</td><td>{l.description}</td><td>{qtyFmt(l.quantity)}</td><td>{l.uom}</td><td></td><td></td><td></td></tr>)}</tbody></table>
          {r.terms && <p>Terms: {r.terms}</p>}
          <p>Please state the validity of your quotation, payment terms and delivery period. Quote reference {r.number} on your reply.</p>
        </div>
      )}
    </>
  );
}
