"use client";
import { useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { dateTime, money, monthLabel } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { type DepreciationRun, type DepreciationRunListItem } from "@/lib/hrTypes";
import { MonthField, previousMonthStart } from "@/components/hr";
import { JournalLink, ReasonModal } from "@/components/purchasing";
import { Alert, Button, Empty, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function DepreciationPage() {
  const tl = useT();
  const c = useCompany();
  const { me } = useAuth();
  const { data: runs, error, reload } = useApi<DepreciationRunListItem[]>(`${c.base}/depreciation-runs`);
  const [month, setMonth] = useState(previousMonthStart());
  const [selected, setSelected] = useState<string | null>(null);
  const { data: run, setData: setRun } = useApi<DepreciationRun>(selected ? `${c.base}/depreciation-runs/${selected}` : null);
  const [reversing, setReversing] = useState(false);
  const [key, setKey] = useState(newIdempotencyKey);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const canManage = c.has("assets.manage"), canApprove = c.has("assets.approve");
  const after = async (r: DepreciationRun | null, msg: string) => { if (r) { setRun(r); setSelected(r.id); } else setSelected(null); setNotice(msg); await reload(); };
  const prepare = () => void act.run(async () => {
    const r = await api<DepreciationRun>(`${c.base}/depreciation-runs`, { method: "POST", body: { month }, headers: { "Idempotency-Key": `${key}-${month}` } });
    setKey(newIdempotencyKey()); await after(r, tl("Depreciation prepared for {month}.", { month: monthLabel(month) }));
  });
  const action = (path: string, msg: string, body?: unknown) => void act.run(async () => {
    await after(await api<DepreciationRun>(`${c.base}/depreciation-runs/${run!.id}/${path}`, { method: "POST", body: body ?? {} }), msg);
    setReversing(false);
  });
  const latestPosted = runs?.find((r) => r.status === "Posted")?.id;
  const branch = (id: string) => c.branches.find((b) => b.id === id)?.name ?? "";
  return (
    <>
      <PageHeader title="Depreciation" subtitle="Monthly book depreciation for every asset in use. Prepared by one user, posted by another as one journal per branch." />
      {canManage && <div className="filters">
        <MonthField label={tl("Depreciate up to")} value={month} onChange={setMonth} />
        <Button variant="primary" busy={act.busy} onClick={prepare}>{tl("Prepare depreciation")}</Button>
      </div>}
      <Alert kind="success">{notice}</Alert>
      <Alert>{error ?? act.error}</Alert>
      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>{run ? `${monthLabel(run.month)} — ${money(run.total)}` : tl("Run details")}</h2>
            {run && <div className="row gap-sm">
              <StatusBadge status={run.status} />
              {run.status === "Draft" && canManage && <>
                <Button busy={act.busy} onClick={() => action("recalculate", "Recalculated.")}>{tl("Recalculate")}</Button>
                <Button variant="ghost" busy={act.busy} onClick={() => void act.run(async () => {
                  await api(`${c.base}/depreciation-runs/${run.id}`, { method: "DELETE" }); await after(null, tl("Draft discarded."));
                })}>{tl("Discard")}</Button></>}
              {run.status === "Draft" && canApprove && run.createdBy !== me?.user.id && <Button variant="primary" busy={act.busy} onClick={() => action("post", tl("Depreciation posted."))}>{tl("Post")}</Button>}
              {run.status === "Posted" && canApprove && run.id === latestPosted && <Button variant="danger" onClick={() => setReversing(true)}>{tl("Reverse")}</Button>}
            </div>}
          </div>
          {!run ? <Empty title="Choose a run, or prepare one." /> : <>
            {run.status === "Draft" && run.createdBy === me?.user.id && <div className="card-body"><Alert kind="info">{tl("Another user with approval rights posts this run.")}</Alert></div>}
            {run.reversalReason && <div className="card-body"><Alert kind="warning">{tl("Reversed:")}{" "}{run.reversalReason}</Alert></div>}
            {run.lines.length === 0 ? <Empty title="No assets to depreciate." /> : (
              <div className="table-wrap"><table>
                <thead><tr><th>{tl("Asset")}</th><th>{tl("Branch")}</th><th>{tl("From")}</th><th className="num">{tl("Months")}</th><th className="num">{tl("Opening book value")}</th><th className="num">{tl("Depreciation")}</th></tr></thead>
                <tbody>{run.lines.map((l) => <tr key={l.assetId}><td>{l.assetCode} · {l.assetName}</td><td>{branch(l.branchId)}</td><td>{monthLabel(l.fromMonth)}</td>
                  <td className="num">{l.months}</td><td className="num">{money(l.openingNbv)}</td><td className="num">{money(l.amount)}</td></tr>)}</tbody>
                <tfoot><tr><td colSpan={5}>{tl("Total")}</td><td className="num"><strong>{money(run.total)}</strong></td></tr></tfoot>
              </table></div>
            )}
            <div className="card-body small muted">{tl("Prepared")}{" "}{dateTime(run.createdAt)}{run.postedAt && tl(" · posted {postedAt}", { postedAt: dateTime(run.postedAt) })}
              {run.journalIds.length > 0 && <> · {run.journalIds.map((j, i) => <span key={j}>{i > 0 && ", "}<JournalLink id={j}>{tl("journal {n}", { n: i + 1 })}</JournalLink></span>)}</>}</div>
          </>}
        </div>
        <div className="card">
          <div className="card-head"><h2>{tl("Runs")}</h2></div>
          {!runs ? <Loading /> : runs.length === 0 ? <Empty title="No depreciation runs yet." /> : (
            <div className="table-wrap"><table>
              <tbody>{runs.map((r) => (
                <tr key={r.id} aria-selected={r.id === selected}>
                  <td><Button variant="ghost" onClick={() => setSelected(r.id)}>{monthLabel(r.month)}</Button><div className="muted small">{r.assets}{" "}{tl("asset(s)")}</div></td>
                  <td><StatusBadge status={r.status} /></td><td className="num">{money(r.total)}</td></tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
      </div>
      <ReasonModal title={tl("Reverse depreciation run")} action="Reverse" open={reversing} onClose={() => setReversing(false)} busy={act.busy}
        note={tl("The journals are reversed and the assets return to their earlier values. Only the latest run can be reversed, and not after its assets have been transferred, impaired or sold.")}
        onConfirm={(reason) => action("reverse", tl("Run reversed."), { reason })} />
    </>
  );
}
