"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { GoodsReceipt, Paged } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function GoodsReceiptList() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status]);
  const { data, error, loading } = useApi<Paged<GoodsReceipt>>(`${c.base}/goods-receipts${qs({ status, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Goods receipts" subtitle="Receipts accrue the purchase at PO rate into Goods Received Not Invoiced."
        actions={c.has("purchase.receive") && <Button variant="primary" onClick={() => router.push(`${c.path}/goods-receipts/new`)}>{tl("Receive goods")}</Button>} />
      <div className="filters">
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option><option value="Draft">{tl("Draft")}</option><option value="Posted">{tl("Posted")}</option><option value="Cancelled">{tl("Cancelled")}</option></select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No goods receipts found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Supplier")}</th><th>{tl("PO")}</th><th>{tl("Delivery note")}</th><th>{tl("Status")}</th><th className="num">{tl("Value")}</th></tr></thead>
            <tbody>{data.items.map((g) => (
              <tr key={g.id} className="clickable" onClick={() => router.push(`${c.path}/goods-receipts/${g.id}`)}>
                <td>{date(g.receiptDate)}</td>
                <td className="mono"><Link href={`${c.path}/goods-receipts/${g.id}`} onClick={(e) => e.stopPropagation()}>{g.number}</Link></td>
                <td>{g.supplierName}</td><td className="mono">{g.purchaseOrderNumber}</td><td>{g.supplierDeliveryNote}</td>
                <td><StatusBadge status={g.status} /></td><td className="num">{money(g.totalAmount)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
