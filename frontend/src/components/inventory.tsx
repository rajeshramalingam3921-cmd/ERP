"use client";
import Link from "@/components/Link";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, SOURCE_LABEL } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Item, ItemCategory, MovementRow, Paged, SerialNumber, Unit, Warehouse } from "@/lib/types";
import { Badge, Field } from "./ui";
import { useT } from "@/lib/i18n";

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
  const tl = useT();
  const list = warehouses.filter((w) => (w.isActive || w.id === value) && (!branchId || w.branchId === branchId));
  return (
    <Field label={label}>
      <select aria-label={tl(label)} value={value} onChange={(e) => onChange(e.target.value)} disabled={disabled}>
        <option value="">{allowAll ? tl("All warehouses") : tl("Select warehouse…")}</option>
        {list.map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name} ({w.branchCode})</option>)}
      </select>
    </Field>
  );
}

/** Bare item select for line tables; "" means a free-text (non-item) line when allowNone is set. */
export function ItemSelect({ value, onChange, items, ariaLabel, allowNone, noneLabel, filter }: {
  value: string; onChange: (item: Item | null) => void; items: Item[]; ariaLabel: string; allowNone?: boolean; noneLabel?: string; filter?: (i: Item) => boolean;
}) {
  const tl = useT();
  const list = items.filter((i) => i.id === value || !filter || filter(i));
  return (
    <select aria-label={ariaLabel} value={value} onChange={(e) => onChange(items.find((i) => i.id === e.target.value) ?? null)}>
      <option value="">{allowNone ? noneLabel ?? tl("— No item —") : tl("Select item…")}</option>
      {list.map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}{i.type === "Service" ? tl(" (service)") : ""}</option>)}
    </select>
  );
}

export const itemTypeBadge = (i: { type: string }) => i.type === "Stock" ? <Badge tone="info">Stock</Badge> : <Badge>Service</Badge>;

/** Link to the source document of a stock movement. */
export function SourceLink({ type, id, number }: { type: string; id: string; number: string | null }) {
  const c = useCompany();
  const path = { GoodsReceipt: "goods-receipts", Delivery: "deliveries", CustomerNote: "customer-notes", StockAdjustment: "stock-adjustments", StockTransfer: "stock-transfers", SupplierDebitNote: "supplier-debit-notes", LandedCost: "landed-costs" }[type];
  const tl = useT();
  const label = number ?? tl(SOURCE_LABEL[type] ?? type);
  return path ? <Link href={`${c.path}/${path}/${id}`}>{label}</Link> : <>{label}</>;
}

/** Stock movements a document created (and any reversals), for its detail page. Shown only to inventory viewers. */
export function DocumentMovements({ sourceType, sourceId, refreshKey }: { sourceType: string; sourceId: string; refreshKey?: string }) {
  const tl = useT();
  const c = useCompany();
  const allowed = c.has("inventory.view");
  const { data } = useApi<MovementRow[]>(allowed ? `${c.base}/inventory/document-movements${qs({ sourceType, sourceId, v: refreshKey })}` : null);
  if (!allowed || !data || data.length === 0) return null;
  return (
    <div className="card">
      <div className="card-body"><h2>{tl("Stock movements")}</h2><p className="muted small">{tl("Every movement is append-only; a cancellation adds an opposite entry.")}</p></div>
      <div className="table-wrap"><table>
        <thead><tr><th>{tl("Date")}</th><th>{tl("Warehouse")}</th><th>{tl("Batch")}</th><th className="num">{tl("In")}</th><th className="num">{tl("Out")}</th><th className="num">{tl("Unit cost")}</th><th className="num">{tl("Value")}</th><th /></tr></thead>
        <tbody>{data.map((m) => (
          <tr key={m.id}><td>{date(m.date)}</td><td className="mono">{m.warehouseCode}</td><td className="mono">{m.batchNo}</td>
            <td className="num">{m.inQuantity ? qtyFmt(m.inQuantity) : ""}</td><td className="num">{m.outQuantity ? qtyFmt(m.outQuantity) : ""}</td>
            <td className="num">{money(m.unitCost)}</td><td className="num">{money(m.value)}</td><td>{m.isReversal && <Badge tone="warn">{tl("Reversal")}</Badge>}</td></tr>
        ))}</tbody>
      </table></div>
    </div>
  );
}

