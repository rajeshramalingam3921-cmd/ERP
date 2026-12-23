"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { PROVISION_KIND_LABEL, type ProvisionRun } from "@/lib/hrTypes";
import { ExportButtons } from "@/components/ExportButtons";
import { ProvisionTable } from "@/components/provisions";
import { JournalLink, ReasonModal } from "@/components/purchasing";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";

export default function ProvisionRunPage() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const router = useRouter();
  const { me } = useAuth();
  const path = `${c.base}/provision-runs/${id}`;
  const { data: r, error, loading, setData } = useApi<ProvisionRun>(path);
  const [reversing, setReversing] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !r) return <Loading />;
  if (error || !r) return <Alert>{error ?? "Provision run not found."}</Alert>;
  const call = (action: string, body: unknown, msg: string) => act.run(async () => {
    setData(await api<ProvisionRun>(`${path}/${action}`, { method: "POST", body })); setReversing(false); setNotice(msg);
  });
  const canManage = c.has("payroll.manage"), canApprove = c.has("payroll.approve");
  const isPreparer = r.createdBy === me?.user.id;

  return (
    <>
      <PageHeader title={`${PROVISION_KIND_LABEL[r.kind]} provision — ${date(r.asOf)}`}
        subtitle={<><StatusBadge status={r.status} /> &nbsp;{r.lines.length} employee(s) · required {money(r.required)} · change {money(r.change)}</>}
        actions={<>
          <Link className="btn btn-ghost" href={`${c.path}/provisions`}>All provisions</Link>
          {r.status === "Draft" && canManage && <>
            <Button busy={act.busy} onClick={() => void call("recalculate", {}, "Recalculated from current salaries, leave and ledger balances.")}>Recalculate</Button>
            <Button variant="ghost" busy={act.busy} onClick={() => void act.run(async () => {
              await api(path, { method: "DELETE" }); router.push(`${c.path}/provisions`);
            })}>Discard draft</Button>
          </>}
          {r.status === "Draft" && canApprove && !isPreparer &&
            <Button variant="primary" busy={act.busy} onClick={() => void call("post", {}, "Posted to the ledger.")}>Approve &amp; post</Button>}
          {r.status === "Posted" && canApprove && <Button variant="danger" onClick={() => setReversing(true)}>Reverse</Button>}
        </>} />
      <Alert kind="warning"><strong>Needs professional review.</strong> {r.reviewNotice}</Alert>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {r.status === "Draft" && isPreparer && canApprove && <Alert kind="info">Another user with payroll.approve posts this run.</Alert>}
      {r.reverseReason && <Alert kind="warning">Reversed: {r.reverseReason}</Alert>}
      <div className="grid grid-4">
        {([["Required as of date", r.required], ["Held before this run", r.previous], ["Change (Dr expense / Cr provision)", r.change]] as const).map(([l, v]) => (
          <div key={l} className="card stat"><div className="stat-label">{l}</div><div className="stat-value">{money(v)}</div></div>
        ))}
      </div>
      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-head"><h2>By employee</h2><ExportButtons path={path} name={`provision-run_${r.asOf}`} /></div>
        <ProvisionTable lines={r.lines} required={r.required} previous={r.previous} change={r.change} />
        <div className="card-body">
          <p className="muted small">Rule: {r.ruleSummary}</p>
          <p className="small">Prepared {dateTime(r.createdAt)}{r.postedAt && <> · posted {dateTime(r.postedAt)}</>}</p>
          {r.journalIds.length > 0 && <p>Journals: {r.journalIds.map((j, i) => <span key={j}>{i > 0 && " · "}<JournalLink id={j}>{`Journal ${i + 1}`}</JournalLink></span>)}</p>}
        </div>
      </div>
      <ReasonModal title="Reverse provision run" action="Reverse" open={reversing} onClose={() => setReversing(false)} busy={act.busy}
        note="The journals are reversed. Only the latest posted run can be reversed."
        onConfirm={(reason) => void call("reverse", { reason }, "Run reversed.")} />
    </>
  );
}
