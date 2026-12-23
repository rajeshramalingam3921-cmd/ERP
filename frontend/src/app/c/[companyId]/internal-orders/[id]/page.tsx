"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { ORDER_STATUS, type InternalOrder, type InternalOrderDetail } from "@/lib/enterpriseP3Types";
import { Alert, Badge, Button, Empty, Loading, PageHeader } from "@/components/ui";
import { docAction } from "@/components/purchasing";
import { InternalOrderForm } from "@/components/InternalOrderForm";
import { useT } from "@/lib/i18n";

export default function InternalOrderPage() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<InternalOrderDetail>(`${c.base}/internal-orders/${id}`);
  const [editing, setEditing] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !data) return <Loading />;
  if (error || !data) return <Alert>{error ?? tl("Internal order not found.")}</Alert>;
  const o = data.order;
  const can = c.has("accounts.manage");
  const call = (action: string, msg: string) => act.run(async () => { await docAction<InternalOrder>(`${c.base}/internal-orders/${o.id}/${action}`); await reload(); setNotice(msg); });
  if (editing) return <><PageHeader title={tl("Edit {number}", { number: o.code ?? "" })} /><InternalOrderForm existing={o} onCancel={() => setEditing(false)} onSaved={() => { setEditing(false); void reload(); setNotice("Saved."); }} /></>;
  const st = ORDER_STATUS[o.status];
  return (
    <>
      <PageHeader title={`${o.code} · ${o.name}`} subtitle={<><Badge tone={st.tone}>{st.label}</Badge> &nbsp;{tl(o.orderType)}{o.costCentreCode && <>{" "}{tl("· cost centre")}{" "}{o.costCentreCode}</>}</>}
        actions={can && <>
          {o.status !== "Closed" && <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>}
          {o.status === "Created" && <Button variant="primary" busy={act.busy} onClick={() => void call("release", tl("Released — journals can now post to this order."))}>{tl("Release")}</Button>}
          {o.status === "Released" && <Button busy={act.busy} onClick={() => void call("complete", tl("Technically complete — no new postings."))}>{tl("Technically complete")}</Button>}
          {o.status === "TechnicallyComplete" && <>
            <Button busy={act.busy} onClick={() => void call("reopen", "Reopened.")}>{tl("Reopen")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("close", "Closed.")}>{tl("Close")}</Button>
          </>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      <div className="grid grid-4">
        <div className="stat card"><div className="stat-label">{tl("Budget")}</div><div className="stat-value">{money(o.budget)}</div></div>
        <div className="stat card"><div className="stat-label">{tl("Actual cost")}</div><div className="stat-value">{money(o.actualCost)}</div></div>
        <div className="stat card"><div className="stat-label">{tl("Revenue / recoveries")}</div><div className="stat-value">{money(o.actualRevenue)}</div></div>
        <div className="stat card"><div className="stat-label">{tl("Remaining")}</div><div className="stat-value">{money(o.remaining)}</div>
          <div className="small muted">{o.utilisationPercent === null ? tl("No budget") : tl("{percent}% used", { percent: o.utilisationPercent.toFixed(1) })}</div></div>
      </div>
      {o.description && <p className="muted">{o.description}</p>}
      <div className="card">
        <div className="card-head"><h2>{tl("Postings")}</h2></div>
        {data.postings.length === 0 ? <Empty title="No posted journals yet.">{o.status === "Released" && tl("Choose this order on income or expense lines when entering a journal.")}</Empty> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Date")}</th><th>{tl("Journal")}</th><th>{tl("Account")}</th><th>{tl("Note")}</th><th className="num">{tl("Debit")}</th><th className="num">{tl("Credit")}</th></tr></thead>
          <tbody>{data.postings.map((p, i) => (
            <tr key={i}><td>{date(p.journalDate)}</td><td className="mono"><Link href={`${c.path}/journals/${p.journalId}`}>{p.journalNumber}</Link></td>
              <td>{p.accountCode} · {p.accountName}</td><td>{p.description ?? ""}</td><td className="num">{p.debit ? money(p.debit) : ""}</td><td className="num">{p.credit ? money(p.credit) : ""}</td></tr>
          ))}</tbody>
        </table></div>}
      </div>
    </>
  );
}
