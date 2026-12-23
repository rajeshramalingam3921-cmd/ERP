"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, StockTransfer } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { useWarehouses, WarehouseSelect } from "@/components/inventory";
import { useT } from "@/lib/i18n";

export default function StockTransfersPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { warehouses } = useWarehouses();
  const [status, setStatus] = useState("");
  const [warehouseId, setWarehouseId] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, warehouseId]);
  const { data, error, loading } = useApi<Paged<StockTransfer>>(`${c.base}/stock-transfers${qs({ status, warehouseId, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Stock transfers" subtitle="Move stock between warehouses and branches at cost."
        actions={c.has("inventory.transfer") && <Button variant="primary" onClick={() => router.push(`${c.path}/stock-transfers/new`)}>{tl("New transfer")}</Button>} />
      <div className="filters">
        <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} allowAll />
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
          {["Draft", "Posted", "InTransit", "Received", "Cancelled"].map((s) => <option key={s} value={s}>{tl(s.replace("InTransit", "In transit"))}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No stock transfers found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("From")}</th><th>{tl("To")}</th><th className="num">{tl("Lines")}</th><th className="num">{tl("Value")}</th><th>{tl("Status")}</th></tr></thead>
            <tbody>{data.items.map((t) => (
              <tr key={t.id} className="clickable" onClick={() => router.push(`${c.path}/stock-transfers/${t.id}`)}>
                <td>{date(t.transferDate)}</td>
                <td className="mono"><Link href={`${c.path}/stock-transfers/${t.id}`} onClick={(e) => e.stopPropagation()}>{t.number}</Link></td>
                <td className="mono">{t.fromWarehouseCode}</td><td className="mono">{t.toWarehouseCode}{t.mode === "TwoStep" && <span className="muted small">{" "}{tl("(two-step)")}</span>}</td><td className="num">{t.lines.length}</td>
                <td className="num">{t.status === "Draft" ? "" : money(t.totalValue)}</td><td><StatusBadge status={t.status} /></td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
