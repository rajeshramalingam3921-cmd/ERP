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
import { useT } from "@/lib/i18n";

function Costs() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const [openOnly, setOpenOnly] = useState(true);
  const { data, error, loading, reload } = useApi<MaintenanceCostList>(`${c.base}/maintenance/costs${qs({ from: p.from, to: p.to, branchId: p.branchId, openOnly })}`);
  const [book, setBook] = useState<MaintenanceCostRow | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  return (
    <>
      <PageHeader title="Maintenance cost to ledger" subtitle={tl("Completed work orders {from} to {to}", { from: date(p.from), to: date(p.to) })} />
      <div className="card no-print"><div className="card-body row wrap gap-sm">
        <label className="field"><span>{tl("From")}</span><input type="date" aria-label={tl("From")} value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></label>
        <label className="field"><span>{tl("To")}</span><input type="date" aria-label={tl("To")} value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></label>
        <label className="check"><input type="checkbox" aria-label={tl("Only orders not yet booked")} checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} />{" "}{tl("Only orders not yet booked")}</label>
      </div></div>
      <p className="muted small">{tl("Spares issued to work orders are already in the ledger through their stock issues. Outside parts and services noted on the work order, and labour at an hourly rate, are booked here through a draft journal that is approved and posted like any other journal.")}</p>
      <Alert>{error}</Alert>
      {notice && <Alert kind="success">{notice}</Alert>}
      {loading && !data ? <Loading /> : data && (
        <div className="card"><div className="table-wrap"><table data-testid="maintenance-costs">
          <thead><tr><th>{tl("Work order")}</th><th>{tl("Equipment")}</th><th>{tl("Completed")}</th><th className="num">{tl("Outside parts / services")}</th><th className="num">{tl("Labour h")}</th>
            <th className="num">{tl("Spares (already posted)")}</th><th>{tl("Journal")}</th><th /></tr></thead>
          <tbody>{data.rows.length === 0 ? <tr><td colSpan={8} className="muted">{openOnly ? tl("Every completed work order in this period is booked.") : tl("No completed work orders in this period.")}</td></tr>
            : data.rows.map((r) => (
              <tr key={r.workOrderId}>
                <td className="mono"><Link href={`${c.path}/maintenance-orders/${r.workOrderId}`}>{r.number}</Link></td><td>{r.equipmentCode} · {r.equipmentName}</td>
                <td>{r.completedDate ? date(r.completedDate) : "—"}</td><td className="num">{money(r.outsideCost)}</td><td className="num">{r.labourHours}</td>
                <td className="num">{money(r.sparesCost)}</td>
                <td>{r.costJournalId ? <CostJournalLink id={r.costJournalId} number={r.journalNumber} status={r.journalStatus} /> : r.open ? <Badge tone="warn">{tl("Not booked")}</Badge> : <span className="muted">{tl("Nothing to book")}</span>}
                  {r.journalAmount !== null && <span className="small muted"> · {money(r.journalAmount)}</span>}</td>
                <td>{r.open && c.has("journal.create") && <Button onClick={() => { setNotice(null); setBook(r); }}>{tl("Book cost")}</Button>}</td>
              </tr>))}</tbody>
          <tfoot><tr><td colSpan={3}>{tl("Total")}</td><td className="num">{money(data.outsideCost)}</td><td className="num">{data.labourHours}</td><td className="num">{money(data.sparesCost)}</td><td colSpan={2} /></tr></tfoot>
        </table></div></div>
      )}
      {book && <MaintenanceCostModal open onClose={() => setBook(null)} workOrderId={book.workOrderId} number={book.number} completedDate={book.completedDate ?? p.to}
        outsideCost={book.outsideCost} labourHours={book.labourHours}
        onDone={(r) => { setBook(null); setNotice(tl("Draft journal for {amount} raised; submit it for approval from the journal page.", { amount: money(r.amount) })); void reload(); }} />}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Costs /></Suspense>; }
