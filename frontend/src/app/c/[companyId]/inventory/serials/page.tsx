"use client";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, SOURCE_LABEL } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, SerialHistory, SerialNumber } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { ItemSelect, SourceLink, useItems, useWarehouses, WarehouseSelect } from "@/components/inventory";

export default function SerialsPage() {
  const c = useCompany();
  const { items } = useItems(true);
  const { warehouses } = useWarehouses();
  const [itemId, setItemId] = useState("");
  const [warehouseId, setWarehouseId] = useState("");
  const [status, setStatus] = useState("");
  const [search, setSearch] = useState("");
  const [debounced, setDebounced] = useState("");
  const [page, setPage] = useState(1);
  const [history, setHistory] = useState<string | null>(null);
  useEffect(() => { const t = setTimeout(() => setDebounced(search), 300); return () => clearTimeout(t); }, [search]);
  useEffect(() => setPage(1), [itemId, warehouseId, status, debounced]);
  const { data, error, loading } = useApi<Paged<SerialNumber>>(`${c.base}/serial-numbers${qs({ itemId, warehouseId, status, search: debounced, page, pageSize: 50 })}`);
  return (
    <>
      <PageHeader title="Serial numbers" subtitle="Where each serial-tracked unit is, and its full history from receipt to sale." />
      <div className="filters">
        <Field label="Item"><ItemSelect ariaLabel="Item" value={itemId} items={items} allowNone noneLabel="All serial-tracked items" filter={(i) => i.trackSerial}
          onChange={(it) => setItemId(it?.id ?? "")} /></Field>
        <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} allowAll />
        <Field label="Status"><select aria-label="Serial status" value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All</option>
          <option value="InStock">In stock</option><option value="InTransit">In transit</option><option value="Out">Out</option></select></Field>
        <Field label="Serial"><input type="search" aria-label="Search serial" value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Serial number" /></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No serial numbers found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>Serial</th><th>Item</th><th>Status</th><th>Warehouse</th><th>Last change</th><th /></tr></thead>
            <tbody>{data.items.map((s) => (
              <tr key={s.id}><td className="mono">{s.serialNo}</td><td><span className="mono">{s.itemCode}</span> {s.itemName}</td><td><StatusBadge status={s.status} /></td>
                <td className="mono">{s.warehouseCode}</td><td>{dateTime(s.updatedAt)}</td>
                <td><Button variant="ghost" onClick={() => setHistory(s.serialNo)}>History</Button></td></tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
      {history && <History serialNo={history} itemId={itemId} onClose={() => setHistory(null)} />}
    </>
  );
}

function History({ serialNo, itemId, onClose }: { serialNo: string; itemId: string; onClose: () => void }) {
  const c = useCompany();
  const { data, error, loading } = useApi<SerialHistory[]>(`${c.base}/serial-numbers/history${qs({ serialNo, itemId })}`);
  return (
    <div className="card">
      <div className="card-body row gap-sm"><h2 style={{ margin: 0 }}>History of {serialNo}</h2><Button variant="ghost" onClick={onClose}>Close</Button></div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : (data ?? []).map((h) => (
        <div key={h.serial.id}>
          <div className="card-body"><span className="mono">{h.serial.itemCode}</span> {h.serial.itemName} · <StatusBadge status={h.serial.status} /> {h.serial.warehouseCode && <>in {h.serial.warehouseCode}</>}
            {h.note && <div className="muted small">{h.note}</div>}</div>
          <div className="table-wrap"><table>
            <thead><tr><th>Date</th><th>Document</th><th>Type</th><th>Warehouse</th><th>Direction</th></tr></thead>
            <tbody>{h.movements.map((m) => (
              <tr key={m.movementId}><td>{date(m.date)}</td><td><SourceLink type={m.sourceType} id={m.sourceId} number={m.sourceNumber} /></td>
                <td>{SOURCE_LABEL[m.sourceType] ?? m.sourceType}{m.isReversal && " (reversal)"}</td><td className="mono">{m.warehouseCode}</td><td>{m.direction}</td></tr>
            ))}</tbody>
          </table></div>
        </div>
      ))}
    </div>
  );
}
