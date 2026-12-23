"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseDecimal, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { COUNT_STATUS, type CycleCount } from "@/lib/enterpriseP3Types";
import { Alert, Badge, Button, Loading, PageHeader } from "@/components/ui";

type Entry = { counted: string; unitCost: string; note: string };

export default function CycleCountPage() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<CycleCount>(`${c.base}/cycle-counts/${id}`);
  const [entries, setEntries] = useState<Record<string, Entry>>({});
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  useEffect(() => {
    if (!data) return;
    setEntries(Object.fromEntries(data.lines.map((l) => [l.id, {
      counted: l.countedQuantity === null ? "" : String(l.countedQuantity), unitCost: l.unitCost === null ? "" : String(l.unitCost), note: l.note ?? "" }])));
  }, [data]);
  if (loading && !data) return <Loading />;
  if (error || !data) return <Alert>{error ?? "Count sheet not found."}</Alert>;
  const open = data.status === "Open";
  const can = c.has("inventory.adjust") && open;
  const set = (lineId: string, patch: Partial<Entry>) => setEntries({ ...entries, [lineId]: { ...entries[lineId], ...patch } });

  /** The entered counts, or null (with the error shown) when a value is not a valid number. */
  const body = () => {
    const lines = [];
    for (const l of data.lines) {
      const e = entries[l.id] ?? { counted: "", unitCost: "", note: "" };
      const counted = e.counted.trim() === "" ? null : parseDecimal(e.counted, 3);
      if (e.counted.trim() !== "" && counted === null) { act.setError(`Line ${l.lineNo}: enter a valid quantity (up to 3 decimals).`); return null; }
      const cost = e.unitCost.trim() === "" ? null : parseDecimal(e.unitCost, 4);
      if (e.unitCost.trim() !== "" && cost === null) { act.setError(`Line ${l.lineNo}: enter a valid unit cost (up to 4 decimals).`); return null; }
      lines.push({ lineId: l.id, countedQuantity: counted, unitCost: cost, note: e.note.trim() || null });
    }
    return { lines };
  };
  const save = () => { const b = body(); if (b) void act.run(async () => { await api(`${c.base}/cycle-counts/${id}/counts`, { method: "PUT", body: b }); await reload(); setNotice("Counts saved."); }); };
  const submit = () => { const b = body(); if (b) void act.run(async () => {
    await api(`${c.base}/cycle-counts/${id}/counts`, { method: "PUT", body: b });
    const r = await api<CycleCount>(`${c.base}/cycle-counts/${id}/submit`, { method: "POST" });
    await reload();
    setNotice(r.adjustmentStatus === "Posted" ? `Posted as stock adjustment ${r.adjustmentNumber}.` : `Stock adjustment ${r.adjustmentNumber} is waiting for approval.`);
  }); };
  const cancel = () => act.run(async () => { await api(`${c.base}/cycle-counts/${id}/cancel`, { method: "POST" }); await reload(); setNotice("Count sheet cancelled."); });
  const st = COUNT_STATUS[data.status];

  return (
    <>
      <PageHeader title={`Count sheet ${data.number ?? ""}`}
        subtitle={<><Badge tone={st.tone}>{st.label}</Badge> &nbsp;{data.warehouseCode} · {date(data.countDate)}{data.blind && " · blind count"}</>}
        actions={can && <>
          <Button busy={act.busy} onClick={save}>Save counts</Button>
          <Button variant="primary" busy={act.busy} onClick={submit}>Submit count</Button>
          <Button busy={act.busy} onClick={() => void cancel()}>Cancel sheet</Button>
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {data.adjustmentId && <Alert kind="info">Stock adjustment <Link href={`${c.path}/stock-adjustments/${data.adjustmentId}`}>{data.adjustmentNumber}</Link> · {data.adjustmentStatus}
        {data.adjustmentValue !== null && data.adjustmentStatus === "Posted" && <> · value change {money(data.adjustmentValue)}</>}</Alert>}
      {open && <p className="small muted">Enter what is on the shelf, including zero for items not found. Submitting creates a physical-count stock adjustment: the book quantity is
        read again when it posts, and the difference is valued at the current average cost (enter a unit cost only for a surplus of an item that has no stock).</p>}
      <div className="card"><div className="table-wrap"><table>
        <thead><tr><th>#</th><th>Item</th><th>Class</th><th className="num">Book</th><th className="num">Counted</th><th className="num">Difference</th><th className="num">Unit cost</th><th>Note</th></tr></thead>
        <tbody>{data.lines.map((l) => {
          const e = entries[l.id] ?? { counted: "", unitCost: "", note: "" };
          return (
            <tr key={l.id}>
              <td>{l.lineNo}</td><td><span className="mono">{l.itemCode}</span> · {l.itemName}</td><td>{l.abcClass}</td>
              <td className="num">{l.bookQuantity === null ? <span className="muted">hidden</span> : `${qtyFmt(l.bookQuantity)} ${l.unit}`}</td>
              <td className="num">{can ? <input aria-label={`Counted ${l.itemCode}`} inputMode="decimal" className="num" value={e.counted} onChange={(ev) => set(l.id, { counted: ev.target.value })} />
                : l.countedQuantity === null ? "" : qtyFmt(l.countedQuantity)}</td>
              <td className="num">{l.difference === null ? "" : l.difference === 0 ? "0" : <Badge tone={l.difference < 0 ? "bad" : "warn"}>{l.difference > 0 ? "+" : ""}{qtyFmt(l.difference)}</Badge>}</td>
              <td className="num">{can ? <input aria-label={`Unit cost ${l.itemCode}`} inputMode="decimal" className="num" value={e.unitCost} onChange={(ev) => set(l.id, { unitCost: ev.target.value })} />
                : l.unitCost === null ? "" : money(l.unitCost)}</td>
              <td>{can ? <input aria-label={`Note ${l.itemCode}`} maxLength={200} value={e.note} onChange={(ev) => set(l.id, { note: ev.target.value })} /> : l.note ?? ""}</td>
            </tr>
          );
        })}</tbody>
      </table></div></div>
    </>
  );
}
