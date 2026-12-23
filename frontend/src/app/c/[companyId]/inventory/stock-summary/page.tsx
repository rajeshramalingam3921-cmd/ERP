"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, qtyFmt, rupees, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { StockSummary } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useCategories, useWarehouses, WarehouseSelect } from "@/components/inventory";

export default function StockSummaryPage() {
  const c = useCompany();
  const { warehouses } = useWarehouses();
  const { categories } = useCategories();
  const [asOf, setAsOf] = useState(todayIso());
  const [warehouseId, setWarehouseId] = useState("");
  const [categoryId, setCategoryId] = useState("");
  const { data, error, loading } = useApi<StockSummary>(`${c.base}/inventory/stock-summary${qs({ asOf, warehouseId, categoryId })}`);
  return (
    <>
      <PageHeader title="Stock summary & valuation" subtitle={`Quantity and value by item and warehouse, valued by ${c.company.inventoryValuationMethod === "Fifo" ? "FIFO" : "weighted average"}.`}
        actions={<Button onClick={() => window.print()}>Print / PDF</Button>} />
      <div className="filters">
        <Field label="As of"><input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>
        <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} allowAll />
        <Field label="Category"><select value={categoryId} onChange={(e) => setCategoryId(e.target.value)}><option value="">All</option>
          {categories.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
        <ExportButtons path={`${c.base}/inventory/stock-summary${qs({ asOf, warehouseId, categoryId })}`} name="stock-valuation" />
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        {data.reconciliation && (data.reconciled
          ? <Alert kind="success">Stock value {rupees(data.totalValue)} agrees with the inventory ledgers.</Alert>
          : <Alert kind="warning">Stock value differs from the inventory ledgers: {data.reconciliation.filter((r) => r.difference !== 0).map((r) => `${r.accountCode} ${r.accountName}: stock ${rupees(r.stockValue)} vs ledger ${rupees(r.ledgerBalance)}`).join("; ")}.</Alert>)}
        <div className="card">
          {data.rows.length === 0 ? <Empty title="No stock on hand." /> : <div className="table-wrap"><table>
            <thead><tr><th>SKU</th><th>Item</th><th>Category</th><th>Warehouse</th><th className="num">Quantity</th><th className="num">Average cost</th><th className="num">Value</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={`${r.itemId}-${r.warehouseId}`}>
                <td className="mono"><Link href={`${c.path}/inventory/movements?item=${r.itemId}&warehouse=${r.warehouseId}`}>{r.itemCode}</Link></td>
                <td>{r.itemName}</td><td>{r.category}</td><td className="mono">{r.warehouseCode}</td>
                <td className="num">{qtyFmt(r.quantity)} {r.unit}</td><td className="num">{money(r.averageCost)}</td><td className="num">{money(r.value)}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={6}>Total stock value</td><td className="num"><strong>{money(data.totalValue)}</strong></td></tr></tfoot>
          </table></div>}
        </div>
        {data.reconciliation && data.reconciliation.length > 0 && <div className="card">
          <div className="card-body"><h2>Reconciliation with the general ledger</h2></div>
          <div className="table-wrap"><table>
            <thead><tr><th>Inventory ledger</th><th className="num">Stock value</th><th className="num">Ledger balance</th><th className="num">Difference</th></tr></thead>
            <tbody>{data.reconciliation.map((r) => (
              <tr key={r.accountId}><td>{r.accountCode} · {r.accountName}</td><td className="num">{money(r.stockValue)}</td><td className="num">{money(r.ledgerBalance)}</td>
                <td className={`num ${r.difference !== 0 ? "neg" : ""}`}>{money(r.difference)}</td></tr>
            ))}</tbody>
          </table></div>
          <div className="card-body muted small">Shown for the whole company (no warehouse or category filter).</div>
        </div>}
      </>}
    </>
  );
}
