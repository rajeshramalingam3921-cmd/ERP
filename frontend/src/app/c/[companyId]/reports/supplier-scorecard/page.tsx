"use client";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

type ScoreRow = {
  supplierId: string; code: string; name: string; orders: number; orderedValue: number; receipts: number; receiptsWithDueDate: number;
  onTimeReceipts: number; onTimePercent: number | null; averageLeadDays: number | null; receivedValue: number; returnedValue: number;
  returnPercent: number | null; issueNotes: number; score: number | null; grade: string;
};
type Scorecard = { from: string; to: string; rows: ScoreRow[]; method: string };

const pct = (v: number | null) => (v === null ? "—" : `${v.toFixed(1)}%`);
const tone = (g: string) => (g === "A" ? "good" : g === "B" ? "info" : g === "C" ? "warn" : g === "D" ? "bad" : "neutral");

function Report() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const path = `${c.base}/reports/purchasing/supplier-scorecard${qs({ from: p.from, to: p.to })}`;
  const { data, error, loading } = useApi<Scorecard>(path);
  return (
    <>
      <PageHeader title="Supplier evaluation" subtitle="Delivery, lead time and quality per supplier, worked out from posted orders, receipts and debit notes." />
      <div className="filters no-print">
        <Field label="From"><input type="date" value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></Field>
        <Field label="To"><input type="date" value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></Field>
        <ExportButtons path={path} name="supplier-scorecard" />
        <Button onClick={() => window.print()}>{tl("Print / PDF")}</Button>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <div className="card">
          {data.rows.length === 0 ? <Empty title="No supplier activity in this period." /> : <div className="table-wrap"><table>
            <thead><tr><th>{tl("Supplier")}</th><th className="num">{tl("Orders")}</th><th className="num">{tl("Ordered value")}</th><th className="num">{tl("Receipts")}</th>
              <th className="num">{tl("On time")}</th><th className="num">{tl("Avg lead (days)")}</th><th className="num">{tl("Received value")}</th><th className="num">{tl("Returns")}</th>
              <th className="num">{tl("Price/shortage notes")}</th><th className="num">{tl("Score")}</th><th>{tl("Grade")}</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={r.supplierId}>
                <td><span className="mono">{r.code}</span> {r.name}</td>
                <td className="num">{r.orders}</td><td className="num">{money(r.orderedValue)}</td><td className="num">{r.receipts}</td>
                <td className="num" title={tl("{onTimeReceipts} of {receiptsWithDueDate} receipts with an expected date", { onTimeReceipts: r.onTimeReceipts, receiptsWithDueDate: r.receiptsWithDueDate })}>{pct(r.onTimePercent)}</td>
                <td className="num">{r.averageLeadDays ?? "—"}</td><td className="num">{money(r.receivedValue)}</td>
                <td className="num">{r.returnedValue ? `${money(r.returnedValue)} (${pct(r.returnPercent)})` : "—"}</td>
                <td className="num">{r.issueNotes || "—"}</td>
                <td className="num"><strong>{r.score ?? "—"}</strong></td>
                <td><Badge tone={tone(r.grade)}>{r.grade}</Badge></td>
              </tr>
            ))}</tbody>
          </table></div>}
          <p className="muted small" style={{ margin: 0, padding: "10px 16px" }}>{tl("How the score is worked out:")}{" "}{tl(data.method)}</p>
        </div>
      )}
    </>
  );
}
export default function SupplierScorecardPage() { return <Suspense fallback={<Loading />}><Report /></Suspense>; }
