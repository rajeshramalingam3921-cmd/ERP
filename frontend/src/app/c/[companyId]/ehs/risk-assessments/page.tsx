"use client";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { BAND_LABEL, BAND_TONE, type RiskAssessment, type RiskBand, type RiskStatus } from "@/lib/phase3bTypes";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";

type LineDraft = { hazard: string; consequence: string; existingControls: string; likelihood: string; severity: string; additionalControls: string;
  residualLikelihood: string; residualSeverity: string; owner: string; targetDate: string };
type Draft = { id: string | null; branchId: string; activity: string; area: string; team: string; assessedOn: string; reviewDue: string; lines: LineDraft[] };
const blankLine: LineDraft = { hazard: "", consequence: "", existingControls: "", likelihood: "1", severity: "1", additionalControls: "", residualLikelihood: "", residualSeverity: "", owner: "", targetDate: "" };
const band = (r: number): RiskBand => (r >= 15 ? "VeryHigh" : r >= 10 ? "High" : r >= 5 ? "Medium" : "Low");
const STATUS_TONE: Record<RiskStatus, "neutral" | "info" | "good"> = { Draft: "neutral", Submitted: "info", Approved: "good", Superseded: "neutral", Cancelled: "neutral" };
const Scale = ({ label, value, onChange, blank }: { label: string; value: string; onChange: (v: string) => void; blank?: boolean }) => (
  <select aria-label={label} value={value} onChange={(e) => onChange(e.target.value)}>
    {blank && <option value="">–</option>}{[1, 2, 3, 4, 5].map((n) => <option key={n} value={n}>{n}</option>)}</select>);
function Rating({ r }: { r: number | null }) {
  if (r === null) return null;
  const b = band(r);
  return <Badge tone={BAND_TONE[b]}>{r} · {BAND_LABEL[b]}</Badge>;
}

