"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseAmount, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { DUNNING_LEVEL_LABEL, type CollectionNote, type CustomerCollection } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

const KINDS = ["Call", "Email", "Visit", "Promise", "Dispute", "Other"] as const;

export default function CustomerCollectionPage() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<CustomerCollection>(`${c.base}/dunning/customers/${id}`);
  const [kind, setKind] = useState<string>("Call");
  const [noteDate, setNoteDate] = useState(todayIso());
  const [note, setNote] = useState("");
  const [invoice, setInvoice] = useState("");
  const [promiseDate, setPromiseDate] = useState("");
  const [promiseAmount, setPromiseAmount] = useState("");
  const act = useAction();
  if (loading && !data) return <Loading />;
  if (error || !data) return <Alert>{error ?? tl("Customer not found.")}</Alert>;
  const promise = kind === "Promise";
  const add = () => act.run(async () => {
    await api<CollectionNote>(`${c.base}/dunning/customers/${id}/notes`, { method: "POST", body: { noteDate, kind, note, salesInvoiceId: invoice || null,
      promiseDate: promise ? promiseDate || null : null, promiseAmount: promise ? parseAmount(promiseAmount) : null } });
    setNote(""); setPromiseDate(""); setPromiseAmount(""); act.setError(null); reload();
  });
  return (
    <>
      <PageHeader title={tl("Collections · {name}", { name: data.name })} subtitle={`${data.code}${data.phone ? ` · ${data.phone}` : ""}${data.email ? ` · ${data.email}` : ""}${tl(" · overdue {amount} as of {date}", { amount: money(data.overdue), date: date(data.asOf) })}`} />
      <Alert>{act.error}</Alert>
      <div className="grid grid-2">
        <div className="card">
          <div className="card-head"><h2>{tl("Overdue invoices")}</h2></div>
          {data.overdueInvoices.length === 0 ? <Empty title="Nothing overdue." /> : (
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Invoice")}</th><th>{tl("Due")}</th><th className="num">{tl("Days")}</th><th className="num">{tl("Outstanding")}</th></tr></thead>
              <tbody>{data.overdueInvoices.map((i) => (
                <tr key={i.salesInvoiceId}><td className="mono"><Link href={`${c.path}/sales-invoices/${i.salesInvoiceId}`}>{i.number}</Link></td><td>{date(i.dueDate)}</td>
                  <td className="num">{i.daysOverdue}</td><td className="num">{money(i.outstanding)}</td></tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
        {c.has("sales.create") && <div className="card"><div className="card-body">
          <h2>{tl("Add follow-up")}</h2>
          <div className="form-grid">
            <Field label="Type"><select value={kind} onChange={(e) => setKind(e.target.value)}>{KINDS.map((k) => <option key={k} value={k}>{k === "Promise" ? tl("Promise to pay") : tl(k)}</option>)}</select></Field>
            <Field label="Date"><input type="date" value={noteDate} max={todayIso()} onChange={(e) => setNoteDate(e.target.value)} /></Field>
            <Field label="Invoice (optional)"><select value={invoice} onChange={(e) => setInvoice(e.target.value)}><option value="">{tl("All overdue")}</option>
              {data.overdueInvoices.map((i) => <option key={i.salesInvoiceId} value={i.salesInvoiceId}>{i.number}</option>)}</select></Field>
            {promise && <>
              <Field label="Promised date"><input type="date" value={promiseDate} onChange={(e) => setPromiseDate(e.target.value)} /></Field>
              <Field label="Promised amount"><input inputMode="decimal" value={promiseAmount} onChange={(e) => setPromiseAmount(e.target.value)} /></Field>
            </>}
            <Field label="What happened" wide><textarea value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)} /></Field>
          </div>
          <Button variant="primary" busy={act.busy} disabled={!note.trim()} onClick={() => void add()}>{tl("Save note")}</Button>
        </div></div>}
      </div>
      <div className="card">
        <div className="card-head"><h2>{tl("Follow-up log")}</h2></div>
        {data.notes.length === 0 ? <Empty title="No follow-ups recorded." /> : (
          <div className="table-wrap"><table data-testid="collection-notes">
            <thead><tr><th>{tl("Date")}</th><th>{tl("Type")}</th><th>{tl("Note")}</th><th>{tl("Invoice")}</th><th>{tl("Promise")}</th></tr></thead>
            <tbody>{data.notes.map((n) => (
              <tr key={n.id}><td>{date(n.noteDate)}</td><td>{tl(n.kind)}</td><td>{n.note}</td><td className="mono">{n.invoiceNumber ?? ""}</td>
                <td>{n.promiseDate && <>{tl("{amount} by {date}", { amount: money(n.promiseAmount ?? 0), date: date(n.promiseDate) })} {n.promiseBroken && <Badge tone="bad">{tl("Broken")}</Badge>}</>}</td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      <div className="card">
        <div className="card-head"><h2>{tl("Reminders")}</h2></div>
        {data.notices.length === 0 ? <Empty title="No reminders sent." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Number")}</th><th>{tl("Date")}</th><th>{tl("Level")}</th><th>{tl("Status")}</th><th className="num">{tl("Overdue then")}</th></tr></thead>
            <tbody>{data.notices.map((n) => (
              <tr key={n.id}><td className="mono"><Link href={`${c.path}/collections/notices/${n.id}`}>{n.number}</Link></td><td>{date(n.noticeDate)}</td>
                <td>{tl(DUNNING_LEVEL_LABEL[n.level])}</td><td><StatusBadge status={n.status} /></td><td className="num">{money(n.totalOverdue)}</td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
    </>
  );
}
