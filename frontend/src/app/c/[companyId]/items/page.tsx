"use client";
import Link from "@/components/Link";
import { useEffect, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, parseDecimal, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Account, Item, Paged } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Pagination, Tabs } from "@/components/ui";
import { AccountSelect } from "@/components/purchasing";
import { GST_RATES } from "@/components/PurchaseOrderForm";
import { itemTypeBadge, useCategories, useUnits, useWarehouses } from "@/components/inventory";

type TabId = "items" | "units" | "categories" | "warehouses";

export default function ItemsPage() {
  const [tab, setTab] = useState<TabId>("items");
  return (
    <>
      <PageHeader title="Items" subtitle="Item and product master: SKU, barcode, unit, GST, batch/expiry tracking, reorder levels and ledgers." />
      <Tabs tabs={[{ id: "items", label: "Items" }, { id: "units", label: "Units" }, { id: "categories", label: "Categories" }, { id: "warehouses", label: "Warehouses" }]}
        value={tab} onChange={setTab} />
      {tab === "items" ? <ItemsTab /> : tab === "units" ? <UnitsTab /> : tab === "categories" ? <CategoriesTab /> : <WarehousesTab />}
    </>
  );
}

type Form = {
  code: string; barcode: string; name: string; description: string; categoryId: string; unitId: string; type: "Stock" | "Service"; hsnCode: string; gstRate: string;
  salesRate: string; purchaseRate: string; trackBatch: boolean; trackExpiry: boolean; reorderLevel: string; reorderQuantity: string; inventoryAccountId: string;
  cogsAccountId: string; incomeAccountId: string; expenseAccountId: string; isActive: boolean; trackSerial: boolean; inspectionRequired: boolean; alts: { unitId: string; factor: string }[];
};
const empty: Form = { code: "", barcode: "", name: "", description: "", categoryId: "", unitId: "", type: "Stock", hsnCode: "", gstRate: "18", salesRate: "", purchaseRate: "",
  trackBatch: false, trackExpiry: false, reorderLevel: "0", reorderQuantity: "0", inventoryAccountId: "", cogsAccountId: "", incomeAccountId: "", expenseAccountId: "", isActive: true, trackSerial: false, inspectionRequired: false, alts: [] };

const ledgers = (accounts: Account[], pred: (a: Account) => boolean) => accounts.filter((a) => !a.isGroup && (a.isActive) && pred(a));

