"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime, parseDecimal, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { DeliveryPacking as Packing, PickList } from "@/lib/types";
import type { WarehouseBin } from "@/lib/phase10Types";
import { Alert, Button, Field, Modal, StatusBadge } from "@/components/ui";
import { rich, useT } from "@/lib/i18n";

/**
 * Pick list and packages of a delivery challan. The server decides what is allowed (a live pick list freezes the challan, dispatch needs it
 * picked, and once anything is packed everything must be packed); this card only shows the state and sends the steps.
 */
export function DeliveryPacking({ deliveryId, warehouseId, onChanged }: { deliveryId: string; warehouseId: string | null; onChanged: () => void }) {
  const tl = useT();
  const c = useCompany();
  const base = `${c.base}/deliveries/${deliveryId}`;
  const { data: p, reload, setData } = useApi<Packing>(`${base}/packing`, { written: true });
  const { data: bins } = useApi<WarehouseBin[]>(warehouseId && c.has("inventory.view") ? `${c.base}/warehouse-bins?warehouseId=${warehouseId}` : null);
  const [picking, setPicking] = useState<Record<string, { qty: string; bin: string }> | null>(null);
  const [packOpen, setPackOpen] = useState(false);
  const [cancelOpen, setCancelOpen] = useState(false);
  const [cancelReason, setCancelReason] = useState("");
  const [pkg, setPkg] = useState({ type: "Carton", gross: "", net: "", dimensions: "", marks: "" });
  const [contents, setContents] = useState<Record<string, string>>({});
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  if (!p) return null;
  const draft = p.deliveryStatus === "Draft";
  const can = draft && c.has("sales.deliver");
  const pl = p.pickList;
  const changed = () => { void reload(); onChanged(); };
  const hasStock = p.lines.some((l) => l.isStock);

  const createPick = () => act.run(async () => {
    await api<PickList>(`${base}/pick-list`, { method: "POST", headers: { "Idempotency-Key": key.current } });
    key.current = newIdempotencyKey(); changed();
  });
  const startPick = (list: PickList) => {
    act.setError(null);
    setPicking(Object.fromEntries(list.lines.map((l) => [l.id, { qty: String(l.requiredQuantity), bin: l.binId ?? "" }])));
  };
  const confirmPick = (list: PickList) => act.run(async () => {
    const lines = list.lines.map((l) => ({ lineId: l.id, pickedQuantity: parseDecimal(picking?.[l.id]?.qty ?? "", 3) ?? 0, binId: picking?.[l.id]?.bin || null }));
    await api(`${c.base}/pick-lists/${list.id}/confirm`, { method: "POST", body: { lines } });
    setPicking(null); changed();
  });
  const cancelPick = (list: PickList) => act.run(async () => {
    await api(`${c.base}/pick-lists/${list.id}/cancel`, { method: "POST", body: { reason: cancelReason || null } });
    setCancelOpen(false); setCancelReason(""); changed();
  });
  const startPack = () => {
    act.setError(null);
    setPkg({ type: "Carton", gross: "", net: "", dimensions: "", marks: "" });
    setContents(Object.fromEntries(p.lines.map((l) => [l.deliveryLineId, String(Math.max(0, l.quantity - l.packedQuantity))])));
    setPackOpen(true);
  };
  const addPackage = () => act.run(async () => {
    const lines = p.lines.map((l) => ({ deliveryLineId: l.deliveryLineId, quantity: parseDecimal(contents[l.deliveryLineId] ?? "", 3) ?? 0 })).filter((x) => x.quantity > 0);
    setData(await api<Packing>(`${base}/packages`, { method: "POST", body: {
      packageType: pkg.type, grossWeightKg: parseDecimal(pkg.gross, 3), netWeightKg: pkg.net ? parseDecimal(pkg.net, 3) : null,
      dimensions: pkg.dimensions || null, marks: pkg.marks || null, lines } }));
    setPackOpen(false); onChanged();
  });
  const removePackage = (id: string) => act.run(async () => { setData(await api<Packing>(`${base}/packages/${id}`, { method: "DELETE" })); onChanged(); });

  return (
    <div className="card" aria-label={tl("Picking and packing")}>
      <div className="card-head"><h2>{tl("Picking and packing")}</h2>
        <div className="row-actions">
          {can && hasStock && !pl && p.packages.length === 0 && <Button busy={act.busy} onClick={() => void createPick()}>{tl("Create pick list")}</Button>}
          {can && (!pl || pl.status === "Picked") && p.packages.length < 500 && <Button onClick={startPack}>{tl("Add package")}</Button>}
          {p.packages.length > 0 && <Button variant="ghost" onClick={() => window.print()}>{tl("Print packing list")}</Button>}
        </div>
      </div>
      <Alert>{!packOpen && act.error}</Alert>
      {draft && p.blocker && <Alert kind="info">{p.blocker}</Alert>}
      {pl ? (
        <div className="card-body">
          <p><strong>{tl("Pick list {number}", { number: pl.number })}</strong> <StatusBadge status={pl.status} />{" "}{rich(tl("· warehouse {code}"), { code: <span className="mono">{pl.warehouseCode}</span> })}
            {pl.pickedAt && <>{" "}{tl("· picked {date}", { date: dateTime(pl.pickedAt) })}</>}</p>
          <div className="table-wrap"><table data-testid="pick-list">
            <thead><tr><th>#</th><th>{tl("Item")}</th><th>{tl("Bin")}</th><th>{tl("Batch")}</th><th className="num">{tl("To pick")}</th><th className="num">{tl("Picked")}</th></tr></thead>
            <tbody>{pl.lines.map((l) => (
              <tr key={l.id}>
                <td className="muted">{l.lineNo}</td><td><span className="mono">{l.itemCode}</span> {l.description}</td>
                <td>{picking ? (
                  <select aria-label={tl("Bin line {n}", { n: l.lineNo })} value={picking[l.id]?.bin ?? ""} onChange={(e) => setPicking({ ...picking, [l.id]: { ...picking[l.id], bin: e.target.value } })}>
                    <option value="">—</option>
                    {(bins ?? []).filter((b) => b.isActive).map((b) => <option key={b.id} value={b.id}>{b.code}</option>)}
                  </select>) : <span className="mono">{l.binCode ?? "—"}</span>}</td>
                <td className="mono">{l.batchNo ?? "—"}</td>
                <td className="num">{qtyFmt(l.requiredQuantity)} {l.uom}</td>
                <td className="num">{picking ? (
                  <input aria-label={tl("Picked line {n}", { n: l.lineNo })} inputMode="decimal" style={{ width: 90 }} value={picking[l.id]?.qty ?? ""}
                    onChange={(e) => setPicking({ ...picking, [l.id]: { ...picking[l.id], qty: e.target.value } })} />) : qtyFmt(l.pickedQuantity)}</td>
              </tr>))}</tbody>
          </table></div>
          {can && pl.status === "Open" && (picking
            ? <div className="row-actions"><Button variant="primary" busy={act.busy} onClick={() => void confirmPick(pl)}>{tl("Confirm picked")}</Button><Button onClick={() => setPicking(null)}>{tl("Back")}</Button></div>
            : <div className="row-actions"><Button variant="primary" onClick={() => startPick(pl)}>{tl("Record picking")}</Button>
                <Button variant="ghost" onClick={() => setCancelOpen(true)}>{tl("Cancel pick list")}</Button></div>)}
          {can && pl.status === "Picked" && p.packages.length === 0 && <div className="row-actions"><Button variant="ghost" onClick={() => setCancelOpen(true)}>{tl("Cancel pick list")}</Button></div>}
        </div>
      ) : <div className="card-body muted">{hasStock ? tl("No pick list.") : tl("No stock items to pick.")}</div>}
      {p.cancelledPickLists.length > 0 && <div className="card-body small muted">
        {tl("Cancelled:")}{" "}{p.cancelledPickLists.map((x) => `${x.number}${x.cancelReason ? ` (${x.cancelReason})` : ""}`).join(", ")}</div>}

      {p.packages.length > 0 && (
        <div className="table-wrap"><table data-testid="packages">
          <thead><tr><th>{tl("Package")}</th><th>{tl("Contents")}</th><th className="num">{tl("Gross kg")}</th><th className="num">{tl("Net kg")}</th><th>{tl("Dimensions")}</th><th>{tl("Marks")}</th><th className="no-print"></th></tr></thead>
          <tbody>{p.packages.map((k) => (
            <tr key={k.id}>
              <td>{k.packageNo}. {k.packageType}</td>
              <td>{k.lines.map((l) => <div key={l.deliveryLineId} className="small">{l.lineNo}. {l.description} × {qtyFmt(l.quantity)} {l.uom}</div>)}</td>
              <td className="num">{qtyFmt(k.grossWeightKg)}</td><td className="num">{k.netWeightKg != null ? qtyFmt(k.netWeightKg) : "—"}</td>
              <td>{k.dimensions ?? "—"}</td><td>{k.marks ?? "—"}</td>
              <td className="no-print">{can && <Button variant="ghost" busy={act.busy} onClick={() => void removePackage(k.id)}>{tl("Remove package")}{" "}{k.packageNo}</Button>}</td>
            </tr>))}
            <tr className="group-row"><td>{p.packages.length === 1 ? tl("1 package") : tl("{count} packages", { count: p.packages.length })}</td><td></td>
              <td className="num" data-testid="gross-weight">{qtyFmt(p.totalGrossWeightKg)}</td><td colSpan={4}></td></tr>
          </tbody>
        </table></div>
      )}
      {p.packages.length > 0 && <div className="card-body small">
        {tl("Packed:")}{" "}{p.lines.map((l) => tl("line {n} {packed}/{quantity}", { n: l.lineNo, packed: qtyFmt(l.packedQuantity), quantity: qtyFmt(l.quantity) })).join(" · ")}</div>}

      <Modal title="Add package" open={packOpen} onClose={() => setPackOpen(false)}
        footer={<><Button onClick={() => setPackOpen(false)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy} onClick={() => void addPackage()}>{tl("Save package")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Package type"><input value={pkg.type} maxLength={40} onChange={(e) => setPkg({ ...pkg, type: e.target.value })} /></Field>
          <Field label="Gross weight (kg)"><input inputMode="decimal" value={pkg.gross} onChange={(e) => setPkg({ ...pkg, gross: e.target.value })} /></Field>
          <Field label="Net weight (kg)"><input inputMode="decimal" value={pkg.net} onChange={(e) => setPkg({ ...pkg, net: e.target.value })} /></Field>
          <Field label="Dimensions"><input value={pkg.dimensions} maxLength={60} placeholder={tl("40x30x30 cm")} onChange={(e) => setPkg({ ...pkg, dimensions: e.target.value })} /></Field>
          <Field label="Marks"><input value={pkg.marks} maxLength={200} onChange={(e) => setPkg({ ...pkg, marks: e.target.value })} /></Field>
        </div>
        <table><thead><tr><th>{tl("Line")}</th><th className="num">{tl("Left to pack")}</th><th className="num">{tl("In this package")}</th></tr></thead>
          <tbody>{p.lines.map((l) => (
            <tr key={l.deliveryLineId}><td>{l.lineNo}. {l.description}</td><td className="num">{qtyFmt(l.quantity - l.packedQuantity)} {l.uom}</td>
              <td className="num"><input aria-label={tl("Pack line {n}", { n: l.lineNo })} inputMode="decimal" style={{ width: 90 }} value={contents[l.deliveryLineId] ?? ""}
                onChange={(e) => setContents({ ...contents, [l.deliveryLineId]: e.target.value })} /></td></tr>))}</tbody></table>
      </Modal>
      {pl && <Modal title={tl("Cancel pick list {number}", { number: pl.number })} open={cancelOpen} onClose={() => setCancelOpen(false)}
        footer={<><Button onClick={() => setCancelOpen(false)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} onClick={() => void cancelPick(pl)}>{tl("Cancel pick list")}</Button></>}>
        <p>{tl("The challan can be edited again once the pick list is cancelled. Put any picked goods back first.")}</p>
        <Field label="Reason"><input value={cancelReason} maxLength={500} onChange={(e) => setCancelReason(e.target.value)} /></Field>
      </Modal>}
    </div>
  );
}
