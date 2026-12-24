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
import { useT } from "@/lib/i18n";

export default function ProvisionRunPage() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const router = useRouter();
  const { me } = useAuth();
  const path = `${c.base}/provision-runs/${id}`;
  const { data: r, error, loading, setData } = useApi<ProvisionRun>(path, { written: true });
  const [reversing, setReversing] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !r) return <Loading />;
  if (error || !r) return <Alert>{error ?? tl("Provision run not found.")}</Alert>;
  const call = (action: string, body: unknown, msg: string) => act.run(async () => {
    setData(await api<ProvisionRun>(`${path}/${action}`, { method: "POST", body })); setReversing(false); setNotice(msg);
  });
  const canManage = c.has("payroll.manage"), canApprove = c.has("payroll.approve");
  const isPreparer = r.createdBy === me?.user.id;

  return (
    <>
      <PageHeader title={tl("{kind} provision — {asOf}", { kind: tl(PROVISION_KIND_LABEL[r.kind]), asOf: date(r.asOf) })}
        subtitle={<><StatusBadge status={r.status} />&nbsp;{tl("{count} employee(s)", { count: r.lines.length })}{" "}· {tl("required {required}", { required: money(r.required) })}{" "}· {tl("change {change}", { change: money(r.change) })}</>}
        actions={<>
          <Link className="btn btn-ghost" href={`${c.path}/provisions`}>{tl("All provisions")}</Link>
          {r.status === "Draft" && canManage && <>
            <Button busy={act.busy} onClick={() => void call("recalculate", {}, tl("Recalculated from current salaries, leave and ledger balances."))}>{tl("Recalculate")}</Button>
            <Button variant="ghost" busy={act.busy} onClick={() => void act.run(async () => {
              await api(path, { method: "DELETE" }); router.push(`${c.path}/provisions`);
            })}>{tl("Discard draft")}</Button>
          </>}
          {r.status === "Draft" && canApprove && !isPreparer &&
            <Button variant="primary" busy={act.busy} onClick={() => void call("post", {}, tl("Posted to the ledger."))}>{tl("Approve & post")}</Button>}
          {r.status === "Posted" && canApprove && <Button variant="danger" onClick={() => setReversing(true)}>{tl("Reverse")}</Button>}
        </>} />
      <Alert kind="warning"><strong>{tl("Needs professional review.")}</strong> {tl(r.reviewNotice)}</Alert>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {r.status === "Draft" && isPreparer && canApprove && <Alert kind="info">{tl("Another user with payroll.approve posts this run.")}</Alert>}
      {r.reverseReason && <Alert kind="warning">{tl("Reversed: {reverseReason}", { reverseReason: r.reverseReason })}</Alert>}
      <div className="grid grid-4">
        {([["Required as of date", r.required], ["Held before this run", r.previous], ["Change (Dr expense / Cr provision)", r.change]] as const).map(([l, v]) => (
          <div key={l} className="card stat"><div className="stat-label">{tl(l)}</div><div className="stat-value">{money(v)}</div></div>
        ))}
      </div>
      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-head"><h2>{tl("By employee")}</h2><ExportButtons path={path} name={`provision-run_${r.asOf}`} /></div>
        <ProvisionTable lines={r.lines} required={r.required} previous={r.previous} change={r.change} />
        <div className="card-body">
          <p className="muted small">{tl("Rule: {ruleSummary}", { ruleSummary: r.ruleSummary })}</p>
          <p className="small">{tl("Prepared {createdAt}", { createdAt: dateTime(r.createdAt) })}{r.postedAt && <>{" "}· {tl("posted {postedAt}", { postedAt: dateTime(r.postedAt) })}</>}</p>
          {r.journalIds.length > 0 && <p>{tl("Journals:")}{" "}{r.journalIds.map((j, i) => <span key={j}>{i > 0 && " · "}<JournalLink id={j}>{tl("Journal {n}", { n: i + 1 })}</JournalLink></span>)}</p>}
        </div>
      </div>
      <ReasonModal title={tl("Reverse provision run")} action="Reverse" open={reversing} onClose={() => setReversing(false)} busy={act.busy}
        note={tl("The journals are reversed. Only the latest posted run can be reversed.")}
        onConfirm={(reason) => void call("reverse", { reason }, tl("Run reversed."))} />
    </>
  );
}
