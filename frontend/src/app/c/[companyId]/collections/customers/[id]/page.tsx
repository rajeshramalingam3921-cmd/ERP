"use client";
import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseAmount, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { DUNNING_LEVEL_LABEL, type CollectionNote, type CustomerCollection } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";

const KINDS = ["Call", "Email", "Visit", "Promise", "Dispute", "Other"] as const;

export default function CustomerCollectionPage() {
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
  if (error || !data) return <Alert>{error ?? "Customer not found."}</Alert>;
  const promise = kind === "Promise";
  const add = () => act.run(async () => {
    await api<CollectionNote>(`${c.base}/dunning/customers/${id}/notes`, { method: "POST", body: { noteDate, kind, note, salesInvoiceId: invoice || null,
      promiseDate: promise ? promiseDate || null : null, promiseAmount: promise ? parseAmount(promiseAmount) : null } });
    setNote(""); setPromiseDate(""); setPromiseAmount(""); act.setError(null); reload();
  });
  return (
    <>
      <PageHeader title={`Collections · ${data.name}`} subtitle={`${data.code}${data.phone ? ` · ${data.phone}` : ""}${data.email ? ` · ${data.email}` : ""} · overdue ${money(data.overdue)} as of ${date(data.asOf)}`} />
      <Alert>{act.error}</Alert>
      <div className="grid grid-2">
        <div className="card">
          <div className="card-head"><h2>Overdue invoices</h2></div>
          {data.overdueInvoices.length === 0 ? <Empty title="Nothing overdue." /> : (
            <div className="table-wrap"><table>
              <thead><tr><th>Invoice</th><th>Due</th><th className="num">Days</th><th className="num">Outstanding</th></tr></thead>
              <tbody>{data.overdueInvoices.map((i) => (
                <tr key={i.salesInvoiceId}><td className="mono"><Link href={`${c.path}/sales-invoices/${i.salesInvoiceId}`}>{i.number}</Link></td><td>{date(i.dueDate)}</td>
                  <td className="num">{i.daysOverdue}</td><td className="num">{money(i.outstanding)}</td></tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
        {c.has("sales.create") && <div className="card"><div className="card-body">
          <h2>Add follow-up</h2>
          <div className="form-grid">
            <Field label="Type"><select value={kind} onChange={(e) => setKind(e.target.value)}>{KINDS.map((k) => <option key={k} value={k}>{k === "Promise" ? "Promise to pay" : k}</option>)}</select></Field>
            <Field label="Date"><input type="date" value={noteDate} max={todayIso()} onChange={(e) => setNoteDate(e.target.value)} /></Field>
            <Field label="Invoice (optional)"><select value={invoice} onChange={(e) => setInvoice(e.target.value)}><option value="">All overdue</option>
              {data.overdueInvoices.map((i) => <option key={i.salesInvoiceId} value={i.salesInvoiceId}>{i.number}</option>)}</select></Field>
            {promise && <>
              <Field label="Promised date"><input type="date" value={promiseDate} onChange={(e) => setPromiseDate(e.target.value)} /></Field>
              <Field label="Promised amount"><input inputMode="decimal" value={promiseAmount} onChange={(e) => setPromiseAmount(e.target.value)} /></Field>
            </>}
            <Field label="What happened" wide><textarea value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)} /></Field>
          </div>
          <Button variant="primary" busy={act.busy} disabled={!note.trim()} onClick={() => void add()}>Save note</Button>
        </div></div>}
      </div>
      <div className="card">
        <div className="card-head"><h2>Follow-up log</h2></div>
        {data.notes.length === 0 ? <Empty title="No follow-ups recorded." /> : (
          <div className="table-wrap"><table data-testid="collection-notes">
            <thead><tr><th>Date</th><th>Type</th><th>Note</th><th>Invoice</th><th>Promise</th></tr></thead>
            <tbody>{data.notes.map((n) => (
              <tr key={n.id}><td>{date(n.noteDate)}</td><td>{n.kind}</td><td>{n.note}</td><td className="mono">{n.invoiceNumber ?? ""}</td>
                <td>{n.promiseDate && <>{money(n.promiseAmount ?? 0)} by {date(n.promiseDate)} {n.promiseBroken && <Badge tone="bad">Broken</Badge>}</>}</td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      <div className="card">
        <div className="card-head"><h2>Reminders</h2></div>
        {data.notices.length === 0 ? <Empty title="No reminders sent." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>Number</th><th>Date</th><th>Level</th><th>Status</th><th className="num">Overdue then</th></tr></thead>
            <tbody>{data.notices.map((n) => (
              <tr key={n.id}><td className="mono"><Link href={`${c.path}/collections/notices/${n.id}`}>{n.number}</Link></td><td>{date(n.noticeDate)}</td>
                <td>{DUNNING_LEVEL_LABEL[n.level]}</td><td><StatusBadge status={n.status} /></td><td className="num">{money(n.totalOverdue)}</td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
    </>
  );
}
