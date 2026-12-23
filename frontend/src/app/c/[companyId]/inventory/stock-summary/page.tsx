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
import { useT } from "@/lib/i18n";

export default function StockSummaryPage() {
  const tl = useT();
  const c = useCompany();
  const { warehouses } = useWarehouses();
  const { categories } = useCategories();
  const [asOf, setAsOf] = useState(todayIso());
  const [warehouseId, setWarehouseId] = useState("");
  const [categoryId, setCategoryId] = useState("");
  const { data, error, loading } = useApi<StockSummary>(`${c.base}/inventory/stock-summary${qs({ asOf, warehouseId, categoryId })}`);
  return (
    <>
      <PageHeader title="Stock summary & valuation" subtitle={c.company.inventoryValuationMethod === "Fifo" ? tl("Quantity and value by item and warehouse, valued by FIFO.") : tl("Quantity and value by item and warehouse, valued by weighted average.")}
        actions={<Button onClick={() => window.print()}>{tl("Print / PDF")}</Button>} />
      <div className="filters">
        <Field label="As of"><input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>
        <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} allowAll />
        <Field label="Category"><select value={categoryId} onChange={(e) => setCategoryId(e.target.value)}><option value="">{tl("All")}</option>
          {categories.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
        <ExportButtons path={`${c.base}/inventory/stock-summary${qs({ asOf, warehouseId, categoryId })}`} name="stock-valuation" />
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        {data.reconciliation && (data.reconciled
          ? <Alert kind="success">{tl("Stock value {amount} agrees with the inventory ledgers.", { amount: rupees(data.totalValue) })}</Alert>
          : <Alert kind="warning">{tl("Stock value differs from the inventory ledgers:")}{" "}{data.reconciliation.filter((r) => r.difference !== 0).map((r) => tl("{account}: stock {stock} vs ledger {ledger}", { account: `${r.accountCode} ${r.accountName}`, stock: rupees(r.stockValue), ledger: rupees(r.ledgerBalance) })).join("; ")}.</Alert>)}
        <div className="card">
          {data.rows.length === 0 ? <Empty title="No stock on hand." /> : <div className="table-wrap"><table>
            <thead><tr><th>{tl("SKU")}</th><th>{tl("Item")}</th><th>{tl("Category")}</th><th>{tl("Warehouse")}</th><th className="num">{tl("Quantity")}</th><th className="num">{tl("Average cost")}</th><th className="num">{tl("Value")}</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={`${r.itemId}-${r.warehouseId}`}>
                <td className="mono"><Link href={`${c.path}/inventory/movements?item=${r.itemId}&warehouse=${r.warehouseId}`}>{r.itemCode}</Link></td>
                <td>{r.itemName}</td><td>{r.category}</td><td className="mono">{r.warehouseCode}</td>
                <td className="num">{qtyFmt(r.quantity)} {r.unit}</td><td className="num">{money(r.averageCost)}</td><td className="num">{money(r.value)}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={6}>{tl("Total stock value")}</td><td className="num"><strong>{money(data.totalValue)}</strong></td></tr></tfoot>
          </table></div>}
        </div>
        {data.reconciliation && data.reconciliation.length > 0 && <div className="card">
          <div className="card-body"><h2>{tl("Reconciliation with the general ledger")}</h2></div>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Inventory ledger")}</th><th className="num">{tl("Stock value")}</th><th className="num">{tl("Ledger balance")}</th><th className="num">{tl("Difference")}</th></tr></thead>
            <tbody>{data.reconciliation.map((r) => (
              <tr key={r.accountId}><td>{r.accountCode} · {r.accountName}</td><td className="num">{money(r.stockValue)}</td><td className="num">{money(r.ledgerBalance)}</td>
                <td className={`num ${r.difference !== 0 ? "neg" : ""}`}>{money(r.difference)}</td></tr>
            ))}</tbody>
          </table></div>
          <div className="card-body muted small">{tl("Shown for the whole company (no warehouse or category filter).")}</div>
        </div>}
      </>}
    </>
  );
}
