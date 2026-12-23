"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { AvailabilityRow } from "@/lib/types";
import { Alert, Badge, Button, Empty, Loading, PageHeader } from "@/components/ui";
import { useWarehouses, WarehouseSelect } from "@/components/inventory";
import { ExportButtons } from "@/components/ExportButtons";

export default function AvailabilityPage() {
  const c = useCompany();
  const { warehouses } = useWarehouses();
  const [warehouseId, setWarehouseId] = useState("");
  const [below, setBelow] = useState(false);
  const { data, error, loading } = useApi<AvailabilityRow[]>(`${c.base}/inventory/availability${qs({ warehouseId, belowReorderOnly: below || undefined })}`);
  return (
    <>
      <PageHeader title="Stock availability" subtitle="On hand by warehouse, quantities reserved by approved sales orders, open purchase orders and reorder status."
        actions={<div className="row gap-sm"><ExportButtons path={`${c.base}/inventory/availability${qs({ warehouseId, belowReorderOnly: below || undefined })}`} name="stock-availability" /><Button onClick={() => window.print()}>Print / PDF</Button></div>} />
      <div className="filters">
        <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} allowAll />
        <label className="check field"><input type="checkbox" checked={below} onChange={(e) => setBelow(e.target.checked)} /> At or below reorder level only</label>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.length === 0 ? <Empty title="No stock items to show." /> : <div className="table-wrap"><table>
          <thead><tr><th>SKU</th><th>Item</th><th>By warehouse</th><th className="num">On hand</th><th className="num">In quality</th><th className="num">Blocked</th><th className="num">Reserved</th><th className="num">Available</th>
            <th className="num">On order</th><th className="num">Reorder level</th><th className="num">Suggested order</th><th /></tr></thead>
          <tbody>{data.map((r) => (
            <tr key={r.itemId}>
              <td className="mono"><Link href={`${c.path}/inventory/movements?item=${r.itemId}`}>{r.itemCode}</Link></td><td>{r.itemName}</td>
              <td className="small">{r.warehouses.filter((w) => w.quantity !== 0).map((w) => `${w.warehouseCode}: ${qtyFmt(w.quantity)}`).join(", ")}</td>
              <td className="num">{qtyFmt(r.onHand)} {r.unit}</td>
              <td className="num">{r.qualityQuantity ? qtyFmt(r.qualityQuantity) : ""}</td><td className="num">{r.blockedQuantity ? qtyFmt(r.blockedQuantity) : ""}</td>
              <td className="num">{qtyFmt(r.reserved)}</td>
              <td className={`num ${r.available < 0 ? "neg" : ""}`}>{qtyFmt(r.available)}</td><td className="num">{qtyFmt(r.onOrder)}</td>
              <td className="num">{r.reorderLevel ? qtyFmt(r.reorderLevel) : ""}</td><td className="num">{r.belowReorder && r.reorderQuantity ? qtyFmt(r.reorderQuantity) : ""}</td>
              <td>{r.belowReorder && <Badge tone="warn">Reorder</Badge>}</td>
            </tr>
          ))}</tbody>
        </table></div>}
      </div>
      <p className="muted small">Reserved = approved sales-order quantity not yet delivered. In quality = received stock awaiting an inspection decision; blocked = rejected by quality. Neither can be used. Available = on hand − in quality − blocked − reserved. An item needs reordering when available stock is at or below its reorder level; check the on-order quantity before raising a new purchase order.</p>
    </>
  );
}
