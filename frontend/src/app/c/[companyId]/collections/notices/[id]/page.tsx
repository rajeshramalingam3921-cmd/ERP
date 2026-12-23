"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { DUNNING_LEVEL_LABEL, type DunningNotice } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { docAction, ReasonModal } from "@/components/purchasing";
import { usePrintInEnglish, useT } from "@/lib/i18n";

const OPENING: Record<number, string> = {
  1: "This is a friendly reminder that the invoices below are past their due date. If you have already paid, please ignore this letter and share the payment details with us.",
  2: "Despite our earlier reminder, the invoices below remain unpaid. Please arrange payment at the earliest or let us know if there is any issue with these invoices.",
  3: "This is our final notice. The invoices below remain unpaid despite earlier reminders. Please settle the outstanding amount within 7 days to avoid any interruption of supplies or further action.",
};

export default function NoticePage() {
  const tl = useT();
  usePrintInEnglish();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data: n, error, loading, setData } = useApi<DunningNotice>(`${c.base}/dunning/notices/${id}`);
  const [cancel, setCancel] = useState(false);
  const act = useAction();
  if (loading && !n) return <Loading />;
  if (error || !n) return <Alert>{error ?? tl("Reminder not found.")}</Alert>;
  return (
    <>
      <PageHeader title={`${n.number} · ${tl(DUNNING_LEVEL_LABEL[n.level])}`} subtitle={<><StatusBadge status={n.status} /> &nbsp;{n.customerName} · {date(n.noticeDate)}</>}
        actions={<>
          <Button variant="ghost" onClick={() => window.print()}>{tl("Print")}</Button>
          {n.status === "Issued" && c.has("sales.approve") && <Button variant="ghost" onClick={() => setCancel(true)}>{tl("Cancel reminder")}</Button>}
        </>} />
      <Alert>{act.error}</Alert>
      {n.status === "Cancelled" && <Alert kind="info">{tl("Cancelled:")}{" "}{n.cancelReason}</Alert>}
      {n.outstandingNow < n.totalOverdue && <Alert kind="info">{tl("Since this reminder, {settled} has been settled; {left} is still outstanding on these invoices.", { settled: money(n.totalOverdue - n.outstandingNow), left: money(n.outstandingNow) })}</Alert>}
      <div className="card"><div className="card-body letter" data-testid="dunning-letter">
        <p><strong>{c.company.legalName ?? c.company.name}</strong></p>
        <p>{date(n.noticeDate)}{" "}{tl("· Ref.")}{" "}{n.number}</p>
        <p>{tl("To,")}<br /><strong>{n.customerName}</strong>{n.customerAddress && <><br />{n.customerAddress}</>}</p>
        <p><strong>{tl("Subject: {level} – overdue invoices of {amount}", { level: tl(DUNNING_LEVEL_LABEL[n.level]), amount: money(n.totalOverdue) })}</strong></p>
        <p>{tl("Dear Sir / Madam,")}</p>
        <p>{tl(OPENING[n.level])}</p>
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Invoice")}</th><th>{tl("Invoice date")}</th><th>{tl("Due date")}</th><th className="num">{tl("Days overdue")}</th><th className="num">{tl("Amount due")}</th></tr></thead>
          <tbody>{n.lines.map((l) => (
            <tr key={l.salesInvoiceId}>
              <td className="mono"><Link href={`${c.path}/sales-invoices/${l.salesInvoiceId}`}>{l.invoiceNumber}</Link></td>
              <td>{date(l.invoiceDate)}</td><td>{date(l.dueDate)}</td><td className="num">{l.daysOverdue}</td><td className="num">{money(l.outstanding)}</td>
            </tr>
          ))}</tbody>
          <tfoot><tr><td colSpan={4}>{tl("Total overdue")}</td><td className="num">{money(n.totalOverdue)}</td></tr></tfoot>
        </table></div>
        <p>{tl("Thank you,")}<br />{tl("Accounts department,")}{" "}{c.company.name}</p>
      </div></div>
      <p className="muted small no-print">{tl("Nothing is emailed automatically: print this letter or send it from your mail.")}</p>
      <ReasonModal title={tl("Cancel reminder")} action="Cancel reminder" open={cancel} onClose={() => setCancel(false)} busy={act.busy}
        onConfirm={(reason) => void act.run(async () => { setData(await docAction<DunningNotice>(`${c.base}/dunning/notices/${n.id}/cancel`, { reason })); setCancel(false); })} />
    </>
  );
}
