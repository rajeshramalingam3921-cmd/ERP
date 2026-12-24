"use client";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, SOURCE_LABEL } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, SerialHistory, SerialNumber } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { ItemSelect, SourceLink, useItems, useWarehouses, WarehouseSelect } from "@/components/inventory";
import { useT } from "@/lib/i18n";

export default function SerialsPage() {
  const tl = useT();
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
        <Field label="Item"><ItemSelect ariaLabel={tl("Item")} value={itemId} items={items} allowNone noneLabel={tl("All serial-tracked items")} filter={(i) => i.trackSerial}
          onChange={(it) => setItemId(it?.id ?? "")} /></Field>
        <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} allowAll />
        <Field label="Status"><select aria-label={tl("Serial status")} value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
          <option value="InStock">{tl("In stock")}</option><option value="InTransit">{tl("In transit")}</option><option value="Out">{tl("Out")}</option></select></Field>
        <Field label="Serial"><input type="search" aria-label={tl("Search serial")} value={search} onChange={(e) => setSearch(e.target.value)} placeholder={tl("Serial number")} /></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No serial numbers found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Serial")}</th><th>{tl("Item")}</th><th>{tl("Status")}</th><th>{tl("Warehouse")}</th><th>{tl("Last change")}</th><th /></tr></thead>
            <tbody>{data.items.map((s) => (
              <tr key={s.id}><td className="mono">{s.serialNo}</td><td><span className="mono">{s.itemCode}</span> {s.itemName}</td><td><StatusBadge status={s.status} /></td>
                <td className="mono">{s.warehouseCode}</td><td>{dateTime(s.updatedAt)}</td>
                <td><Button variant="ghost" onClick={() => setHistory(s.serialNo)}>{tl("History")}</Button></td></tr>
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
  const tl = useT();
  const c = useCompany();
  const { data, error, loading } = useApi<SerialHistory[]>(`${c.base}/serial-numbers/history${qs({ serialNo, itemId })}`, { written: true });
  return (
    <div className="card">
      <div className="card-body row gap-sm"><h2 style={{ margin: 0 }}>{tl("History of {serial}", { serial: serialNo })}</h2><Button variant="ghost" onClick={onClose}>{tl("Close")}</Button></div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : (data ?? []).map((h) => (
        <div key={h.serial.id}>
          <div className="card-body"><span className="mono">{h.serial.itemCode}</span> {h.serial.itemName} · <StatusBadge status={h.serial.status} /> {h.serial.warehouseCode && tl("in {warehouse}", { warehouse: h.serial.warehouseCode })}
            {h.note && <div className="muted small">{h.note}</div>}</div>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Document")}</th><th>{tl("Type")}</th><th>{tl("Warehouse")}</th><th>{tl("Direction")}</th></tr></thead>
            <tbody>{h.movements.map((m) => (
              <tr key={m.movementId}><td>{date(m.date)}</td><td><SourceLink type={m.sourceType} id={m.sourceId} number={m.sourceNumber} /></td>
                <td>{tl(SOURCE_LABEL[m.sourceType] ?? m.sourceType)}{m.isReversal && tl(" (reversal)")}</td><td className="mono">{m.warehouseCode}</td><td>{tl(m.direction)}</td></tr>
            ))}</tbody>
          </table></div>
        </div>
      ))}
    </div>
  );
}
