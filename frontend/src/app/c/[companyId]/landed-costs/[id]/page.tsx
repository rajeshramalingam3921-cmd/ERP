"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { LandedCost } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { docAction, ReasonModal } from "@/components/purchasing";
import { DocumentMovements } from "@/components/inventory";
import { LandedCostForm } from "@/components/LandedCostForm";
import { Attachments } from "@/components/Attachments";
import { useT } from "@/lib/i18n";

export default function LandedCostDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data: v, error, loading, setData } = useApi<LandedCost>(`${c.base}/landed-costs/${id}`);
  const [editing, setEditing] = useState(false);
  const [cancel, setCancel] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !v) return <Loading />;
  if (error || !v) return <Alert>{error ?? tl("Landed cost voucher not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: string) => act.run(async () => {
    setData(await docAction<LandedCost>(`${c.base}/landed-costs/${v.id}/${action}`, body)); setCancel(false); setNotice(msg ?? null);
  });
  if (editing) return <>
    <PageHeader title={tl("Edit {number}", { number: v.number })} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    <LandedCostForm existing={v} onSaved={(x) => { setData(x); setEditing(false); setNotice(tl("Saved.")); }} />
  </>;
  return (
    <>
      <PageHeader title={v.number ?? tl("Landed cost voucher")} subtitle={<><StatusBadge status={v.status} /> &nbsp;{date(v.voucherDate)}{" "}{v.basis === "Value" ? tl("· apportioned by value") : tl("· apportioned by quantity")}{" "}{tl("· credit {ledger}", { ledger: v.chargeAccountName })}</>}
        actions={<>
          {v.status === "Draft" && c.has("inventory.adjust") && <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>}
          {v.status === "Draft" && c.has("inventory.approve") && <Button variant="primary" busy={act.busy} onClick={() => void call("post", undefined, tl("Voucher posted."))}>{tl("Post voucher")}</Button>}
          {v.status === "Draft" && c.has("inventory.adjust") && <Button variant="ghost" busy={act.busy} onClick={() => void call("cancel", {}, "Cancelled.")}>{tl("Cancel draft")}</Button>}
          {v.status === "Posted" && c.has("inventory.approve") && <Button variant="ghost" onClick={() => setCancel(true)}>{tl("Reverse voucher")}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {v.cancelReason && <Alert kind="info">{tl("Cancelled:")}{" "}{v.cancelReason}</Alert>}
      <div className="card">
        <div className="card-body"><h2>{tl("Charges")}</h2>
          {v.supplierInvoiceId && <p className="small">{tl("Service bill:")}{" "}<Link href={`${c.path}/supplier-invoices/${v.supplierInvoiceId}`}>{v.supplierInvoiceNumber}</Link></p>}</div>
        <div className="table-wrap"><table>
          <thead><tr><th>#</th><th>{tl("Kind")}</th><th>{tl("Description")}</th><th className="num">{tl("Amount")}</th></tr></thead>
          <tbody>{v.charges.map((x) => <tr key={x.id}><td className="muted">{x.lineNo}</td><td>{tl(x.kind)}</td><td>{x.description}</td><td className="num">{money(x.amount)}</td></tr>)}</tbody>
          <tfoot><tr><td colSpan={3}>{tl("Total")}</td><td className="num"><strong>{money(v.totalAmount)}</strong></td></tr></tfoot>
        </table></div>
      </div>
      <div className="card">
        <div className="card-body"><h2>{tl("Apportionment")}{v.allocationsArePreview && tl(" (preview)")}</h2>
          <p className="muted small">{v.allocationsArePreview
            ? tl("Computed from current stock; it is fixed when the voucher is posted.")
            : tl("Capitalised = share × quantity still on hand ÷ quantity received (added to stock value); the rest was already issued and is charged to cost of goods sold.")}</p></div>
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Receipt")}</th><th>{tl("Item")}</th><th>{tl("Warehouse")}</th><th className="num">{tl("Received")}</th><th className="num">{tl("Basis")}</th><th className="num">{tl("Share")}</th>
            <th className="num">{tl("On hand")}</th><th className="num">{tl("Capitalised")}</th><th className="num">{tl("Expensed")}</th></tr></thead>
          <tbody>{v.allocations.map((a) => (
            <tr key={a.goodsReceiptLineId}><td className="mono"><Link href={`${c.path}/goods-receipts/${a.goodsReceiptId}`}>{a.goodsReceiptNumber}</Link></td>
              <td><span className="mono">{a.itemCode}</span> {a.itemName}</td><td className="mono">{a.warehouseCode}</td><td className="num">{qtyFmt(a.receivedQuantity)} {a.unit}</td>
              <td className="num">{v.basis === "Value" ? money(a.basisAmount) : qtyFmt(a.basisAmount)}</td><td className="num">{money(a.amount)}</td>
              <td className="num">{qtyFmt(a.onHandQuantity)}</td><td className="num">{money(a.capitalisedAmount)}</td><td className="num">{money(a.expensedAmount)}</td></tr>
          ))}</tbody>
          <tfoot><tr><td colSpan={5}>{tl("Total")}</td><td className="num">{money(v.totalAmount)}</td><td />
            <td className="num"><strong>{money(v.allocations.reduce((s, a) => s + a.capitalisedAmount, 0))}</strong></td>
            <td className="num"><strong>{money(v.allocations.reduce((s, a) => s + a.expensedAmount, 0))}</strong></td></tr></tfoot>
        </table></div>
        {v.notes && <div className="card-body"><strong>{tl("Notes:")}</strong> {v.notes}</div>}
        <div className="card-body muted small">{tl("Created {date}", { date: dateTime(v.createdAt) })}{v.postedAt && <>{" "}{tl("· posted {date}", { date: dateTime(v.postedAt) })}</>}
          {v.journalId && <> · <Link href={`${c.path}/journals/${v.journalId}`}>{tl("journal")}</Link></>}</div>
      </div>
      <DocumentMovements sourceType="LandedCost" sourceId={v.id} refreshKey={v.status} />
      <div className="no-print"><Attachments entityType="LandedCostVoucher" entityId={id} /></div>
      <ReasonModal title={tl("Reverse landed cost")} action="Reverse voucher" open={cancel} onClose={() => setCancel(false)} busy={act.busy}
        note={tl("Stock values and the journal are reversed. This is refused once the stock that carries the cost has moved again.")}
        onConfirm={(reason) => void call("cancel", { reason }, tl("Voucher reversed."))} />
    </>
  );
}
