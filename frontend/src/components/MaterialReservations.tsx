"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime, parseDecimal, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Modal } from "./ui";
import { ItemSelect, useItems } from "./inventory";
import { useT } from "@/lib/i18n";

export type MaterialReservation = {
  id: string; branchId: string; itemId: string; itemCode: string; itemName: string; sourceType: "ProductionOrder" | "MaintenanceWorkOrder"; sourceId: string;
  sourceNumber: string | null; requiredDate: string | null; quantity: number; issuedQuantity: number; remaining: number; requested: number;
  status: "Open" | "Closed"; closedAt: string | null; closeReason: string | null;
};
type Result = { lines: MaterialReservation[]; shortfalls: string[] };

/**
 * Hard reservations held for a production order or maintenance work order. Shown only when the company has hard stock reservations on;
 * the backend decides who may reserve or release.
 */
export function MaterialReservations({ kind, sourceId, active }: { kind: "production" | "maintenance"; sourceId: string; active: boolean }) {
  const tl = useT();
  const c = useCompany();
  const enabled = !!c.company.hardStockReservations && c.has("inventory.view");
  const { data, reload } = useApi<MaterialReservation[]>(enabled ? `${c.base}/material-reservations?sourceId=${sourceId}` : null);
  const act = useAction();
  const [shortfalls, setShortfalls] = useState<string[]>([]);
  const [release, setRelease] = useState<string | null>(null);
  const [edit, setEdit] = useState<{ itemId: string; qty: string }[] | null>(null);
  const { items } = useItems();
  if (!enabled) return null;
  const canReserve = kind === "production" ? c.has("inventory.adjust") : c.has("maintenance.manage");
  const rows = data ?? [];
  const open = rows.filter((r) => r.status === "Open");

  const reserveProduction = () => act.run(async () => {
    const r = await api<Result>(`${c.base}/manufacturing/orders/${sourceId}/reserve`, { method: "POST" });
    setShortfalls(r.shortfalls); await reload();
  }, tl("Materials reserved."));
  const saveSpares = () => act.run(async () => {
    if (!edit) return;
    const lines = [];
    for (const l of edit.filter((x) => x.itemId)) {
      const q = parseDecimal(l.qty, 3);
      if (q === null || q <= 0) { act.setError(tl("Enter a positive quantity (up to 3 decimals) for each spare.")); return; }
      lines.push({ itemId: l.itemId, quantity: q });
    }
    if (lines.length === 0) { act.setError(tl("Add at least one spare part.")); return; }
    const r = await api<Result>(`${c.base}/maintenance/work-orders/${sourceId}/reservations`, { method: "PUT", body: { lines } });
    setShortfalls(r.shortfalls); setEdit(null); await reload();
  }, tl("Spares reserved."));
  const doRelease = () => act.run(async () => {
    await api(`${c.base}/material-reservations/${sourceId}/release`, { method: "POST", body: { reason: release ?? "" } });
    setRelease(null); setShortfalls([]); await reload();
  }, tl("Reservation released."));

  return (
    <div className="card no-print" aria-label={tl("Material reservations")}>
      <div className="card-head"><h2>{tl("Reserved stock")}</h2>
        {canReserve && active && <div className="row gap-sm">
          {kind === "production"
            ? <Button busy={act.busy} onClick={() => void reserveProduction()}>{rows.length ? tl("Re-check reservation") : tl("Reserve materials")}</Button>
            : <Button onClick={() => setEdit(rows.length ? rows.filter((r) => r.status === "Open").map((r) => ({ itemId: r.itemId, qty: String(r.quantity) })) : [{ itemId: "", qty: "1" }])}>
                {open.length ? tl("Change spares") : tl("Reserve spares")}</Button>}
          {open.some((r) => r.remaining > 0) && <Button variant="ghost" onClick={() => setRelease("")}>{tl("Release")}</Button>}
        </div>}
      </div>
      <div className="card-body stack">
        {!(edit || release !== null) && act.error && <Alert>{act.error}</Alert>}
        {act.notice && <Alert kind="success">{act.notice}</Alert>}
        {shortfalls.length > 0 && <Alert kind="warning">{tl("Not enough free stock in this branch: {shortfalls}. Reserve again once stock arrives.", { shortfalls: shortfalls.join("; ") })}</Alert>}
        <p className="small muted">{tl("Reserved stock in this branch cannot be dispatched to sales orders or issued to other production or work orders. Issues to this order use it up; completing or cancelling the order releases the rest.")}</p>
        {rows.length === 0 ? <p className="muted">{tl("Nothing reserved.")}</p> : <div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Item")}</th><th className="num">{tl("Needed")}</th><th className="num">{tl("Reserved")}</th><th className="num">{tl("Issued")}</th><th className="num">{tl("Still held")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>{rows.map((r) => (
            <tr key={r.id}><td><strong>{r.itemCode}</strong> · {r.itemName}</td><td className="num">{qtyFmt(r.requested)}</td><td className="num">{qtyFmt(r.quantity)}</td>
              <td className="num">{qtyFmt(r.issuedQuantity)}</td><td className="num">{qtyFmt(r.remaining)}</td>
              <td>{r.status === "Open" ? (r.quantity < r.requested ? <Badge tone="warn">{tl("Short")}</Badge> : <Badge tone="good">{tl("Held")}</Badge>)
                : <span title={r.closeReason ? tl(r.closeReason) : undefined}><Badge>{tl("Closed")}</Badge> <span className="small muted">{r.closedAt ? dateTime(r.closedAt) : ""}{r.closeReason ? ` · ${tl(r.closeReason)}` : ""}</span></span>}</td></tr>
          ))}</tbody></table></div>}
      </div>
      <Modal title="Spares to reserve" open={edit !== null} onClose={() => setEdit(null)}
        footer={<><Button onClick={() => setEdit(null)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy} onClick={() => void saveSpares()}>{tl("Reserve")}</Button></>}>
        {edit && <div className="stack"><Alert>{act.error}</Alert>
          <p className="small muted">{tl("Enter the total quantity this job needs; spares already issued count towards it. Removing a line releases what is not yet issued.")}</p>
          <table className="table"><thead><tr><th>{tl("Spare")}</th><th className="num">{tl("Total needed")}</th><th /></tr></thead>
            <tbody>{edit.map((l, i) => (
              <tr key={i}>
                <td><ItemSelect ariaLabel={tl("Spare {n}", { n: i + 1 })} value={l.itemId} items={items} filter={(it) => it.type === "Stock"}
                  onChange={(it) => setEdit(edit.map((x, j) => j === i ? { ...x, itemId: it?.id ?? "" } : x))} /></td>
                <td className="num"><input aria-label={tl("Spare {n} quantity", { n: i + 1 })} inputMode="decimal" value={l.qty} onChange={(e) => setEdit(edit.map((x, j) => j === i ? { ...x, qty: e.target.value } : x))} /></td>
                <td><Button variant="ghost" onClick={() => setEdit(edit.filter((_, j) => j !== i))}>{tl("Remove")}</Button></td>
              </tr>))}</tbody></table>
          <div><Button onClick={() => setEdit([...edit, { itemId: "", qty: "1" }])}>{tl("Add spare")}</Button></div>
        </div>}
      </Modal>
      <Modal title="Release reservation" open={release !== null} onClose={() => setRelease(null)}
        footer={<><Button onClick={() => setRelease(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} disabled={!release?.trim()} onClick={() => void doRelease()}>{tl("Release")}</Button></>}>
        <div className="stack"><Alert>{act.error}</Alert>
          <p>{tl("The stock still held becomes free for other orders.")}</p>
          <label className="field"><span>{tl("Reason")}</span><input aria-label={tl("Release reason")} value={release ?? ""} maxLength={500} onChange={(e) => setRelease(e.target.value)} /></label>
        </div>
      </Modal>
    </div>
  );
}