/**
 * Unit cell for document lines. Items with alternate units offer the stock unit and each alternate unit (the server converts to the
 * stock unit); other item lines are always in the stock unit; free-text lines take any unit text.
 */
export function LineUnitInput({ item, value, onChange, ariaLabel }: { item: Item | undefined; value: string; onChange: (uom: string) => void; ariaLabel: string }) {
  const alts = item?.alternateUnits ?? [];
  if (item && alts.length > 0) {
    return (
      <select aria-label={ariaLabel} value={value || item.unitCode} onChange={(e) => onChange(e.target.value)}>
        <option value={item.unitCode}>{item.unitCode}</option>
        {alts.map((a) => <option key={a.unitId} value={a.unitCode}>{a.unitCode} (= {qtyFmt(a.factor)} {item.unitCode})</option>)}
      </select>
    );
  }
  return <input aria-label={ariaLabel} value={value} disabled={!!item} onChange={(e) => onChange(e.target.value.toUpperCase())} maxLength={20} />;
}

/** "2 BOX = 24 NOS" for a line in an alternate unit; nothing when the line is in the stock unit. */
export const stockEquivalent = (qty: number, uom: string, factor: number | undefined, stockUnit: string | undefined) =>
  factor && factor !== 1 && stockUnit ? `= ${qtyFmt(Math.round(qty * factor * 1000) / 1000)} ${stockUnit}` : "";

/** Serial numbers typed one per line or separated by commas. */
export const parseSerials = (s: string) => s.split(/[\s,;]+/).map((x) => x.trim().toUpperCase()).filter(Boolean);

/** In-stock serials of an item in a warehouse, for pickers on issue documents. */
export function useInStockSerials(itemId: string | null | undefined, warehouseId: string | null | undefined) {
  const c = useCompany();
  const { data } = useApi<Paged<SerialNumber>>(itemId && warehouseId && c.has("inventory.view")
    ? `${c.base}/serial-numbers${qs({ itemId, warehouseId, status: "InStock", pageSize: 500 })}` : null);
  return data?.items ?? [];
}

/** Text area for serial numbers with a count check and, on issues, the in-stock serials to pick from. */
export function SerialInput({ value, onChange, needed, ariaLabel, available }: {
  value: string; onChange: (v: string) => void; needed: number | null; ariaLabel: string; available?: SerialNumber[];
}) {
  const tl = useT();
  const list = parseSerials(value);
  const add = (sn: string) => { if (!list.includes(sn)) onChange([...list, sn].join("\n")); };
  return (
    <div className="serials">
      <textarea aria-label={ariaLabel} rows={2} value={value} onChange={(e) => onChange(e.target.value)} placeholder={tl("One serial per unit")} />
      <div className={`small ${needed !== null && list.length !== needed ? "text-bad" : "muted"}`}>{needed !== null ? tl("{count} of {needed} serial(s)", { count: list.length, needed: qtyFmt(needed) }) : tl("{count} serial(s)", { count: list.length })}</div>
      {available && available.length > 0 && (
        <div className="small">{tl("In stock:")}{" "}{available.filter((s) => !list.includes(s.serialNo)).slice(0, 50).map((s) => (
          <button key={s.id} type="button" className="link-button" onClick={() => add(s.serialNo)}>{s.serialNo}</button>
        ))}</div>
      )}
    </div>
  );
}

/** Serial entry for one line: on issues (warehouseId given) the in-stock serials of the item there are offered to pick. */
export function SerialPick({ itemId, warehouseId, ariaLabel, value, onChange, needed }: {
  itemId: string | null; warehouseId: string | null; ariaLabel: string; value: string; onChange: (v: string) => void; needed: number | null;
}) {
  const available = useInStockSerials(itemId, warehouseId);
  return <SerialInput ariaLabel={ariaLabel} value={value} onChange={onChange} needed={needed} available={warehouseId ? available : undefined} />;
}
