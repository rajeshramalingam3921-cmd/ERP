"use client";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { StockTransfer } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { docAction, ReasonModal } from "@/components/purchasing";
import { DocumentMovements } from "@/components/inventory";
import { StockTransferForm } from "@/components/StockTransferForm";

export default function StockTransferDetail() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data: t, error, loading, setData } = useApi<StockTransfer>(`${c.base}/stock-transfers/${id}`);
  const [editing, setEditing] = useState(false);
  const [cancel, setCancel] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !t) return <Loading />;
  if (error || !t) return <Alert>{error ?? "Stock transfer not found."}</Alert>;
  const call = (action: string, body?: unknown, msg?: string) => act.run(async () => {
    setData(await docAction<StockTransfer>(`${c.base}/stock-transfers/${t.id}/${action}`, body)); setCancel(false); setNotice(msg ?? null);
  });
  if (editing) return <>
    <PageHeader title={`Edit ${t.number}`} actions={<Button onClick={() => setEditing(false)}>Cancel</Button>} />
    <StockTransferForm existing={t} onSaved={(x) => { setData(x); setEditing(false); setNotice("Saved."); }} />
  </>;
  const can = c.has("inventory.transfer");
  return (
    <>
      <PageHeader title={t.number ?? "Stock transfer"} subtitle={<><StatusBadge status={t.status} /> &nbsp;{t.fromWarehouseCode} → {t.toWarehouseCode} · {date(t.transferDate)}</>}
        actions={<>
          {t.status === "Draft" && can && <>
            <Button onClick={() => setEditing(true)}>Edit</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("post", undefined, "Transfer posted.")}>Post transfer</Button>
            <Button variant="ghost" busy={act.busy} onClick={() => void call("cancel", {}, "Cancelled.")}>Cancel</Button>
          </>}
          {t.status === "Posted" && can && <Button variant="ghost" onClick={() => setCancel(true)}>Reverse transfer</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      <div className="card">
        <div className="table-wrap"><table>
          <thead><tr><th>#</th><th>Item</th><th className="num">Quantity</th><th>Batch</th>{t.status !== "Draft" && <th className="num">Value moved</th>}</tr></thead>
          <tbody>{t.lines.map((l) => (
            <tr key={l.id}><td className="muted">{l.lineNo}</td><td><span className="mono">{l.itemCode}</span> {l.itemName}</td><td className="num">{qtyFmt(l.quantity)} {l.unit}</td>
              <td className="mono">{l.batchNo ?? (t.status === "Draft" ? "" : "FEFO")}</td>{t.status !== "Draft" && <td className="num">{money(l.postedValue)}</td>}</tr>
          ))}</tbody>
          {t.status !== "Draft" && <tfoot><tr><td colSpan={4}>Total value</td><td className="num"><strong>{money(t.totalValue)}</strong></td></tr></tfoot>}
        </table></div>
        {t.notes && <div className="card-body"><strong>Notes:</strong> {t.notes}</div>}
        <div className="card-body muted small">Created {dateTime(t.createdAt)}{t.postedAt && <> · posted {dateTime(t.postedAt)}</>}</div>
      </div>
      <DocumentMovements sourceType="StockTransfer" sourceId={t.id} refreshKey={t.status} />
      <ReasonModal title="Reverse transfer" action="Reverse transfer" open={cancel} onClose={() => setCancel(false)} busy={act.busy}
        note="The stock moves back to the source warehouse. This is blocked if the transferred stock has already been used."
        onConfirm={(reason) => void call("cancel", { reason }, "Transfer reversed.")} />
    </>
  );
}
