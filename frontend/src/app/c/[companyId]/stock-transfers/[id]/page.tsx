"use client";
import { useParams } from "next/navigation";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, parseDecimal, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { StockTransfer } from "@/lib/types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { AccountSelect, docAction, ReasonModal } from "@/components/purchasing";
import { DocumentMovements, parseSerials, SerialInput } from "@/components/inventory";
import { StockTransferForm } from "@/components/StockTransferForm";
import { useT } from "@/lib/i18n";

export default function StockTransferDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data: t, error, loading, setData } = useApi<StockTransfer>(`${c.base}/stock-transfers/${id}`);
  const [editing, setEditing] = useState(false);
  const [cancel, setCancel] = useState(false);
  const [receiving, setReceiving] = useState(false);
  const [writeOff, setWriteOff] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !t) return <Loading />;
  if (error || !t) return <Alert>{error ?? tl("Stock transfer not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: string) => act.run(async () => {
    setData(await docAction<StockTransfer>(`${c.base}/stock-transfers/${t.id}/${action}`, body)); setCancel(false); setWriteOff(false); setNotice(msg ?? null);
  });
  if (editing) return <>
    <PageHeader title={tl("Edit {number}", { number: t.number })} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    <StockTransferForm existing={t} onSaved={(x) => { setData(x); setEditing(false); setNotice(tl("Saved.")); }} />
  </>;
  const can = c.has("inventory.transfer");
  const twoStep = t.mode === "TwoStep";
  const open = t.lines.some((l) => l.outstandingQuantity > 0);
  const posted = t.status !== "Draft" && t.status !== "Cancelled";
  return (
    <>
      <PageHeader title={t.number ?? tl("Stock transfer")} subtitle={<><StatusBadge status={t.status} /> {twoStep && <Badge tone="info">{tl("Two-step")}</Badge>}
        &nbsp;{t.fromWarehouseCode} → {t.toWarehouseCode} · {date(t.transferDate)}</>}
        actions={<>
          {t.status === "Draft" && can && <>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("post", undefined, twoStep ? tl("Dispatched: the goods are now in transit.") : tl("Transfer posted."))}>
              {twoStep ? tl("Dispatch") : tl("Post transfer")}</Button>
            <Button variant="ghost" busy={act.busy} onClick={() => void call("cancel", {}, "Cancelled.")}>{tl("Cancel")}</Button>
          </>}
          {t.status === "InTransit" && can && open && <Button variant="primary" onClick={() => setReceiving(true)}>{tl("Receive goods")}</Button>}
          {t.status === "InTransit" && c.has("inventory.approve") && open && <Button onClick={() => setWriteOff(true)}>{tl("Write off shortage")}</Button>}
          {posted && c.has("inventory.approve") && <Button variant="ghost" onClick={() => setCancel(true)}>{tl("Reverse transfer")}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {twoStep && t.status === "InTransit" && <Alert kind="info">{tl("Goods dispatched and not yet received are held in Goods in Transit at their dispatch cost.")}</Alert>}
      <div className="card">
        <div className="table-wrap"><table>
          <thead><tr><th>#</th><th>{tl("Item")}</th><th className="num">{tl("Quantity")}</th><th>{tl("Batch")}</th><th>{tl("Serials")}</th>{t.status !== "Draft" && <th className="num">{tl("Value moved")}</th>}
            {twoStep && t.status !== "Draft" && <><th className="num">{tl("Received")}</th><th className="num">{tl("Shortage")}</th><th className="num">{tl("In transit")}</th></>}</tr></thead>
          <tbody>{t.lines.map((l) => (
            <tr key={l.id}><td className="muted">{l.lineNo}</td><td><span className="mono">{l.itemCode}</span> {l.itemName}</td><td className="num">{qtyFmt(l.quantity)} {l.unit}</td>
              <td className="mono">{l.batchNo ?? (t.status === "Draft" ? "" : tl("FEFO"))}</td><td className="mono small">{(l.serialNos ?? []).join(", ")}</td>
              {t.status !== "Draft" && <td className="num">{money(l.postedValue)}</td>}
              {twoStep && t.status !== "Draft" && <><td className="num">{qtyFmt(l.receivedQuantity)}</td><td className="num">{l.shortageQuantity ? `${qtyFmt(l.shortageQuantity)} (${money(l.shortageValue)})` : ""}</td>
                <td className="num">{l.outstandingQuantity ? `${qtyFmt(l.outstandingQuantity)} (${money(l.outstandingValue)})` : ""}</td></>}</tr>
          ))}</tbody>
          {t.status !== "Draft" && <tfoot><tr><td colSpan={5}>{tl("Total value")}</td><td className="num"><strong>{money(t.totalValue)}</strong></td>{twoStep && <td colSpan={3} />}</tr></tfoot>}
        </table></div>
        {t.notes && <div className="card-body"><strong>{tl("Notes:")}</strong> {t.notes}</div>}
        {t.shortageReason && <div className="card-body"><strong>{tl("Shortage written off:")}</strong> {money(t.shortageValue)} — {t.shortageReason}
          {t.shortageApprovedAt && <span className="muted small"> ({dateTime(t.shortageApprovedAt)})</span>}</div>}
        <div className="card-body muted small">{tl("Created {date}", { date: dateTime(t.createdAt) })}{t.postedAt && <> · {twoStep ? tl("dispatched") : tl("posted")} {dateTime(t.postedAt)}</>}</div>
      </div>
      {twoStep && (t.receipts ?? []).length > 0 && <div className="card">
        <div className="card-body"><h2>{tl("Receipts at {warehouse}", { warehouse: t.toWarehouseCode })}</h2></div>
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Date")}</th><th>{tl("Lines")}</th><th className="num">{tl("Value")}</th><th>{tl("Notes")}</th></tr></thead>
          <tbody>{(t.receipts ?? []).map((r) => (
            <tr key={r.id}><td>{date(r.receiptDate)}</td>
              <td className="small">{r.lines.map((x) => { const l = t.lines.find((y) => y.id === x.transferLineId); return `${l?.itemCode ?? ""} × ${qtyFmt(x.quantity)}${x.serialNos.length ? ` (${x.serialNos.join(", ")})` : ""}`; }).join("; ")}</td>
              <td className="num">{money(r.totalValue)}</td><td className="small">{r.notes}</td></tr>
          ))}</tbody>
        </table></div>
      </div>}
      <DocumentMovements sourceType="StockTransfer" sourceId={t.id} refreshKey={`${t.status}-${(t.receipts ?? []).length}`} />
      <ReasonModal title={tl("Reverse transfer")} action="Reverse transfer" open={cancel} onClose={() => setCancel(false)} busy={act.busy}
        note={twoStep ? tl("Receipts, the dispatch and any shortage write-off are all reversed and the stock returns to the source warehouse. Blocked if received stock has been used.")
          : tl("The stock moves back to the source warehouse. This is blocked if the transferred stock has already been used.")}
        onConfirm={(reason) => void call("cancel", { reason }, tl("Transfer reversed."))} />
      {receiving && <ReceiveModal t={t} onClose={() => setReceiving(false)} onDone={(x) => { setData(x); setReceiving(false); setNotice(x.status === "Received" ? tl("All goods received.") : tl("Receipt recorded.")); }} />}
      <ShortageModal open={writeOff} t={t} busy={act.busy} onClose={() => setWriteOff(false)}
        onConfirm={(body) => void call("write-off-shortage", body, tl("Shortage written off."))} />
    </>
  );
}

