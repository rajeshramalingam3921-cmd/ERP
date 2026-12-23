"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { ADJUSTMENT_KIND_LABEL, date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { ADJUSTMENT_KINDS, type Paged, type StockAdjustment } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { useWarehouses, WarehouseSelect } from "@/components/inventory";
import { useT } from "@/lib/i18n";

export default function StockAdjustmentsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { warehouses } = useWarehouses();
  const [status, setStatus] = useState("");
  const [kind, setKind] = useState("");
  const [warehouseId, setWarehouseId] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, kind, warehouseId]);
  const { data, error, loading } = useApi<Paged<StockAdjustment>>(`${c.base}/stock-adjustments${qs({ status, kind, warehouseId, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Stock adjustments" subtitle="Opening stock, non-purchase receipts and issues, and physical stock counts."
        actions={c.has("inventory.adjust") && <Button variant="primary" onClick={() => router.push(`${c.path}/stock-adjustments/new`)}>{tl("New adjustment")}</Button>} />
      <div className="filters">
        <Field label="Type"><select value={kind} onChange={(e) => setKind(e.target.value)}><option value="">{tl("All")}</option>
          {ADJUSTMENT_KINDS.map((k) => <option key={k} value={k}>{tl(ADJUSTMENT_KIND_LABEL[k])}</option>)}</select></Field>
        <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} allowAll />
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
          {["Draft", "PendingApproval", "Posted", "Cancelled"].map((s) => <option key={s} value={s}>{tl(s.replace("PendingApproval", "Pending approval"))}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No stock adjustments found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Type")}</th><th>{tl("Warehouse")}</th><th>{tl("Reason")}</th><th className="num">{tl("Lines")}</th><th className="num">{tl("Value")}</th><th>{tl("Status")}</th></tr></thead>
            <tbody>{data.items.map((a) => (
              <tr key={a.id} className="clickable" onClick={() => router.push(`${c.path}/stock-adjustments/${a.id}`)}>
                <td>{date(a.adjustmentDate)}</td>
                <td className="mono"><Link href={`${c.path}/stock-adjustments/${a.id}`} onClick={(e) => e.stopPropagation()}>{a.number}</Link></td>
                <td>{tl(ADJUSTMENT_KIND_LABEL[a.kind])}</td><td className="mono">{a.warehouseCode}</td><td>{a.reason}</td>
                <td className="num">{a.lines.length}</td><td className="num">{a.status === "Posted" || a.status === "Cancelled" ? money(a.totalValue) : ""}</td>
                <td><StatusBadge status={a.status} /></td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