function ItemsTab() {
  const c = useCompany();
  const { units } = useUnits();
  const { categories } = useCategories();
  const [search, setSearch] = useState("");
  const [debounced, setDebounced] = useState("");
  const [type, setType] = useState("");
  const [categoryId, setCategoryId] = useState("");
  const [active, setActive] = useState("true");
  const [page, setPage] = useState(1);
  const [editing, setEditing] = useState<Item | "new" | null>(null);
  const [f, setF] = useState<Form>(empty);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  useEffect(() => { const t = setTimeout(() => setDebounced(search), 300); return () => clearTimeout(t); }, [search]);
  useEffect(() => setPage(1), [debounced, type, categoryId, active]);
  const { data, error, loading, reload } = useApi<Paged<Item>>(`${c.base}/items${qs({ search: debounced, type, categoryId, active, page, pageSize: 25 })}`);
  const canManage = c.has("items.manage");
  const locked = editing !== null && editing !== "new" && editing.hasMovements;

  // Units load when this page opens; a new-item form opened before they arrive gets the default unit once they do.
  const defaultUnit = units.find((u) => u.code === "NOS")?.id ?? units[0]?.id;
  useEffect(() => {
    if (editing === "new" && defaultUnit) setF((x) => (x.unitId ? x : { ...x, unitId: defaultUnit }));
  }, [editing, defaultUnit]);

  const open = (x: Item | "new") => {
    setEditing(x); act.setError(null);
    setF(x === "new" ? { ...empty, unitId: units.find((u) => u.code === "NOS")?.id ?? units[0]?.id ?? "" } : {
      code: x.code, barcode: x.barcode ?? "", name: x.name, description: x.description ?? "", categoryId: x.categoryId ?? "", unitId: x.unitId, type: x.type,
      hsnCode: x.hsnCode ?? "", gstRate: String(x.gstRate), salesRate: x.salesRate === null ? "" : String(x.salesRate), purchaseRate: x.purchaseRate === null ? "" : String(x.purchaseRate),
      trackBatch: x.trackBatch, trackExpiry: x.trackExpiry, reorderLevel: String(x.reorderLevel), reorderQuantity: String(x.reorderQuantity),
      inventoryAccountId: x.inventoryAccountId ?? "", cogsAccountId: x.cogsAccountId ?? "", incomeAccountId: x.incomeAccountId ?? "", expenseAccountId: x.expenseAccountId ?? "", isActive: x.isActive,
      trackSerial: x.trackSerial, inspectionRequired: x.inspectionRequired ?? false, alts: (x.alternateUnits ?? []).map((a) => ({ unitId: a.unitId, factor: String(a.factor) })),
    });
  };

  const save = () => {
    if (!f.code.trim() || !f.name.trim()) return act.setError("SKU code and name are required.");
    if (!f.unitId) return act.setError("Choose a unit of measurement.");
    const num = (s: string, d: number) => (s.trim() === "" ? null : parseDecimal(s, d));
    const salesRate = num(f.salesRate, 4), purchaseRate = num(f.purchaseRate, 4), reorderLevel = num(f.reorderLevel || "0", 3), reorderQuantity = num(f.reorderQuantity || "0", 3);
    if ((f.salesRate.trim() && salesRate === null) || (f.purchaseRate.trim() && purchaseRate === null)) return act.setError("Rates must be numbers with at most 4 decimals.");
    if (reorderLevel === null || reorderQuantity === null) return act.setError("Reorder level and quantity must be numbers with at most 3 decimals.");
    const alts = f.alts.filter((a) => a.unitId || a.factor.trim());
    const alternateUnits = alts.map((a) => ({ unitId: a.unitId, factor: parseDecimal(a.factor, 6) }));
    if (alternateUnits.some((a) => !a.unitId || a.factor === null || a.factor <= 0)) return act.setError("Each alternate unit needs a unit and a factor greater than 0 (up to 6 decimals).");
    void act.run(async () => {
      const stock = f.type === "Stock";
      const body = {
        code: f.code.trim(), barcode: f.barcode.trim() || null, name: f.name.trim(), description: f.description.trim() || null, categoryId: f.categoryId || null,
        unitId: f.unitId, type: f.type, hsnCode: f.hsnCode.trim() || null, gstRate: Number(f.gstRate), salesRate, purchaseRate,
        trackBatch: stock && (f.trackBatch || f.trackExpiry), trackExpiry: stock && f.trackExpiry, reorderLevel: stock ? reorderLevel : 0, reorderQuantity: stock ? reorderQuantity : 0,
        inventoryAccountId: stock ? f.inventoryAccountId || null : null, cogsAccountId: stock ? f.cogsAccountId || null : null,
        incomeAccountId: f.incomeAccountId || null, expenseAccountId: f.expenseAccountId || null, isActive: f.isActive,
        trackSerial: stock && f.trackSerial, inspectionRequired: stock && f.inspectionRequired, alternateUnits: stock ? alternateUnits : [],
      };
      if (editing === "new") await api(`${c.base}/items`, { method: "POST", body });
      else if (editing) await api(`${c.base}/items/${editing.id}`, { method: "PUT", body });
      setNotice(editing === "new" ? "Item created." : "Item updated.");
      setEditing(null); await reload();
    });
  };

  const stock = f.type === "Stock";
  return (
    <>
      <div className="filters">
        <Field label="Search"><input type="search" placeholder="SKU, barcode or name" value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
        <Field label="Type"><select value={type} onChange={(e) => setType(e.target.value)}><option value="">All</option><option value="Stock">Stock</option><option value="Service">Service</option></select></Field>
        <Field label="Category"><select value={categoryId} onChange={(e) => setCategoryId(e.target.value)}><option value="">All</option>
          {categories.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
        <Field label="Status"><select value={active} onChange={(e) => setActive(e.target.value)}><option value="true">Active</option><option value="false">Inactive</option><option value="">All</option></select></Field>
        {canManage && <Button variant="primary" onClick={() => open("new")}>New item</Button>}
      </div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No items found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>SKU</th><th>Name</th><th>Type</th><th>Category</th><th>Unit</th><th className="num">GST %</th><th className="num">On hand</th><th className="num">Stock value</th><th>Tracking</th><th>Status</th><th /></tr></thead>
            <tbody>{data.items.map((x) => (
              <tr key={x.id}>
                <td className="mono">{x.code}{x.barcode && <div className="muted small">{x.barcode}</div>}</td>
                <td>{x.name}</td><td>{itemTypeBadge(x)}</td><td>{x.categoryName}</td><td>{x.unitCode}</td><td className="num">{x.gstRate}</td>
                <td className="num">{x.type === "Stock" ? qtyFmt(x.onHand) : ""}{x.type === "Stock" && x.reorderLevel > 0 && x.onHand <= x.reorderLevel && <> <Badge tone="warn">Reorder</Badge></>}</td>
                <td className="num">{x.type === "Stock" ? money(x.stockValue) : ""}</td>
                <td className="small">{[x.trackBatch && "Batch", x.trackExpiry && "Expiry", x.trackSerial && "Serial", x.inspectionRequired && "QC"].filter(Boolean).join(" + ")}
                  {(x.alternateUnits ?? []).length > 0 && <div className="muted">{(x.alternateUnits ?? []).map((a) => `1 ${a.unitCode} = ${qtyFmt(a.factor)} ${x.unitCode}`).join(", ")}</div>}</td>
                <td>{x.isActive ? <Badge tone="good">Active</Badge> : <Badge>Inactive</Badge>}</td>
                <td className="row gap-sm">
                  {x.type === "Stock" && c.has("inventory.view") && <Link href={`${c.path}/inventory/movements?item=${x.id}`}>Ledger</Link>}
                  {canManage && <Button variant="ghost" onClick={() => open(x)}>Edit</Button>}
                </td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>

      <Modal title={editing === "new" ? "New item" : "Edit item"} open={editing !== null} onClose={() => setEditing(null)} size="lg"
        footer={<><Button onClick={() => setEditing(null)}>Cancel</Button><Button variant="primary" busy={act.busy} onClick={save}>Save</Button></>}>
        <Alert>{act.error}</Alert>
        {locked && <Alert kind="info">This item has stock movements: its type, unit, batch tracking and inventory ledger can no longer change.</Alert>}
        <div className="form-grid">
          <Field label="SKU code"><input value={f.code} onChange={(e) => setF({ ...f, code: e.target.value.toUpperCase() })} maxLength={40} /></Field>
          <Field label="Barcode"><input value={f.barcode} onChange={(e) => setF({ ...f, barcode: e.target.value })} maxLength={50} /></Field>
          <Field label="Name"><input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} maxLength={200} /></Field>
          <Field label="Type"><select value={f.type} disabled={locked} onChange={(e) => setF({ ...f, type: e.target.value as Form["type"] })}>
            <option value="Stock">Stock (tracked in warehouses)</option><option value="Service">Service (not stocked)</option></select></Field>
          <Field label="Category"><select value={f.categoryId} onChange={(e) => setF({ ...f, categoryId: e.target.value })}><option value="">—</option>
            {categories.filter((x) => x.isActive || x.id === f.categoryId).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
          <Field label="Unit"><select value={f.unitId} disabled={locked} onChange={(e) => setF({ ...f, unitId: e.target.value })}><option value="">Select…</option>
            {units.filter((u) => u.isActive || u.id === f.unitId).map((u) => <option key={u.id} value={u.id}>{u.code} · {u.name}</option>)}</select></Field>
          <Field label="HSN/SAC"><input value={f.hsnCode} onChange={(e) => setF({ ...f, hsnCode: e.target.value })} maxLength={10} /></Field>
          <Field label="GST rate"><select value={f.gstRate} onChange={(e) => setF({ ...f, gstRate: e.target.value })}>{GST_RATES.map((g) => <option key={g} value={g}>{g}%</option>)}</select></Field>
          <Field label="Sales rate"><input inputMode="decimal" value={f.salesRate} onChange={(e) => setF({ ...f, salesRate: e.target.value })} /></Field>
          <Field label="Purchase rate"><input inputMode="decimal" value={f.purchaseRate} onChange={(e) => setF({ ...f, purchaseRate: e.target.value })} /></Field>
          {stock && <>
            <Field label="Reorder level"><input inputMode="decimal" value={f.reorderLevel} onChange={(e) => setF({ ...f, reorderLevel: e.target.value })} /></Field>
            <Field label="Reorder quantity"><input inputMode="decimal" value={f.reorderQuantity} onChange={(e) => setF({ ...f, reorderQuantity: e.target.value })} /></Field>
            <label className="check field"><input type="checkbox" checked={f.trackBatch || f.trackExpiry} disabled={locked || f.trackExpiry} onChange={(e) => setF({ ...f, trackBatch: e.target.checked })} /> Track batches</label>
            <label className="check field"><input type="checkbox" checked={f.trackExpiry} disabled={locked && !f.trackBatch} onChange={(e) => setF({ ...f, trackExpiry: e.target.checked, trackBatch: f.trackBatch || e.target.checked })} /> Track expiry dates</label>
            <label className="check field"><input type="checkbox" aria-label="Track serial numbers" checked={f.trackSerial} disabled={locked} onChange={(e) => setF({ ...f, trackSerial: e.target.checked })} /> Track serial numbers (one per unit)</label>
            <label className="check field"><input type="checkbox" aria-label="Inspection required" checked={f.inspectionRequired} onChange={(e) => setF({ ...f, inspectionRequired: e.target.checked })} /> Inspection required (receipts wait in quality stock for a usage decision)</label>
            <AccountSelect label="Inventory ledger" ariaLabel="Inventory ledger" value={f.inventoryAccountId} onChange={(v) => setF({ ...f, inventoryAccountId: v })}
              accounts={ledgers(c.accounts, (a) => a.subtype === "Inventory")} />
            <AccountSelect label="Cost of goods sold ledger" ariaLabel="COGS ledger" value={f.cogsAccountId} onChange={(v) => setF({ ...f, cogsAccountId: v })}
              accounts={ledgers(c.accounts, (a) => a.type === "Expense")} />
          </>}
          <AccountSelect label="Sales income ledger" ariaLabel="Income ledger" value={f.incomeAccountId} onChange={(v) => setF({ ...f, incomeAccountId: v })}
            accounts={ledgers(c.accounts, (a) => a.type === "Income")} />
          {!stock && <AccountSelect label="Purchase expense ledger" ariaLabel="Expense ledger" value={f.expenseAccountId} onChange={(v) => setF({ ...f, expenseAccountId: v })}
            accounts={ledgers(c.accounts, (a) => a.type === "Expense" || (a.type === "Asset" && a.subtype === "None"))} />}
          {stock && <div className="field wide">
            <span className="field-label">Alternate units (purchase/sale units converted to the stock unit)</span>
            {f.alts.map((a, i) => (
              <div key={i} className="row gap-sm">
                <span>1</span>
                <select aria-label={`Alternate unit ${i + 1}`} value={a.unitId} onChange={(e) => setF({ ...f, alts: f.alts.map((x, j) => (j === i ? { ...x, unitId: e.target.value } : x)) })}>
                  <option value="">Unit…</option>
                  {units.filter((u) => u.id !== f.unitId && (u.isActive || u.id === a.unitId)).map((u) => <option key={u.id} value={u.id}>{u.code}</option>)}
                </select>
                <span>=</span>
                <input aria-label={`Alternate unit ${i + 1} factor`} inputMode="decimal" style={{ width: 110 }} value={a.factor} onChange={(e) => setF({ ...f, alts: f.alts.map((x, j) => (j === i ? { ...x, factor: e.target.value } : x)) })} />
                <span>{units.find((u) => u.id === f.unitId)?.code ?? "stock units"}</span>
                <Button variant="ghost" onClick={() => setF({ ...f, alts: f.alts.filter((_, j) => j !== i) })}>Remove</Button>
              </div>
            ))}
            <div><Button variant="ghost" onClick={() => setF({ ...f, alts: [...f.alts, { unitId: "", factor: "" }] })}>Add alternate unit</Button></div>
          </div>}
          <Field label="Description" wide><textarea value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} maxLength={1000} /></Field>
          <label className="check field"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} /> Active</label>
        </div>
        {stock && <p className="muted small">Blank ledgers default to the company&apos;s inventory (1150-type) and cost-of-goods-sold accounts.</p>}
      </Modal>
    </>
  );
}

/** Small code/name master tabs share one editor. */
function SimpleMaster<T extends { id: string; code: string; name: string; isActive: boolean }>({ title, path, rows, reload, extra, columns, toBody, emptyExtra }: {
  title: string; path: string; rows: T[]; reload: () => Promise<void> | void;
  extra?: (f: Record<string, string | boolean>, set: (p: Record<string, string | boolean>) => void, row: T | null) => React.ReactNode;
  columns?: { head: string; cell: (r: T) => React.ReactNode }[]; toBody?: (f: Record<string, string | boolean>) => Record<string, unknown>;
  emptyExtra?: (row: T | null) => Record<string, string | boolean>;
}) {
  const c = useCompany();
  const canManage = c.has("items.manage");
  const [editing, setEditing] = useState<T | "new" | null>(null);
  const [f, setF] = useState<Record<string, string | boolean>>({});
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const open = (x: T | "new") => {
    setEditing(x); act.setError(null);
    const row = x === "new" ? null : x;
    setF({ code: row?.code ?? "", name: row?.name ?? "", isActive: row?.isActive ?? true, ...(emptyExtra?.(row) ?? {}) });
  };
  const save = () => {
    if (!String(f.code).trim() || !String(f.name).trim()) return act.setError("Code and name are required.");
    void act.run(async () => {
      const body = { code: String(f.code).trim().toUpperCase(), name: String(f.name).trim(), isActive: !!f.isActive, ...(toBody?.(f) ?? {}) };
      if (editing === "new") await api(`${c.base}/${path}`, { method: "POST", body });
      else if (editing) await api(`${c.base}/${path}/${editing.id}`, { method: "PUT", body });
      setNotice("Saved."); setEditing(null); await reload();
    });
  };
  return (
    <>
      {canManage && <div className="filters"><Button variant="primary" onClick={() => open("new")}>New {title.toLowerCase()}</Button></div>}
      <Alert kind="success">{notice}</Alert>
      <div className="card">{rows.length === 0 ? <Empty title={`No ${title.toLowerCase()}s yet.`} /> : <div className="table-wrap"><table>
        <thead><tr><th>Code</th><th>Name</th>{columns?.map((x) => <th key={x.head}>{x.head}</th>)}<th>Status</th><th /></tr></thead>
        <tbody>{rows.map((r) => (
          <tr key={r.id}><td className="mono">{r.code}</td><td>{r.name}</td>{columns?.map((x) => <td key={x.head}>{x.cell(r)}</td>)}
            <td>{r.isActive ? <Badge tone="good">Active</Badge> : <Badge>Inactive</Badge>}</td>
            <td>{canManage && <Button variant="ghost" onClick={() => open(r)}>Edit</Button>}</td></tr>
        ))}</tbody>
      </table></div>}</div>
      <Modal title={editing === "new" ? `New ${title.toLowerCase()}` : `Edit ${title.toLowerCase()}`} open={editing !== null} onClose={() => setEditing(null)}
        footer={<><Button onClick={() => setEditing(null)}>Cancel</Button><Button variant="primary" busy={act.busy} onClick={save}>Save</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Code"><input value={String(f.code ?? "")} onChange={(e) => setF({ ...f, code: e.target.value.toUpperCase() })} maxLength={20} /></Field>
          <Field label="Name"><input value={String(f.name ?? "")} onChange={(e) => setF({ ...f, name: e.target.value })} maxLength={200} /></Field>
          {extra?.(f, (p) => setF({ ...f, ...p }), editing === "new" ? null : editing)}
          <label className="check field"><input type="checkbox" checked={!!f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} /> Active</label>
        </div>
      </Modal>
    </>
  );
}

function UnitsTab() {
  const { units, reload } = useUnits();
  return <SimpleMaster title="Unit" path="units" rows={units} reload={reload}
    columns={[{ head: "Fractions", cell: (u) => (u.allowsFraction ? "Allowed (up to 3 decimals)" : "Whole numbers only") }]}
    emptyExtra={(u) => ({ allowsFraction: u?.allowsFraction ?? false })} toBody={(f) => ({ allowsFraction: !!f.allowsFraction })}
    extra={(f, set) => <label className="check field"><input type="checkbox" checked={!!f.allowsFraction} onChange={(e) => set({ allowsFraction: e.target.checked })} /> Allow fractional quantities</label>} />;
}

function CategoriesTab() {
  const { categories, reload } = useCategories();
  return <SimpleMaster title="Category" path="item-categories" rows={categories} reload={reload} />;
}

function WarehousesTab() {
  const c = useCompany();
  const { warehouses, reload } = useWarehouses();
  const branches = c.branches.filter((b) => b.isActive);
  return <SimpleMaster title="Warehouse" path="warehouses" rows={warehouses} reload={reload}
    columns={[{ head: "Branch", cell: (w) => w.branchCode }, { head: "Address", cell: (w) => <span className="small">{w.address}</span> }]}
    emptyExtra={(w) => ({ branchId: w?.branchId ?? branches.find((b) => b.isHeadOffice)?.id ?? branches[0]?.id ?? "", address: w?.address ?? "" })}
    toBody={(f) => ({ branchId: f.branchId, address: String(f.address).trim() || null })}
    extra={(f, set, row) => <>
      <Field label="Branch"><select value={String(f.branchId)} disabled={!!row} onChange={(e) => set({ branchId: e.target.value })}>
        {branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</select></Field>
      <Field label="Address" wide><textarea value={String(f.address ?? "")} onChange={(e) => set({ address: e.target.value })} maxLength={1000} /></Field>
    </>} />;
}
