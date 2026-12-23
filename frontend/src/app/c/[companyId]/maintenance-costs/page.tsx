"use client";
import Link from "@/components/Link";
import { Suspense, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import { Alert, Badge, Button, Loading, PageHeader } from "@/components/ui";
import { CostJournalLink, MaintenanceCostModal, type MaintenanceCostList, type MaintenanceCostRow } from "@/components/MaintenanceCost";

function Costs() {
  const c = useCompany();
  const p = useReportParams();
  const [openOnly, setOpenOnly] = useState(true);
  const { data, error, loading, reload } = useApi<MaintenanceCostList>(`${c.base}/maintenance/costs${qs({ from: p.from, to: p.to, branchId: p.branchId, openOnly })}`);
  const [book, setBook] = useState<MaintenanceCostRow | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  return (
    <>
      <PageHeader title="Maintenance cost to ledger" subtitle={`Completed work orders ${date(p.from)} to ${date(p.to)}`} />
      <div className="card no-print"><div className="card-body row wrap gap-sm">
        <label className="field"><span>From</span><input type="date" aria-label="From" value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></label>
        <label className="field"><span>To</span><input type="date" aria-label="To" value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></label>
        <label className="check"><input type="checkbox" aria-label="Only orders not yet booked" checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} /> Only orders not yet booked</label>
      </div></div>
      <p className="muted small">Spares issued to work orders are already in the ledger through their stock issues. Outside parts and services noted on the work order, and labour at an hourly rate, are booked here through a draft journal that is approved and posted like any other journal.</p>
      <Alert>{error}</Alert>
      {notice && <Alert kind="success">{notice}</Alert>}
      {loading && !data ? <Loading /> : data && (
        <div className="card"><div className="table-wrap"><table data-testid="maintenance-costs">
          <thead><tr><th>Work order</th><th>Equipment</th><th>Completed</th><th className="num">Outside parts / services</th><th className="num">Labour h</th>
            <th className="num">Spares (already posted)</th><th>Journal</th><th /></tr></thead>
          <tbody>{data.rows.length === 0 ? <tr><td colSpan={8} className="muted">{openOnly ? "Every completed work order in this period is booked." : "No completed work orders in this period."}</td></tr>
            : data.rows.map((r) => (
              <tr key={r.workOrderId}>
                <td className="mono"><Link href={`${c.path}/maintenance-orders/${r.workOrderId}`}>{r.number}</Link></td><td>{r.equipmentCode} · {r.equipmentName}</td>
                <td>{r.completedDate ? date(r.completedDate) : "—"}</td><td className="num">{money(r.outsideCost)}</td><td className="num">{r.labourHours}</td>
                <td className="num">{money(r.sparesCost)}</td>
                <td>{r.costJournalId ? <CostJournalLink id={r.costJournalId} number={r.journalNumber} status={r.journalStatus} /> : r.open ? <Badge tone="warn">Not booked</Badge> : <span className="muted">Nothing to book</span>}
                  {r.journalAmount !== null && <span className="small muted"> · {money(r.journalAmount)}</span>}</td>
                <td>{r.open && c.has("journal.create") && <Button onClick={() => { setNotice(null); setBook(r); }}>Book cost</Button>}</td>
              </tr>))}</tbody>
          <tfoot><tr><td colSpan={3}>Total</td><td className="num">{money(data.outsideCost)}</td><td className="num">{data.labourHours}</td><td className="num">{money(data.sparesCost)}</td><td colSpan={2} /></tr></tfoot>
        </table></div></div>
      )}
      {book && <MaintenanceCostModal open onClose={() => setBook(null)} workOrderId={book.workOrderId} number={book.number} completedDate={book.completedDate ?? p.to}
        outsideCost={book.outsideCost} labourHours={book.labourHours}
        onDone={(r) => { setBook(null); setNotice(`Draft journal for ${money(r.amount)} raised; submit it for approval from the journal page.`); void reload(); }} />}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Costs /></Suspense>; }
