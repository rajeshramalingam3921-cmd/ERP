"use client";
import Link from "next/link";
import { useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { DUNNING_LEVEL_LABEL, type DunningCandidate, type DunningNotice, type Paged } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";

export default function Collections() {
  const c = useCompany();
  const [branchId, setBranchId] = useState(defaultBranchId(c.branches));
  const [asOf, setAsOf] = useState(todayIso());
  const [minDays, setMinDays] = useState(1);
  const [interval, setInterval] = useState(7);
  const { data, error, loading, reload } = useApi<DunningCandidate[]>(branchId ? `${c.base}/dunning/candidates${qs({ asOf, branchId, minDaysOverdue: minDays, intervalDays: interval })}` : null);
  const notices = useApi<Paged<DunningNotice>>(`${c.base}/dunning/notices${qs({ pageSize: 25 })}`);
  const [pick, setPick] = useState<Set<string>>(new Set());
  const [result, setResult] = useState<{ issued: DunningNotice[]; skipped: string[] } | null>(null);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const eligible = (data ?? []).filter((d) => !d.blocked);
  const run = () => act.run(async () => {
    const r = await api<{ issued: DunningNotice[]; skipped: string[] }>(`${c.base}/dunning/runs`, { method: "POST",
      body: { branchId, noticeDate: asOf, customerIds: [...pick], minDaysOverdue: minDays, intervalDays: interval }, headers: { "Idempotency-Key": key.current } });
    key.current = newIdempotencyKey();
    setResult(r); setPick(new Set()); reload(); notices.reload();
  });
  return (
    <>
      <PageHeader title="Collections and dunning" subtitle="Customers with overdue invoices; send reminders that escalate from friendly to final notice." />
      <div className="filters">
        <BranchSelect value={branchId} onChange={setBranchId} />
        <Field label="As of"><input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>
        <Field label="Minimum days overdue"><input type="number" min={1} max={365} value={minDays} onChange={(e) => setMinDays(Number(e.target.value) || 1)} /></Field>
        <Field label="Days between reminders"><input type="number" min={1} max={90} value={interval} onChange={(e) => setInterval(Number(e.target.value) || 7)} /></Field>
      </div>
      <Alert>{error ?? act.error}</Alert>
      {result && <Alert kind={result.issued.length ? "success" : "info"}>
        {result.issued.length} reminder(s) issued{result.issued.length > 0 && <>: {result.issued.map((n, i) => <span key={n.id}>{i > 0 && ", "}<Link href={`${c.path}/collections/notices/${n.id}`}>{n.number}</Link></span>)}</>}.
        {result.skipped.length > 0 && <> Skipped: {result.skipped.join("; ")}.</>}
      </Alert>}
      <div className="card">
        <div className="card-head"><h2>Overdue customers</h2>
          {c.has("sales.create") && <div className="row gap-sm">
            <Button variant="ghost" disabled={eligible.length === 0} onClick={() => setPick(new Set(eligible.map((d) => d.customerId)))}>Select all eligible</Button>
            <Button variant="primary" busy={act.busy} disabled={pick.size === 0} onClick={() => void run()}>Issue reminders ({pick.size})</Button>
          </div>}
        </div>
        {loading && !data ? <Loading /> : !data || data.length === 0 ? <Empty title="No customer is overdue by this date." /> : (
          <div className="table-wrap"><table data-testid="dunning-candidates">
            <thead><tr><th></th><th>Customer</th><th className="num">Invoices</th><th className="num">Oldest (days)</th><th className="num">Overdue</th><th>Last reminder</th><th>Next</th><th>Status</th></tr></thead>
            <tbody>{data.map((d) => (
              <tr key={d.customerId}>
                <td>{c.has("sales.create") && <input type="checkbox" aria-label={`Remind ${d.customerName}`} disabled={!!d.blocked} checked={pick.has(d.customerId)}
                  onChange={(e) => setPick((p) => { const n = new Set(p); if (e.target.checked) n.add(d.customerId); else n.delete(d.customerId); return n; })} />}</td>
                <td><Link href={`${c.path}/collections/customers/${d.customerId}`}>{d.customerName}</Link><div className="muted small">{d.customerCode}{d.phone ? ` · ${d.phone}` : ""}</div></td>
                <td className="num">{d.invoices}</td><td className="num">{d.oldestDaysOverdue}</td><td className="num">{money(d.overdue)}</td>
                <td>{d.lastNoticeDate ? `${date(d.lastNoticeDate)} · level ${d.lastLevel}` : "—"}</td>
                <td><Badge tone={d.nextLevel >= 3 ? "bad" : d.nextLevel === 2 ? "warn" : "info"}>{DUNNING_LEVEL_LABEL[d.nextLevel]}</Badge></td>
                <td className="small">{d.blocked ? <span className="muted">{d.blocked}</span> : "Ready"}</td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      <div className="card">
        <div className="card-head"><h2>Recent reminders</h2></div>
        {notices.loading && !notices.data ? <Loading /> : !notices.data || notices.data.items.length === 0 ? <Empty title="No reminders sent yet." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>Number</th><th>Date</th><th>Customer</th><th>Level</th><th>Status</th><th className="num">Overdue then</th><th className="num">Outstanding now</th></tr></thead>
            <tbody>{notices.data.items.map((n) => (
              <tr key={n.id}>
                <td className="mono"><Link href={`${c.path}/collections/notices/${n.id}`}>{n.number}</Link></td><td>{date(n.noticeDate)}</td><td>{n.customerName}</td>
                <td>{DUNNING_LEVEL_LABEL[n.level]}</td><td><StatusBadge status={n.status} /></td><td className="num">{money(n.totalOverdue)}</td><td className="num">{money(n.outstandingNow)}</td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
    </>
  );
}
