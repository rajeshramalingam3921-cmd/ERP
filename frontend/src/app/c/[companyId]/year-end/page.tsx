"use client";
import Link from "@/components/Link";
import { useEffect, useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, rupees } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { YearEndClosing, YearEndPreview } from "@/lib/types";
import { useYears, YearSelect } from "@/components/budgets";
import { ReasonModal } from "@/components/purchasing";
import { Alert, Button, Empty, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function YearEndPage() {
  const tl = useT();
  const c = useCompany();
  const { me } = useAuth();
  const { years, current } = useYears();
  const [fy, setFy] = useState("");
  const [reAccount, setReAccount] = useState("");
  const [notice, setNotice] = useState<string | null>(null);
  const [modal, setModal] = useState<{ kind: "reject" | "reverse"; id: string } | null>(null);
  const [tick, setTick] = useState(0);
  const key = useRef(newIdempotencyKey());
  const act = useAction();
  useEffect(() => { if (!fy && current) setFy(current.id); }, [fy, current]);

  const preview = useApi<YearEndPreview>(fy ? `${c.base}/year-end/preview${qs({ financialYearId: fy, retainedEarningsAccountId: reAccount, t: tick })}` : null, { written: true });
  const list = useApi<YearEndClosing[]>(fy ? `${c.base}/year-end/closings${qs({ financialYearId: fy, t: tick })}` : null);
  const canRequest = c.has("fy.manage");
  const canApprove = c.has("journal.approve");
  const canReverse = c.has("fy.manage") && c.has("journal.reverse");
  const equity = c.accounts.filter((a) => a.type === "Equity" && !a.isGroup && a.isActive);
  const p = preview.data;

  const done = (msg: string) => { setNotice(msg); setTick((t) => t + 1); };
  const request = () => void act.run(async () => {
    const r = await api<YearEndClosing>(`${c.base}/year-end/closings`, { method: "POST", body: { financialYearId: fy, retainedEarningsAccountId: reAccount || null },
      headers: { "Idempotency-Key": key.current } });
    key.current = newIdempotencyKey();
    done(r.status === "Posted" ? tl("Closing posted: {amount} transferred to {retainedEarningsAccount}.", { amount: rupees(r.amount), retainedEarningsAccount: r.retainedEarningsAccount }) : tl("Closing requested; another user approves it."));
  });
  const decide = (id: string, path: string, msg: string, body?: unknown) => void act.run(async () => {
    await api(`${c.base}/year-end/closings/${id}/${path}`, { method: "POST", body: body ?? {} });
    done(msg);
  });

  return (
    <>
      <PageHeader title="Year-end closing" subtitle="Transfers the year's income and expense balances to retained earnings through journals dated on the last day of the year." />
      <div className="filters">
        <YearSelect value={fy} onChange={(v) => { setFy(v); setNotice(null); }} years={years} />
        <Field label="Retained earnings ledger">
          <select value={reAccount} onChange={(e) => setReAccount(e.target.value)} style={{ minWidth: 260 }}>
            <option value="">{tl("Default (retained earnings)")}</option>
            {equity.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
          </select>
        </Field>
      </div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error ?? preview.error ?? list.error}</Alert>
      {!p ? (preview.loading ? <Loading /> : null) : (
        <div className="stack">
          <div className="grid grid-4">
            <div className="card stat"><div className="stat-label">{tl("Income to close")}</div><div className="stat-value">{rupees(p.totalIncome)}</div></div>
            <div className="card stat"><div className="stat-label">{tl("Expenses to close")}</div><div className="stat-value">{rupees(p.totalExpenses)}</div></div>
            <div className="card stat"><div className="stat-label">{p.netProfit >= 0 ? tl("Profit to transfer") : tl("Loss to transfer")}</div>
              <div className={`stat-value ${p.netProfit < 0 ? "neg" : ""}`}>{rupees(p.netProfit)}</div>
              <div className="stat-sub">{tl("to {account} on {date}", { account: p.retainedEarningsAccount ?? "—", date: date(p.closingDate) })}</div></div>
            <div className="card stat"><div className="stat-label">{tl("Year")}{" "}{p.financialYear}</div><div className="stat-value">{tl(p.yearStatus)}</div>
              <div className="stat-sub">{p.branches.length}{" "}{tl("branch(es) with balances")}</div></div>
          </div>
          {p.blockers.length > 0 && <Alert kind="warning">{p.blockers.map((b) => <div key={b}>{tl(b)}</div>)}</Alert>}
          {p.pendingJournals > 0 && <p className="small"><Link href={`${c.path}/journals?status=PendingApproval`}>{tl("Journals awaiting approval")}</Link></p>}
          {canRequest && (
            <div className="row gap-sm">
              <Button variant="primary" busy={act.busy} disabled={p.blockers.length > 0} onClick={request}>
                {c.company.requireJournalApproval ? tl("Request closing") : tl("Post closing")}
              </Button>
              <span className="muted small">{c.company.requireJournalApproval ? tl("A second user with journal approval rights approves it; balances are taken again at posting.") : tl("Posts immediately.")}</span>
            </div>
          )}
          <div className="grid grid-2">
            <div className="card">
              <div className="card-head"><h2>{tl("Ledgers to close")}</h2></div>
              {p.accounts.length === 0 ? <Empty title="Nothing left to close for this year." /> : (
                <div className="table-wrap"><table>
                  <thead><tr><th>{tl("Ledger")}</th><th>{tl("Type")}</th><th className="num">{tl("Balance for the year")}</th></tr></thead>
                  <tbody>{p.accounts.map((a) => (
                    <tr key={a.accountId}><td><Link href={`${c.path}/reports/ledger?account=${a.accountId}&from=${years.find((y) => y.id === fy)?.startDate ?? ""}&to=${p.closingDate}`}>{a.code} · {a.name}</Link></td>
                      <td>{tl(a.type)}</td><td className="num">{money(a.balance)}</td></tr>
                  ))}</tbody>
                </table></div>
              )}
            </div>
            <div className="card">
              <div className="card-head"><h2>{tl("By branch")}</h2><span className="muted small">{tl("One closing journal per branch")}</span></div>
              {p.branches.length === 0 ? <Empty title="No balances." /> : (
                <div className="table-wrap"><table>
                  <thead><tr><th>{tl("Branch")}</th><th className="num">{tl("Ledgers")}</th><th className="num">{tl("Profit")}</th></tr></thead>
                  <tbody>{p.branches.map((b) => (
                    <tr key={b.branchId}><td>{b.code} · {b.name}</td><td className="num">{b.ledgers}</td><td className={`num ${b.netProfit < 0 ? "neg" : ""}`}>{money(b.netProfit)}</td></tr>
                  ))}</tbody>
                </table></div>
              )}
            </div>
          </div>
        </div>
      )}

      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-head"><h2>{tl("Closings for this year")}</h2></div>
        {!list.data ? <Loading /> : list.data.length === 0 ? <Empty title="No closing has been requested for this year." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Requested")}</th><th>{tl("Status")}</th><th className="num">{tl("Amount")}</th><th>{tl("Journals")}</th><th>{tl("Approval")}</th><th /></tr></thead>
            <tbody>{list.data.map((y) => {
              const maker = y.createdBy === me?.user.id;
              return (
                <tr key={y.id}>
                  <td>{dateTime(y.createdAt)}<div className="muted small">{y.createdByName}</div></td>
                  <td><StatusBadge status={y.status} />
                    {y.rejectionReason && <div className="muted small">{tl("Rejected:")}{" "}{y.rejectionReason}</div>}
                    {y.reversalReason && <div className="muted small">{tl("Reversed:")}{" "}{y.reversalReason}</div>}</td>
                  <td className="num">{y.status === "PendingApproval" || y.status === "Rejected" ? "—" : money(y.amount)}</td>
                  <td>{y.journals.map((j) => <div key={j.id}><Link href={`${c.path}/journals/${j.id}`}>{j.number ?? tl("draft")}</Link> <span className="muted small">{j.branchName} · {money(j.amount)}</span></div>)}</td>
                  <td className="small">{y.approvedByName ? `${y.approvedByName}, ${dateTime(y.approvedAt!)}` : ""}</td>
                  <td className="num">
                    {y.status === "PendingApproval" && canApprove && !maker && <>
                      <Button variant="primary" busy={act.busy} onClick={() => decide(y.id, "approve", tl("Closing approved and posted."))}>{tl("Approve")}</Button>{" "}
                      <Button onClick={() => setModal({ kind: "reject", id: y.id })}>{tl("Reject")}</Button>
                    </>}
                    {y.status === "PendingApproval" && maker && <span className="muted small">{tl("Awaiting another user")}</span>}
                    {y.status === "Posted" && canReverse && <Button onClick={() => setModal({ kind: "reverse", id: y.id })}>{tl("Reverse")}</Button>}
                  </td>
                </tr>
              );
            })}</tbody>
          </table></div>
        )}
      </div>
      <ReasonModal title={modal?.kind === "reverse" ? tl("Reverse closing") : tl("Reject closing")} action={modal?.kind === "reverse" ? tl("Reverse") : tl("Reject")}
        open={!!modal} onClose={() => setModal(null)} busy={act.busy}
        note={modal?.kind === "reverse" ? tl("Each closing journal is reversed on the year-end date; the income and expense balances return.") : tl("The request is closed without posting.")}
        onConfirm={(reason) => {
          const m = modal!; setModal(null);
          decide(m.id, m.kind, m.kind === "reverse" ? tl("Closing reversed.") : tl("Closing rejected."), { reason });
        }} />
    </>
  );
}
