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
import { rich, usePrintInEnglish, useT } from "@/lib/i18n";

const STANDING: Record<RfqStanding, { label: string; tone: "neutral" | "good" | "warn" | "bad" | "info" }> = {
  Ranked: { label: "Ranked", tone: "good" }, PendingTechnical: { label: "Technical score due", tone: "info" }, Disqualified: { label: "Below technical minimum", tone: "bad" },
  Partial: { label: "Does not cover every line", tone: "warn" }, Expired: { label: "Quotation expired", tone: "warn" }, NoResponse: { label: "No quotation yet", tone: "neutral" },
  Declined: { label: "Declined", tone: "neutral" },
};

type ScoreDraft = { score: string; notes: string; declined: boolean };

export default function RfqPage() {
  const tl = useT();
  usePrintInEnglish();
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
  useEffect(() => {
    if (!printFor) return;
    // After this render, not during it: the page switches to English for the print-out (usePrintInEnglish).
    const timer = setTimeout(() => { window.print(); setPrintFor(null); });
    return () => clearTimeout(timer);
  }, [printFor]);

  const refresh = async () => { await rfq.reload(); await ev.reload(); };
  const post = (path: string, body: unknown, msg: string) => void act.run(async () => { await api(`${c.base}/rfqs/${id}/${path}`, { method: "POST", body }); await refresh(); }, msg);
  const saveScores = () => void act.run(async () => {
    await api(`${c.base}/rfqs/${id}/evaluation`, { method: "PUT", body: { scores: Object.entries(scores).map(([supplierId, s]) => ({
      supplierId, technicalScore: s.declined || s.score.trim() === "" ? null : parseDecimal(s.score, 2), notes: s.notes || null, declined: s.declined })) } });
    await refresh();
  }, tl("Scores saved."));
  const badScore = Object.values(scores).some((s) => !s.declined && s.score.trim() !== "" && (parseDecimal(s.score, 2) === null || (parseDecimal(s.score, 2) ?? 0) > 100));

  if (rfq.loading && !r) return <Loading />;
  if (!r) return <Alert>{rfq.error}</Alert>;
  const best = ev.data?.bestSupplierId;
  const printing = r.suppliers.find((s) => s.supplierId === printFor);
  return (
    <>
      <div className="no-print">
        <PageHeader title={r.number ?? tl("RFQ (draft)")} subtitle={tl("Requisition {number} · quotes due {date} · technical {technical}% / price {price}%", { number: r.requisitionNumber, date: date(r.responseDueDate), technical: r.technicalWeight, price: 100 - r.technicalWeight })} />
        <div className="toolbar">
          <StatusBadge status={r.status} />
          {canEdit && r.status === "Draft" && <Button variant="primary" busy={act.busy} onClick={() => post("issue", undefined, tl("RFQ issued."))}>{tl("Issue")}</Button>}
          {canEdit && (r.status === "Draft" || r.status === "Issued") && (
            <>
              <input aria-label={tl("Cancel reason")} placeholder={tl("Reason to cancel")} value={cancelReason} maxLength={500} onChange={(e) => setCancelReason(e.target.value)} />
              <Button variant="danger" disabled={!cancelReason.trim()} busy={act.busy} onClick={() => post("cancel", { reason: cancelReason }, tl("RFQ cancelled."))}>{tl("Cancel RFQ")}</Button>
            </>
          )}
          {r.status !== "Draft" && <Link href={`${c.path}/supplier-quotations/compare/${r.requisitionId}`}>{tl("Supplier quotations")}</Link>}
          {canEdit && r.status === "Issued" && <Link href={`${c.path}/supplier-quotations/new?requisition=${r.requisitionId}`}>{tl("Record a supplier quotation →")}</Link>}
        </div>
        <Alert>{act.error}</Alert>
        <Alert kind="success">{act.notice}</Alert>
        {r.awardReason && <Alert kind="info">{tl("Award reason: {reason}", { reason: r.awardReason })}</Alert>}
        {r.cancelReason && <Alert kind="info">{tl("Cancelled:")}{" "}{r.cancelReason}</Alert>}

        <div className="grid grid-2">
          <div className="card"><div className="card-body">
            <h3>{tl("Items")}</h3>
            <table><thead><tr><th>#</th><th>{tl("Description")}</th><th className="num">{tl("Quantity")}</th></tr></thead>
              <tbody>{r.lines.map((l) => <tr key={l.lineNo}><td>{l.lineNo}</td><td>{l.description}</td><td className="num">{qtyFmt(l.quantity)} {l.uom}</td></tr>)}</tbody></table>
            {r.terms && <p className="small">{tl("Terms:")}{" "}{r.terms}</p>}
          </div></div>
          <div className="card"><div className="card-body">
            <h3>{tl("Invited suppliers")}</h3>
            <table><tbody>{r.suppliers.map((s) => (
              <tr key={s.supplierId}><td>{s.code} · {s.name}<div className="muted small">{s.email ?? ""}</div></td>
                <td className="actions">{r.status !== "Draft" && <Button variant="ghost" onClick={() => setPrintFor(s.supplierId)}>{tl("Print RFQ")}</Button>}</td></tr>))}</tbody></table>
          </div></div>
        </div>

        {ev.data && (
          <div className="card"><div className="table-wrap"><table data-testid="rfq-evaluation">
            <thead><tr><th>{tl("Rank")}</th><th>{tl("Supplier")}</th><th>{tl("Quotation")}</th><th className="num">{tl("Taxable value")}</th><th className="num">{tl("Delivery days")}</th>
              <th className="num">{tl("Technical (0–100)")}</th><th className="num">{tl("Price score")}</th><th className="num">{tl("Weighted")}</th><th>{tl("Standing")}</th><th>{tl("Notes")}</th><th></th></tr></thead>
            <tbody>{ev.data.rows.map((row) => {
              const s = scores[row.supplierId] ?? { score: "", notes: "", declined: false };
              const editable = canEdit && r.status === "Issued";
              const set = (p: Partial<ScoreDraft>) => setScores((x) => ({ ...x, [row.supplierId]: { ...s, ...p } }));
              return (
                <tr key={row.supplierId} data-testid={`eval-${row.supplierName}`}>
                  <td>{row.rank ?? "—"}{row.supplierId === best && " ★"}</td>
                  <td>{row.supplierName}</td>
                  <td>{row.quotationNumber ? <>{row.quotationNumber}<div className="muted small">{date(row.quotationDate!)}{row.late && tl(" · late")}</div></> : "—"}</td>
                  <td className="num">{row.taxableAmount === null ? "—" : money(row.taxableAmount)}</td>
                  <td className="num">{row.maxDeliveryDays ?? "—"}</td>
                  <td className="num">{editable ? <input aria-label={tl("{supplierName} technical score", { supplierName: row.supplierName })} inputMode="decimal" size={5} value={s.score} disabled={s.declined}
                    onChange={(e) => set({ score: e.target.value })} /> : row.technicalScore ?? "—"}</td>
                  <td className="num">{row.commercialScore ?? "—"}</td>
                  <td className="num"><strong>{row.weightedScore ?? "—"}</strong></td>
                  <td><Badge tone={STANDING[row.standing].tone}>{STANDING[row.standing].label}</Badge></td>
                  <td>{editable ? (
                    <>
                      <input aria-label={tl("{supplierName} notes", { supplierName: row.supplierName })} value={s.notes} maxLength={1000} onChange={(e) => set({ notes: e.target.value })} />
                      <label className="check small"><input type="checkbox" checked={s.declined} onChange={(e) => set({ declined: e.target.checked })} />{" "}{tl("Declined")}</label>
                    </>) : row.evaluationNotes ?? ""}</td>
                  <td className="actions">{editable && row.standing === "Ranked" && <Button variant="secondary" onClick={() => setAward({ supplierId: row.supplierId, reason: "", orderDate: todayIso() })}>{tl("Award…")}</Button>}</td>
                </tr>
              );
            })}</tbody>
          </table></div>
          {canEdit && r.status === "Issued" && <div className="card-body"><Button busy={act.busy} disabled={badScore} onClick={saveScores}>{tl("Save scores")}</Button></div>}
          </div>
        )}

        {award && (
          <div className="card"><div className="card-body">
            <h3>{tl("Award to {supplier}", { supplier: ev.data?.rows.find((x) => x.supplierId === award.supplierId)?.supplierName })}</h3>
            <div className="form-grid">
              <Field label="Order date"><input type="date" value={award.orderDate} onChange={(e) => setAward({ ...award, orderDate: e.target.value })} /></Field>
              <Field label="Reason" hint={award.supplierId === best ? tl("Optional for the best-ranked supplier") : tl("Required: this supplier is not ranked first")}>
                <input aria-label={tl("Award reason")} value={award.reason} maxLength={500} onChange={(e) => setAward({ ...award, reason: e.target.value })} /></Field>
            </div>
            <Button variant="primary" busy={act.busy} disabled={award.supplierId !== best && !award.reason.trim()}
              onClick={() => { post("award", { supplierId: award.supplierId, orderDate: award.orderDate, reason: award.reason || null }, tl("Awarded: a draft purchase order was raised.")); setAward(null); }}>
              {tl("Award and raise draft order")}</Button>
            <Button variant="ghost" onClick={() => setAward(null)}>{tl("Close")}</Button>
          </div></div>
        )}
      </div>

      {printing && (
        <div className="print-only">
          <h2>{c.company.legalName || c.company.name}</h2>
          {c.company.address && <p>{c.company.address}</p>}
          {c.company.gstin && <p>{tl("GSTIN")}{" "}{c.company.gstin}</p>}
          <h3>{tl("Request for quotation")}{" "}{r.number}</h3>
          <p>{rich(tl("Date {date} · Please quote by {due}", { date: date(r.rfqDate) }), { due: <strong>{date(r.responseDueDate)}</strong> })}{r.requiredBy && <>{" "}{tl("· Required by {date}", { date: date(r.requiredBy) })}</>}</p>
          <p>{tl("To:")}{" "}<strong>{printing.name}</strong>{printing.address && <><br />{printing.address}</>}{printing.gstin && <><br />{tl("GSTIN")}{" "}{printing.gstin}</>}</p>
          <table><thead><tr><th>#</th><th>{tl("Description")}</th><th>{tl("Quantity")}</th><th>{tl("Unit")}</th><th>{tl("Rate")}</th><th>{tl("GST %")}</th><th>{tl("Delivery (days)")}</th></tr></thead>
            <tbody>{r.lines.map((l) => <tr key={l.lineNo}><td>{l.lineNo}</td><td>{l.description}</td><td>{qtyFmt(l.quantity)}</td><td>{l.uom}</td><td></td><td></td><td></td></tr>)}</tbody></table>
          {r.terms && <p>{tl("Terms:")}{" "}{r.terms}</p>}
          <p>{tl("Please state the validity of your quotation, payment terms and delivery period. Quote reference {number} on your reply.", { number: r.number })}</p>
        </div>
      )}
    </>
  );
}
