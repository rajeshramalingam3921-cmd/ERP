"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Quotation } from "@/lib/types";
import { Alert, Badge, Button, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { docAction, ReasonModal } from "@/components/purchasing";
import { SalesLinesTable } from "@/components/sales";
import { SalesDocForm } from "@/components/SalesDocForm";
import { PdfButton } from "@/components/ExportButtons";
import { usePrintInEnglish, useT } from "@/lib/i18n";

export default function QuotationDetail() {
  const tl = useT();
  usePrintInEnglish();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const router = useRouter();
  const { data: q, error, loading, setData, reload } = useApi<Quotation>(`${c.base}/quotations/${id}`);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "lost" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !q) return <Loading />;
  if (error || !q) return <Alert>{error ?? tl("Quotation not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: string) => act.run(async () => {
    setData(await docAction<Quotation>(`${c.base}/quotations/${q.id}/${action}`, body)); setDialog(null); setNotice(msg ?? null);
  });
  if (editing) return <>
    <PageHeader title={tl("Edit {number}", { number: q.number })} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    <SalesDocForm kind="quotation" existing={q} onSaved={() => { setEditing(false); setNotice(tl("Saved.")); void reload(); }} />
  </>;
  const can = c.has("sales.create");
  const open = ["Draft", "Sent"].includes(q.status);
  return (
    <>
      <PageHeader title={q.number ?? tl("Quotation")}
        subtitle={<><StatusBadge status={q.status} /> {q.isExpired && open && <Badge tone="warn">{tl("Expired")}</Badge>} &nbsp;{q.customerName} · {date(q.quoteDate)}{q.validUntil && <>{" "}{tl("· valid until {date}", { date: date(q.validUntil) })}</>}</>}
        actions={<>
          <PdfButton path={`${c.base}/quotations/${q.id}/pdf`} name={`quotation_${(q.number ?? "draft").replace(/\//g, "-")}.pdf`} />
          {q.status === "Draft" && can && <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>}
          {q.status === "Draft" && can && <Button variant="primary" busy={act.busy} onClick={() => void call("send", undefined, tl("Marked as sent to the customer."))}>{tl("Mark as sent")}</Button>}
          {q.status === "Sent" && !q.isExpired && can && <Button variant="primary" onClick={() => router.push(`${c.path}/sales-orders/new?quotation=${q.id}`)}>{tl("Convert to order")}</Button>}
          {q.status === "Sent" && can && <Button variant="danger" onClick={() => setDialog("lost")}>{tl("Mark lost")}</Button>}
          {open && can && <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel quotation")}</Button>}
          <Button variant="ghost" onClick={() => window.print()}>{tl("Print")}</Button>
        </>} />
      <div className="print-only"><h2>{c.company.name}</h2><p>{tl("Quotation")}{" "}{q.number} · {date(q.quoteDate)} · {q.customerName}{q.validUntil && tl(" · valid until {date}", { date: date(q.validUntil) })}</p></div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {q.status === "Lost" && q.lostReason && <Alert kind="warning">{tl("Lost: {reason}", { reason: q.lostReason })}</Alert>}
      {q.salesOrderId && <Alert kind="info">{tl("Converted to sales order")}{" "}<Link href={`${c.path}/sales-orders/${q.salesOrderId}`}>{q.salesOrderNumber ?? tl("draft")}</Link>.</Alert>}
      <div className="card">
        <SalesLinesTable lines={q.lines} doc={q} />
        {(q.terms || q.notes) && <div className="card-body">{q.terms && <p><strong>{tl("Terms:")}</strong> {q.terms}</p>}{q.notes && <p><strong>{tl("Notes:")}</strong> {q.notes}</p>}</div>}
        <div className="card-body muted small">{tl("Place of supply {code}", { code: q.placeOfSupply ?? "—" })}{" "}{tl("· created {date}", { date: dateTime(q.createdAt) })}</div>
      </div>
      <ReasonModal title={tl("Mark quotation lost")} action="Mark lost" open={dialog === "lost"} onClose={() => setDialog(null)} busy={act.busy}
        onConfirm={(reason) => void call("lost", { reason }, tl("Quotation marked lost."))} />
      <Modal title="Cancel quotation" open={dialog === "cancel"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} onClick={() => void call("cancel", undefined, tl("Quotation cancelled."))}>{tl("Cancel quotation")}</Button></>}>
        <p>{tl("The quotation will be marked cancelled and stay visible for audit.")}</p>
      </Modal>
    </>
  );
}
