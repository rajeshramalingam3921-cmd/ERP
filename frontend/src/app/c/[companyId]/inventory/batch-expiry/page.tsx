"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, qtyFmt, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { BatchExpiryRow } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { useWarehouses, WarehouseSelect } from "@/components/inventory";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

export default function BatchExpiryPage() {
  const tl = useT();
  const c = useCompany();
  const { warehouses } = useWarehouses();
  const [asOf, setAsOf] = useState(todayIso());
  const [within, setWithin] = useState("90");
  const [warehouseId, setWarehouseId] = useState("");
  const n = Number(within);
  const valid = Number.isInteger(n) && n >= 0 && n <= 3650;
  const { data, error, loading } = useApi<BatchExpiryRow[]>(valid ? `${c.base}/inventory/batch-expiry${qs({ asOf, withinDays: n, warehouseId })}` : null);
  return (
    <>
      <PageHeader title="Batch expiry" subtitle="Batches in stock that have expired or expire within the window. Expired batches are never picked for deliveries."
        actions={<div className="row gap-sm"><ExportButtons path={`${c.base}/inventory/batch-expiry${qs({ asOf, withinDays: n, warehouseId })}`} name="batch-expiry" disabled={!valid} /><Button onClick={() => window.print()}>{tl("Print / PDF")}</Button></div>} />
      <div className="filters">
        <Field label="As of"><input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>
        <Field label="Expiring within (days)" error={valid ? undefined : "0–3650"}><input inputMode="numeric" value={within} onChange={(e) => setWithin(e.target.value.replace(/\D/g, ""))} /></Field>
        <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} allowAll />
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.length === 0 ? <Empty title="No batches expiring in this window." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("SKU")}</th><th>{tl("Item")}</th><th>{tl("Warehouse")}</th><th>{tl("Batch")}</th><th>{tl("Expiry")}</th><th className="num">{tl("Quantity")}</th><th className="num">{tl("Days to expiry")}</th><th /></tr></thead>
          <tbody>{data.map((r) => (
            <tr key={`${r.itemId}-${r.warehouseId}-${r.batchNo}`}>
              <td className="mono"><Link href={`${c.path}/inventory/movements?item=${r.itemId}&warehouse=${r.warehouseId}`}>{r.itemCode}</Link></td><td>{r.itemName}</td>
              <td className="mono">{r.warehouseCode}</td><td className="mono">{r.batchNo}</td><td>{date(r.expiryDate)}</td><td className="num">{qtyFmt(r.quantity)} {r.unit}</td>
              <td className={`num ${r.expired ? "neg" : ""}`}>{r.daysToExpiry}</td><td>{r.expired ? <Badge tone="bad">{tl("Expired")}</Badge> : r.daysToExpiry <= 30 ? <Badge tone="warn">{tl("Expiring soon")}</Badge> : null}</td>
            </tr>
          ))}</tbody>
        </table></div>}
      </div>
    </>
  );
}