/** 16 Hazard identification and risk assessment (HIRA): likelihood × severity, with controls required for very high risks. */
export default function RiskAssessmentsPage() {
  const c = useCompany();
  const [status, setStatus] = useState<RiskStatus | "">("");
  const list = useApi<RiskAssessment[]>(`${c.base}/ehs/risk-assessments${qs({ status: status || undefined })}`);
  const canManage = c.has("ehs.manage");
  const canApprove = c.has("ehs.approve");
  const act = useAction();
  const [draft, setDraft] = useState<Draft | null>(null);
  const [view, setView] = useState<RiskAssessment | null>(null);
  const [reason, setReason] = useState("");

  const newDraft = (): Draft => ({ id: null, branchId: defaultBranchId(c.branches), activity: "", area: "", team: "", assessedOn: todayIso(), reviewDue: "", lines: [{ ...blankLine }] });
  const fromView = (r: RiskAssessment): Draft => ({ id: r.id, branchId: r.branchId, activity: r.activity, area: r.area ?? "", team: r.team ?? "", assessedOn: r.assessedOn,
    reviewDue: r.reviewDue ?? "", lines: r.lines.map((l) => ({ hazard: l.hazard, consequence: l.consequence ?? "", existingControls: l.existingControls ?? "",
      likelihood: String(l.likelihood), severity: String(l.severity), additionalControls: l.additionalControls ?? "", residualLikelihood: l.residualLikelihood?.toString() ?? "",
      residualSeverity: l.residualSeverity?.toString() ?? "", owner: l.owner ?? "", targetDate: l.targetDate ?? "" })) });
  const setLine = (i: number, p: Partial<LineDraft>) => draft && setDraft({ ...draft, lines: draft.lines.map((l, j) => (j === i ? { ...l, ...p } : l)) });
  const n = (s: string) => (s ? Number(s) : null);

  const save = () => draft && void act.run(async () => {
    const r = await api<RiskAssessment>(`${c.base}/ehs/risk-assessments${draft.id ? `/${draft.id}` : ""}`, { method: draft.id ? "PUT" : "POST", body: {
      branchId: draft.branchId, activity: draft.activity, area: draft.area || null, team: draft.team || null, assessedOn: draft.assessedOn, reviewDue: draft.reviewDue || null,
      lines: draft.lines.map((l) => ({ hazard: l.hazard, consequence: l.consequence || null, existingControls: l.existingControls || null, likelihood: Number(l.likelihood),
        severity: Number(l.severity), additionalControls: l.additionalControls || null, residualLikelihood: n(l.residualLikelihood), residualSeverity: n(l.residualSeverity),
        owner: l.owner || null, targetDate: l.targetDate || null })) } });
    setDraft(null); setView(r); list.reload();
  });
  const step = (r: RiskAssessment, action: string, body?: object) => void act.run(async () => {
    const next = await api<RiskAssessment>(`${c.base}/ehs/risk-assessments/${r.id}/${action}`, { method: "POST", body });
    setView(next); setReason(""); list.reload();
  });

  return (
    <>
      <PageHeader title="Risk assessment (HIRA)" subtitle="Hazards rated by likelihood × severity, before and after controls"
        actions={canManage && !draft ? <Button variant="primary" onClick={() => setDraft(newDraft())}>New assessment</Button> : undefined} />
      <p className="muted small">Likelihood and severity are rated 1–5; the rating is their product (1–4 low, 5–9 medium, 10–14 high, 15–25 very high). A very high
        hazard cannot be submitted without additional controls that bring its residual rating down. Approval is by an EHS approver who did not submit it. To change an
        approved assessment, revise it: the new revision supersedes the old one when approved.</p>
      {draft && (
        <div className="card"><div className="card-body">
          <div className="form-grid">
            <Field label="Branch"><BranchSelect value={draft.branchId} disabled={!!draft.id} onChange={(id) => setDraft({ ...draft, branchId: id })} /></Field>
            <Field label="Activity / task" required><input aria-label="Activity" value={draft.activity} maxLength={200} onChange={(e) => setDraft({ ...draft, activity: e.target.value })} /></Field>
            <Field label="Area"><input aria-label="Area" value={draft.area} maxLength={200} onChange={(e) => setDraft({ ...draft, area: e.target.value })} /></Field>
            <Field label="Assessment team"><input aria-label="Team" value={draft.team} maxLength={200} onChange={(e) => setDraft({ ...draft, team: e.target.value })} /></Field>
            <Field label="Assessed on"><input aria-label="Assessed on" type="date" value={draft.assessedOn} onChange={(e) => setDraft({ ...draft, assessedOn: e.target.value })} /></Field>
            <Field label="Review due"><input aria-label="Review due" type="date" value={draft.reviewDue} onChange={(e) => setDraft({ ...draft, reviewDue: e.target.value })} /></Field>
          </div>
          <div className="table-wrap"><table data-testid="hira-lines">
            <thead><tr><th>Hazard</th><th>Existing controls</th><th>L</th><th>S</th><th>Rating</th><th>Additional controls</th><th>Res. L</th><th>Res. S</th><th>Residual</th><th /></tr></thead>
            <tbody>{draft.lines.map((l, i) => {
              const rating = Number(l.likelihood) * Number(l.severity);
              const residual = l.residualLikelihood && l.residualSeverity ? Number(l.residualLikelihood) * Number(l.residualSeverity) : null;
              return (
                <tr key={i}>
                  <td><input aria-label={`Hazard ${i + 1}`} value={l.hazard} maxLength={300} onChange={(e) => setLine(i, { hazard: e.target.value })} /></td>
                  <td><input aria-label={`Existing controls ${i + 1}`} value={l.existingControls} maxLength={1000} onChange={(e) => setLine(i, { existingControls: e.target.value })} /></td>
                  <td><Scale label={`Likelihood ${i + 1}`} value={l.likelihood} onChange={(v) => setLine(i, { likelihood: v })} /></td>
                  <td><Scale label={`Severity ${i + 1}`} value={l.severity} onChange={(v) => setLine(i, { severity: v })} /></td>
                  <td><Rating r={rating} /></td>
                  <td><input aria-label={`Additional controls ${i + 1}`} value={l.additionalControls} maxLength={1000} onChange={(e) => setLine(i, { additionalControls: e.target.value })} /></td>
                  <td><Scale label={`Residual likelihood ${i + 1}`} blank value={l.residualLikelihood} onChange={(v) => setLine(i, { residualLikelihood: v })} /></td>
                  <td><Scale label={`Residual severity ${i + 1}`} blank value={l.residualSeverity} onChange={(v) => setLine(i, { residualSeverity: v })} /></td>
                  <td><Rating r={residual} /></td>
                  <td>{draft.lines.length > 1 && <Button variant="ghost" onClick={() => setDraft({ ...draft, lines: draft.lines.filter((_, j) => j !== i) })}>Remove</Button>}</td>
                </tr>);
            })}</tbody>
          </table></div>
          <Button onClick={() => setDraft({ ...draft, lines: [...draft.lines, { ...blankLine }] })}>Add hazard</Button>
          <Alert>{act.error}</Alert>
          <Button variant="primary" busy={act.busy} disabled={!draft.activity.trim() || draft.lines.some((l) => !l.hazard.trim())} onClick={save}>Save draft</Button>
          <Button variant="ghost" onClick={() => setDraft(null)}>Close</Button>
        </div></div>
      )}
      <div className="filters"><select aria-label="Status filter" value={status} onChange={(e) => setStatus(e.target.value as RiskStatus | "")}>
        <option value="">All statuses</option>{(["Draft", "Submitted", "Approved", "Superseded", "Cancelled"] as RiskStatus[]).map((s) => <option key={s}>{s}</option>)}</select></div>
      <Alert>{list.error}</Alert>
      {list.loading && !list.data ? <Loading /> : !list.data?.length ? <Empty title="No risk assessments yet." /> : (
        <div className="card"><div className="table-wrap"><table data-testid="hira-list">
          <thead><tr><th>Number</th><th>Activity</th><th>Area</th><th>Assessed</th><th>Highest risk</th><th className="num">Very high</th><th>Review due</th><th>Status</th></tr></thead>
          <tbody>{list.data.map((r) => (
            <tr key={r.id} className="clickable" onClick={() => setView(r)}>
              <td className="mono">{r.number ?? "Draft"}</td><td>{r.activity}</td><td>{r.area ?? ""}</td><td>{date(r.assessedOn)}</td><td><Rating r={r.highestRating} /></td>
              <td className="num">{r.highRiskLines}</td><td>{date(r.reviewDue)}{r.reviewOverdue && <> <Badge tone="bad">Overdue</Badge></>}</td>
              <td><Badge tone={STATUS_TONE[r.status]}>{r.status}</Badge></td>
            </tr>))}</tbody>
        </table></div></div>
      )}
      <Modal title={view ? `${view.number ?? "Draft"} · ${view.activity}` : ""} open={view !== null} onClose={() => setView(null)} size="lg">
        {view && <>
          <Alert>{act.error}</Alert>
          {view.returnReason && view.status === "Draft" && <Alert kind="warning">Returned: {view.returnReason}</Alert>}
          <div className="table-wrap"><table>
            <thead><tr><th>#</th><th>Hazard</th><th>Existing controls</th><th>Rating</th><th>Additional controls</th><th>Residual</th></tr></thead>
            <tbody>{view.lines.map((l) => (
              <tr key={l.id}><td>{l.lineNo}</td><td>{l.hazard}</td><td>{l.existingControls ?? ""}</td><td><Rating r={l.rating} /></td>
                <td>{l.additionalControls ?? ""}</td><td><Rating r={l.residualRating} /></td></tr>))}</tbody>
          </table></div>
          <div className="actions">
            {canManage && view.status === "Draft" && <><Button onClick={() => { setDraft(fromView(view)); setView(null); }}>Edit</Button>
              <Button variant="primary" onClick={() => step(view, "submit")}>Submit for approval</Button></>}
            {canApprove && view.status === "Submitted" && <Button variant="primary" onClick={() => step(view, "approve")}>Approve</Button>}
            {canManage && view.status === "Approved" && <Button onClick={() => step(view, "revise")}>Start revision</Button>}
            {((canApprove && view.status === "Submitted") || (canManage && (view.status === "Draft" || view.status === "Submitted"))) && <>
              <input aria-label="Reason" placeholder="Reason" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
              {canApprove && view.status === "Submitted" && <Button disabled={!reason.trim()} onClick={() => step(view, "return", { reason })}>Return for changes</Button>}
              {canManage && <Button variant="danger" disabled={!reason.trim()} onClick={() => step(view, "cancel", { reason })}>Cancel assessment</Button>}</>}
          </div>
        </>}
      </Modal>
    </>
  );
}