function ReceiveModal({ t, onClose, onDone }: { t: StockTransfer; onClose: () => void; onDone: (t: StockTransfer) => void }) {
  const tl = useT();
  const c = useCompany();
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const [receiptDate, setDate] = useState(todayIso());
  const [notes, setNotes] = useState("");
  const openLines = t.lines.filter((l) => l.outstandingQuantity > 0);
  const [qty, setQty] = useState<Record<string, string>>(() => Object.fromEntries(openLines.map((l) => [l.id, String(l.outstandingQuantity)])));
  const [serials, setSerials] = useState<Record<string, string>>({});
  const save = () => {
    const lines: { transferLineId: string; quantity: number; serialNos: string[] | null }[] = [];
    for (const l of openLines) {
      const q = (qty[l.id] ?? "").trim() === "" ? 0 : parseDecimal(qty[l.id], 3);
      if (q === null) return act.setError(tl("Line {n}: invalid quantity (max 3 decimals).", { n: l.lineNo }));
      if (q > l.outstandingQuantity) return act.setError(tl("Line {n}: only {outstandingQuantity} {unit} is in transit.", { n: l.lineNo, outstandingQuantity: qtyFmt(l.outstandingQuantity), unit: l.unit }));
      if (q === 0) continue;
      const sn = parseSerials(serials[l.id] ?? "");
      if (l.trackSerial && sn.length !== q) return act.setError(tl("Line {n}: enter the serial of each unit received ({q} needed).", { n: l.lineNo, q: qtyFmt(q) }));
      lines.push({ transferLineId: l.id, quantity: q, serialNos: l.trackSerial ? sn : null });
    }
    if (lines.length === 0) return act.setError(tl("Enter the quantity received on at least one line."));
    void act.run(async () => onDone(await api<StockTransfer>(`${c.base}/stock-transfers/${t.id}/receive`, {
      method: "POST", body: { receiptDate, notes: notes.trim() || null, lines }, headers: { "Idempotency-Key": key.current } })));
  };
  return (
    <Modal title={tl("Receive {number} at {toWarehouseCode}", { number: t.number, toWarehouseCode: t.toWarehouseCode })} open onClose={onClose} size="lg"
      footer={<><Button onClick={onClose}>{tl("Back")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Record receipt")}</Button></>}>
      <Alert>{act.error}</Alert>
      <div className="form-grid">
        <Field label="Receipt date"><input type="date" value={receiptDate} min={t.transferDate} onChange={(e) => setDate(e.target.value)} /></Field>
        <Field label="Notes" wide><input value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} placeholder={tl("Condition, vehicle, remarks")} /></Field>
      </div>
      <div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th>{tl("Item")}</th><th className="num">{tl("In transit")}</th><th className="num">{tl("Received now")}</th><th>{tl("Serials")}</th></tr></thead>
        <tbody>{openLines.map((l) => (
          <tr key={l.id}><td className="muted">{l.lineNo}</td><td><span className="mono">{l.itemCode}</span> {l.itemName}</td><td className="num">{qtyFmt(l.outstandingQuantity)} {l.unit}</td>
            <td className="amount"><input aria-label={tl("Receive line {n}", { n: l.lineNo })} inputMode="decimal" value={qty[l.id] ?? ""} onChange={(e) => setQty({ ...qty, [l.id]: e.target.value })} /></td>
            <td>{l.trackSerial && <SerialInput ariaLabel={tl("Serials received line {n}", { n: l.lineNo })} value={serials[l.id] ?? ""} onChange={(v) => setSerials({ ...serials, [l.id]: v })}
              needed={parseDecimal(qty[l.id] ?? "", 3)} />}
              {l.trackSerial && <div className="muted small">{tl("Dispatched:")}{" "}{(l.serialNos ?? []).join(", ")}</div>}</td></tr>
        ))}</tbody>
      </table></div>
      <p className="muted small">{tl("Goods come in at their dispatch cost (Dr inventory, Cr Goods in Transit, in the receiving branch). Anything that does not arrive stays in transit until it is received or written off.")}</p>
    </Modal>
  );
}

function ShortageModal({ open, t, busy, onClose, onConfirm }: { open: boolean; t: StockTransfer; busy: boolean; onClose: () => void;
  onConfirm: (body: { date: string; accountId: string | null; reason: string }) => void }) {
  const tl = useT();
  const c = useCompany();
  const [d, setD] = useState(todayIso());
  const [accountId, setAccountId] = useState("");
  const [reason, setReason] = useState("");
  const outstanding = t.lines.reduce((a, l) => a + l.outstandingValue, 0);
  return (
    <Modal title="Write off shortage" open={open} onClose={onClose}
      footer={<><Button onClick={onClose}>{tl("Back")}</Button><Button variant="danger" busy={busy} disabled={!reason.trim()} onClick={() => onConfirm({ date: d, accountId: accountId || null, reason: reason.trim() })}>{tl("Write off")}{" "}{money(outstanding)}</Button></>}>
      <p className="muted" style={{ marginTop: 0 }}>{tl("Everything still in transit ({amount}) is treated as lost: Dr the loss ledger, Cr Goods in Transit. This closes the transfer. It must be approved by someone other than the person who created or dispatched it.", { amount: money(outstanding) })}</p>
      <div className="form-grid">
        <Field label="Date"><input type="date" value={d} min={t.transferDate} onChange={(e) => setD(e.target.value)} /></Field>
        <AccountSelect label={tl("Loss ledger")} ariaLabel={tl("Loss ledger")} value={accountId} onChange={setAccountId}
          accounts={c.accounts.filter((a) => !a.isGroup && a.isActive && a.type === "Expense")} />
        <Field label="Reason" wide><textarea aria-label={tl("Shortage reason")} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} /></Field>
      </div>
      <p className="muted small">{tl("Leave the ledger blank to use Inventory Adjustments.")}</p>
    </Modal>
  );
}
