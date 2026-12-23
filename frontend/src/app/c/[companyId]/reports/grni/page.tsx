"use client";
import Link from "@/components/Link";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, rupees } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { GrniReport } from "@/lib/types";
import { Alert, Button, Empty, Loading, PageHeader } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

export default function GrniPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading } = useApi<GrniReport>(`${c.base}/reports/purchasing/grni`);
  return (
    <>
      <PageHeader title="Goods received, not invoiced" subtitle="Receipts accrued at PO rate that are still waiting for the supplier's bill."
        actions={<div className="row gap-sm"><ExportButtons path={`${c.base}/reports/purchasing/grni`} name="grni" /><Button onClick={() => window.print()}>{tl("Print / PDF")}</Button></div>} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        {data.difference === 0
          ? <Alert kind="success">{tl("Open receipts (")}{rupees(data.totalUninvoiced)}{tl(") agree with the GRNI clearing ledger.")}</Alert>
          : <Alert kind="warning">{tl("GRNI ledger balance")}{" "}{rupees(data.ledgerBalance)}{" "}{tl("differs from open receipts")}{" "}{rupees(data.totalUninvoiced)}{" "}{tl("by")}{" "}{rupees(data.difference)}{" "}{tl("(manual entries on the clearing account?).")}</Alert>}
        <div className="card">
          {data.rows.length === 0 ? <Empty title="Everything received has been invoiced." /> : <div className="table-wrap"><table>
            <thead><tr><th>{tl("Received")}</th><th>{tl("GRN")}</th><th>{tl("Supplier")}</th><th>{tl("PO")}</th><th>{tl("Item")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Amount")}</th><th className="num">{tl("Age (days)")}</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={`${r.goodsReceiptId}-${r.lineNo}`}>
                <td>{date(r.receiptDate)}</td><td className="mono"><Link href={`${c.path}/goods-receipts/${r.goodsReceiptId}`}>{r.grnNumber}</Link></td>
                <td>{r.supplierName}</td><td className="mono">{r.poNumber}</td><td>{r.description}</td>
                <td className="num">{qtyFmt(r.uninvoicedQuantity)}</td><td className="num">{money(r.uninvoicedAmount)}</td><td className={`num ${r.ageDays > 30 ? "neg" : ""}`}>{r.ageDays}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={6}>{tl("Total")}</td><td className="num">{money(data.totalUninvoiced)}</td><td /></tr></tfoot>
          </table></div>}
        </div>
      </>}
    </>
  );
}
