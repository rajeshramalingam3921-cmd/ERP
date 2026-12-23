"use client";
import Link from "@/components/Link";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { InTransitReport } from "@/lib/types";
import { Alert, Badge, Button, Empty, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function InTransitPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading } = useApi<InTransitReport>(`${c.base}/inventory/in-transit`);
  return (
    <>
      <PageHeader title="Goods in transit" subtitle="Two-step transfers dispatched and not yet fully received or written off, at dispatch cost."
        actions={<Button onClick={() => window.print()}>{tl("Print / PDF")}</Button>} />
      <Alert>{error}</Alert>
      {data && data.ledgerBalance !== null && <Alert kind={data.reconciled ? "success" : "error"}>
        {data.reconciled ? tl("Reconciled: the Goods in Transit ledger ({ledgerBalance}) equals the value in transit.", { ledgerBalance: money(data.ledgerBalance) })
          : tl("Goods in Transit ledger {ledgerBalance} differs from the value in transit {totalValue}.", { ledgerBalance: money(data.ledgerBalance), totalValue: money(data.totalValue) })}</Alert>}
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.rows.length === 0 ? <Empty title="Nothing is in transit." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Transfer")}</th><th>{tl("Dispatched")}</th><th>{tl("From → To")}</th><th>{tl("Item")}</th><th className="num">{tl("Dispatched")}</th><th className="num">{tl("Received")}</th><th className="num">{tl("Shortage")}</th>
            <th className="num">{tl("In transit")}</th><th className="num">{tl("Value")}</th><th className="num">{tl("Days")}</th></tr></thead>
          <tbody>{data.rows.map((r) => (
            <tr key={`${r.transferId}-${r.itemId}`}>
              <td className="mono"><Link href={`${c.path}/stock-transfers/${r.transferId}`}>{r.number}</Link></td><td>{date(r.transferDate)}</td>
              <td className="mono">{r.fromWarehouseCode} → {r.toWarehouseCode}</td><td><span className="mono">{r.itemCode}</span> {r.itemName}</td>
              <td className="num">{qtyFmt(r.dispatched)} {r.unit}</td><td className="num">{qtyFmt(r.received)}</td><td className="num">{r.shortage ? qtyFmt(r.shortage) : ""}</td>
              <td className="num">{qtyFmt(r.outstanding)}</td><td className="num">{money(r.outstandingValue)}</td>
              <td className="num">{r.daysInTransit}{r.daysInTransit > 30 && <> <Badge tone="warn">{tl("Overdue")}</Badge></>}</td>
            </tr>
          ))}</tbody>
          <tfoot><tr><td colSpan={8}>{tl("Total in transit")}</td><td className="num"><strong>{money(data.totalValue)}</strong></td><td /></tr></tfoot>
        </table></div>}
      </div>
    </>
  );
}
