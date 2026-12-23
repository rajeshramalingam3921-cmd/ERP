"use client";
import { useSearchParams } from "next/navigation";
import { Suspense, useMemo, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, fyRange, money, qtyFmt, SOURCE_LABEL } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { MovementLedger } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { ItemSelect, SourceLink, useItems, useWarehouses, WarehouseSelect } from "@/components/inventory";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

function Movements() {
  const tl = useT();
  const c = useCompany();
  const sp = useSearchParams();
  const fy = useMemo(() => fyRange(c.company.financialYearStartMonth), [c.company.financialYearStartMonth]);
  const { items } = useItems(true);
  const { warehouses } = useWarehouses();
  const [itemId, setItemId] = useState(sp.get("item") ?? "");
  const [warehouseId, setWarehouseId] = useState(sp.get("warehouse") ?? "");
  const [from, setFrom] = useState(fy.from);
  const [to, setTo] = useState(fy.to);
  const { data, error, loading } = useApi<MovementLedger>(itemId ? `${c.base}/inventory/movements${qs({ itemId, warehouseId, from, to })}` : null);
  return (
    <>
      <PageHeader title="Inventory movement ledger" subtitle="Every stock movement of an item with its source document, running quantity and value."
        actions={<div className="row gap-sm"><ExportButtons path={`${c.base}/inventory/movements${qs({ itemId, warehouseId, from, to })}`} name="stock-movements" disabled={!itemId} /><Button onClick={() => window.print()}>{tl("Print / PDF")}</Button></div>} />
      <div className="filters">
        <Field label="Item"><ItemSelect ariaLabel={tl("Item")} value={itemId} items={items} filter={(i) => i.type === "Stock"} onChange={(i) => setItemId(i?.id ?? "")} /></Field>
        <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} allowAll />
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
      </div>
      <Alert>{error}</Alert>
      {!itemId ? <Empty title="Choose an item to see its movements." /> : loading && !data ? <Loading /> : data && <div className="card">
        <div className="card-body"><h2>{data.itemCode} · {data.itemName}</h2></div>
        {data.rows.length === 0 && <Empty title="No movements in this period." />}
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Date")}</th><th>{tl("Document")}</th><th>{tl("Type")}</th><th>{tl("Warehouse")}</th><th>{tl("Batch")}</th><th className="num">{tl("In")}</th><th className="num">{tl("Out")}</th>
            <th className="num">{tl("Unit cost")}</th><th className="num">{tl("Value")}</th><th className="num">{tl("Balance qty")}</th><th className="num">{tl("Balance value")}</th></tr></thead>
          <tbody>
            <tr><td colSpan={9}>{tl("Opening balance")}</td><td className="num">{qtyFmt(data.openingQuantity)}</td><td className="num">{money(data.openingValue)}</td></tr>
            {data.rows.map((m) => (
              <tr key={m.id}>
                <td>{date(m.date)}</td><td className="mono"><SourceLink type={m.sourceType} id={m.sourceId} number={m.sourceNumber} /></td>
                <td>{tl(SOURCE_LABEL[m.sourceType] ?? m.sourceType)}{m.isReversal && <> <Badge tone="warn">{tl("Reversal")}</Badge></>}</td>
                <td className="mono">{m.warehouseCode}</td><td className="mono">{m.batchNo}</td>
                <td className="num">{m.inQuantity ? qtyFmt(m.inQuantity) : ""}</td><td className="num">{m.outQuantity ? qtyFmt(m.outQuantity) : ""}</td>
                <td className="num">{money(m.unitCost)}</td><td className="num">{money(m.value)}</td>
                <td className="num">{qtyFmt(m.balanceQuantity)}</td><td className="num">{money(m.balanceValue)}</td>
              </tr>
            ))}
          </tbody>
          <tfoot><tr><td colSpan={5}>{tl("Closing ({unit})", { unit: data.unit })}</td><td className="num">{qtyFmt(data.inQuantity)}</td><td className="num">{qtyFmt(data.outQuantity)}</td><td /><td />
            <td className="num"><strong>{qtyFmt(data.closingQuantity)}</strong></td><td className="num"><strong>{money(data.closingValue)}</strong></td></tr></tfoot>
        </table></div>
      </div>}
    </>
  );
}

export default function MovementsPage() { return <Suspense fallback={<Loading />}><Movements /></Suspense>; }
