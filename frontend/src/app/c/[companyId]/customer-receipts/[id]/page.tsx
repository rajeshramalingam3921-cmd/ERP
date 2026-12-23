"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, dateTime, MODE_LABEL, money, sumPaise } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { CustomerReceipt } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink } from "@/components/purchasing";
import { Attachments } from "@/components/Attachments";
import { PdfButton } from "@/components/ExportButtons";
import { usePrintInEnglish, useT } from "@/lib/i18n";

export default function ReceiptDetail() {
  const tl = useT();
  usePrintInEnglish();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data: r, error, loading, setData } = useApi<CustomerReceipt>(`${c.base}/customer-receipts/${id}`);
  const [cancelling, setCancelling] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !r) return <Loading />;
  if (error || !r) return <Alert>{error ?? tl("Receipt not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: string) => act.run(async () => {
    setData(await docAction<CustomerReceipt>(`${c.base}/customer-receipts/${r.id}/${action}`, body)); setCancelling(false); setNotice(msg ?? null);
  });
  const posted = r.status === "Posted";
  const deposit = c.accounts.find((a) => a.id === r.depositAccountId);
  return (
    <>
      <PageHeader title={r.number ?? tl("Receipt")} subtitle={<><StatusBadge status={r.status} /> &nbsp;{r.customerName} · {date(r.receiptDate)}</>}
        actions={<>
          <PdfButton path={`${c.base}/customer-receipts/${r.id}/pdf`} name={`receipt_${(r.number ?? "draft").replace(/\//g, "-")}.pdf`} />
          {r.status === "Draft" && c.has("receipts.create") && <Button variant="primary" busy={act.busy} onClick={() => void call("post", undefined, tl("Receipt posted."))}>{tl("Post receipt")}</Button>}
          {((r.status === "Draft" && c.has("receipts.create")) || (posted && c.has("sales.approve"))) && <Button variant="ghost" onClick={() => setCancelling(true)}>{tl("Cancel receipt")}</Button>}
          <Button variant="ghost" onClick={() => window.print()}>{tl("Print")}</Button>
        </>} />
      <div className="print-only"><h2>{c.company.name}</h2><h3>{tl("Receipt voucher")}{" "}{r.number}</h3></div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>{tl("Applied to invoices")}</h2></div>
          {r.allocations.length === 0 ? <div className="card-body muted">{tl("Not applied to any invoice; held on account as an advance.")}</div> : (
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Invoice")}</th><th className="num">{tl("Amount")}</th></tr></thead>
              <tbody>{r.allocations.map((a) => <tr key={a.id}><td className="mono"><Link href={`${c.path}/sales-invoices/${a.salesInvoiceId}`}>{a.invoiceNumber}</Link></td><td className="num">{money(a.amount)}</td></tr>)}</tbody>
              <tfoot><tr><td>{tl("Applied")}</td><td className="num">{money(r.allocatedAmount)}</td></tr>
                {sumPaise([r.amount, r.tdsAmount]) > r.allocatedAmount && <tr><td>{tl("On account (advance)")}</td><td className="num">{money(sumPaise([r.amount, r.tdsAmount, -r.allocatedAmount]))}</td></tr>}</tfoot>
            </table></div>
          )}
          {r.notes && <div className="card-body"><strong>{tl("Notes:")}</strong> {r.notes}</div>}
        </div>
        <div className="card"><div className="card-body">
          <h2>{tl("Receipt")}</h2>
          <dl className="meta-list">
            <dt>{tl("Amount")}</dt><dd><strong>{money(r.amount)}</strong></dd>
            {r.tdsAmount > 0 && <><dt>{tl("TDS deducted")}</dt><dd>{money(r.tdsAmount)} <span className="muted small">{r.tdsSection}</span></dd></>}
            <dt>{tl("Mode")}</dt><dd>{tl(MODE_LABEL[r.mode])}</dd>
            <dt>{tl("Reference")}</dt><dd>{r.reference ?? "—"}</dd>
            <dt>{tl("Deposited to")}</dt><dd>{deposit ? `${deposit.code} · ${deposit.name}` : "—"}</dd>
            <dt>{tl("Created")}</dt><dd className="small">{dateTime(r.createdAt)}</dd>
          </dl>
          <p><JournalLink id={r.journalId} /></p>
          <p><Link href={`${c.path}/reports/customer-ledger?customer=${r.customerId}`}>{tl("Customer ledger")}</Link></p>
        </div></div>
      </div>
      <CancelModal open={cancelling} onClose={() => setCancelling(false)} busy={act.busy} posted={posted} minDate={r.receiptDate} what="receipt"
        onConfirm={(body) => void call("cancel", body, tl("Receipt cancelled."))} />
      <div className="no-print"><Attachments entityType="CustomerReceipt" entityId={id} /></div>
    </>
  );
}
