"use client";
import Link from "next/link";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, rupees } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { GrniReport } from "@/lib/types";
import { Alert, Button, Empty, Loading, PageHeader } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";

export default function GrniPage() {
  const c = useCompany();
  const { data, error, loading } = useApi<GrniReport>(`${c.base}/reports/purchasing/grni`);
  return (
    <>
      <PageHeader title="Goods received, not invoiced" subtitle="Receipts accrued at PO rate that are still waiting for the supplier's bill."
        actions={<div className="row gap-sm"><ExportButtons path={`${c.base}/reports/purchasing/grni`} name="grni" /><Button onClick={() => window.print()}>Print / PDF</Button></div>} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        {data.difference === 0
          ? <Alert kind="success">Open receipts ({rupees(data.totalUninvoiced)}) agree with the GRNI clearing ledger.</Alert>
          : <Alert kind="warning">GRNI ledger balance {rupees(data.ledgerBalance)} differs from open receipts {rupees(data.totalUninvoiced)} by {rupees(data.difference)} (manual entries on the clearing account?).</Alert>}
        <div className="card">
          {data.rows.length === 0 ? <Empty title="Everything received has been invoiced." /> : <div className="table-wrap"><table>
            <thead><tr><th>Received</th><th>GRN</th><th>Supplier</th><th>PO</th><th>Item</th><th className="num">Qty</th><th className="num">Amount</th><th className="num">Age (days)</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={`${r.goodsReceiptId}-${r.lineNo}`}>
                <td>{date(r.receiptDate)}</td><td className="mono"><Link href={`${c.path}/goods-receipts/${r.goodsReceiptId}`}>{r.grnNumber}</Link></td>
                <td>{r.supplierName}</td><td className="mono">{r.poNumber}</td><td>{r.description}</td>
                <td className="num">{qtyFmt(r.uninvoicedQuantity)}</td><td className="num">{money(r.uninvoicedAmount)}</td><td className={`num ${r.ageDays > 30 ? "neg" : ""}`}>{r.ageDays}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={6}>Total</td><td className="num">{money(data.totalUninvoiced)}</td><td /></tr></tfoot>
          </table></div>}
        </div>
      </>}
    </>
  );
}
