"use client";
import Link from "@/components/Link";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, moneyOrBlank, qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { PoVariance } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

function Variance() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const { data, error, loading } = useApi<PoVariance>(`${c.base}/reports/purchasing/po-variance${qs({ from: p.from, to: p.to })}`);
  return (
    <>
      <PageHeader title="PO vs receipt vs invoice" subtitle="Quantities ordered, received and billed, and price variance against the PO rate." />
      <div className="filters no-print">
        <Field label="Orders from"><input type="date" value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></Field>
        <Field label="To"><input type="date" value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></Field>
        <ExportButtons path={`${c.base}/reports/purchasing/po-variance${qs({ from: p.from, to: p.to })}`} name="po-variance" />
        <Button onClick={() => window.print()}>{tl("Print / PDF")}</Button>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <div className="card">
          {data.rows.length === 0 ? <Empty title="No approved purchase orders in this period." /> : <div className="table-wrap"><table>
            <thead><tr><th>{tl("PO")}</th><th>{tl("Supplier")}</th><th>{tl("Item")}</th><th className="num">{tl("Ordered")}</th><th className="num">{tl("Received")}</th><th className="num">{tl("Invoiced")}</th>
              <th className="num">{tl("To receive")}</th><th className="num">{tl("To invoice")}</th><th className="num">{tl("PO rate")}</th><th className="num">{tl("Billed value")}</th><th className="num">{tl("Price variance")}</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={`${r.purchaseOrderId}-${r.lineNo}`}>
                <td style={{ whiteSpace: "nowrap" }}><Link className="mono" href={`${c.path}/purchase-orders/${r.purchaseOrderId}`}>{r.poNumber}</Link><div className="muted small">{date(r.orderDate)} <StatusBadge status={r.status} /></div></td>
                <td>{r.supplierName}</td><td>{r.description}</td>
                <td className="num">{qtyFmt(r.orderedQuantity)} {r.uom}</td><td className="num">{qtyFmt(r.receivedQuantity)}</td><td className="num">{qtyFmt(r.invoicedQuantity)}</td>
                <td className="num">{r.pendingReceipt ? qtyFmt(r.pendingReceipt) : ""}</td><td className="num">{r.pendingInvoice ? qtyFmt(r.pendingInvoice) : ""}</td>
                <td className="num">{money(r.poRate)}</td><td className="num">{moneyOrBlank(r.invoicedValue)}</td>
                <td className={`num ${r.priceVariance > 0 ? "neg" : r.priceVariance < 0 ? "pos" : ""}`}>{moneyOrBlank(r.priceVariance)}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={10}>{tl("Total price variance (positive = paid above PO)")}</td><td className="num">{money(data.totalPriceVariance)}</td></tr></tfoot>
          </table></div>}
        </div>
      )}
    </>
  );
}
export default function PoVariancePage() { return <Suspense fallback={<Loading />}><Variance /></Suspense>; }
