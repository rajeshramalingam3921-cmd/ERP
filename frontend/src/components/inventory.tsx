"use client";
import Link from "next/link";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, SOURCE_LABEL } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Item, ItemCategory, MovementRow, Paged, Unit, Warehouse } from "@/lib/types";
import { Badge, Field } from "./ui";

const canLookUp = (has: (p: string) => boolean) => has("inventory.view") || has("purchase.view") || has("sales.view");

/** Active items for line pickers (first 500 by code). Lookups are allowed to inventory, purchase and sales users. */
export function useItems(includeInactive = false) {
  const c = useCompany();
  const { data, error, reload } = useApi<Paged<Item>>(canLookUp(c.has) ? `${c.base}/items${qs({ active: includeInactive ? undefined : true, pageSize: 500 })}` : null);
  return { items: data?.items ?? [], error, reload };
}

export function useWarehouses() {
  const c = useCompany();
  const { data, error, reload } = useApi<Warehouse[]>(canLookUp(c.has) ? `${c.base}/warehouses` : null);
  return { warehouses: data ?? [], error, reload };
}

export function useUnits() {
  const c = useCompany();
  const { data, reload } = useApi<Unit[]>(canLookUp(c.has) ? `${c.base}/units` : null);
  return { units: data ?? [], reload };
}

export function useCategories() {
  const c = useCompany();
  const { data, reload } = useApi<ItemCategory[]>(canLookUp(c.has) ? `${c.base}/item-categories` : null);
  return { categories: data ?? [], reload };
}

/** A warehouse for the branch (the first active one), used as the form default. */
export const defaultWarehouseId = (warehouses: Warehouse[], branchId?: string) =>
  (warehouses.find((w) => w.isActive && (!branchId || w.branchId === branchId)) ?? warehouses.find((w) => w.isActive))?.id ?? "";

export function WarehouseSelect({ value, onChange, warehouses, label = "Warehouse", branchId, allowAll, disabled }: {
  value: string; onChange: (id: string) => void; warehouses: Warehouse[]; label?: string; branchId?: string; allowAll?: boolean; disabled?: boolean;
}) {
  const list = warehouses.filter((w) => (w.isActive || w.id === value) && (!branchId || w.branchId === branchId));
  return (
    <Field label={label}>
      <select aria-label={label} value={value} onChange={(e) => onChange(e.target.value)} disabled={disabled}>
        <option value="">{allowAll ? "All warehouses" : "Select warehouse…"}</option>
        {list.map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name} ({w.branchCode})</option>)}
      </select>
    </Field>
  );
}

/** Bare item select for line tables; "" means a free-text (non-item) line when allowNone is set. */
export function ItemSelect({ value, onChange, items, ariaLabel, allowNone, noneLabel = "— No item —", filter }: {
  value: string; onChange: (item: Item | null) => void; items: Item[]; ariaLabel: string; allowNone?: boolean; noneLabel?: string; filter?: (i: Item) => boolean;
}) {
  const list = items.filter((i) => i.id === value || !filter || filter(i));
  return (
    <select aria-label={ariaLabel} value={value} onChange={(e) => onChange(items.find((i) => i.id === e.target.value) ?? null)}>
      <option value="">{allowNone ? noneLabel : "Select item…"}</option>
      {list.map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}{i.type === "Service" ? " (service)" : ""}</option>)}
    </select>
  );
}

export const itemTypeBadge = (i: { type: string }) => i.type === "Stock" ? <Badge tone="info">Stock</Badge> : <Badge>Service</Badge>;

/** Link to the source document of a stock movement. */
export function SourceLink({ type, id, number }: { type: string; id: string; number: string | null }) {
  const c = useCompany();
  const path = { GoodsReceipt: "goods-receipts", Delivery: "deliveries", CustomerNote: "customer-notes", StockAdjustment: "stock-adjustments", StockTransfer: "stock-transfers", SupplierDebitNote: "supplier-debit-notes" }[type];
  const label = number ?? SOURCE_LABEL[type] ?? type;
  return path ? <Link href={`${c.path}/${path}/${id}`}>{label}</Link> : <>{label}</>;
}

/** Stock movements a document created (and any reversals), for its detail page. Shown only to inventory viewers. */
export function DocumentMovements({ sourceType, sourceId, refreshKey }: { sourceType: string; sourceId: string; refreshKey?: string }) {
  const c = useCompany();
  const allowed = c.has("inventory.view");
  const { data } = useApi<MovementRow[]>(allowed ? `${c.base}/inventory/document-movements${qs({ sourceType, sourceId, v: refreshKey })}` : null);
  if (!allowed || !data || data.length === 0) return null;
  return (
    <div className="card">
      <div className="card-body"><h2>Stock movements</h2><p className="muted small">Every movement is append-only; a cancellation adds an opposite entry.</p></div>
      <div className="table-wrap"><table>
        <thead><tr><th>Date</th><th>Warehouse</th><th>Batch</th><th className="num">In</th><th className="num">Out</th><th className="num">Unit cost</th><th className="num">Value</th><th /></tr></thead>
        <tbody>{data.map((m) => (
          <tr key={m.id}><td>{date(m.date)}</td><td className="mono">{m.warehouseCode}</td><td className="mono">{m.batchNo}</td>
            <td className="num">{m.inQuantity ? qtyFmt(m.inQuantity) : ""}</td><td className="num">{m.outQuantity ? qtyFmt(m.outQuantity) : ""}</td>
            <td className="num">{money(m.unitCost)}</td><td className="num">{money(m.value)}</td><td>{m.isReversal && <Badge tone="warn">Reversal</Badge>}</td></tr>
        ))}</tbody>
      </table></div>
    </div>
  );
}
