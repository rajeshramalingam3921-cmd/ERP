"use client";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { RESULT_LABEL, type ChecklistResult, type SafetyInspection } from "@/lib/ehsTypes";
import { Alert, Button, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";

type Row = { result: ChecklistResult | ""; remarks: string };

export default function InspectionPage() {
  const c = useCompany();
  const { id } = useParams<{ id: string }>();
  const ins = useApi<SafetyInspection>(`${c.base}/ehs/inspections/${id}`);
  const canManage = c.has("ehs.manage");
  const act = useAction();
  const [rows, setRows] = useState<Record<number, Row>>({});
  const [owner, setOwner] = useState("");
  const [due, setDue] = useState("");
  const [reason, setReason] = useState("");
  const i = ins.data;
  useEffect(() => { if (i) setRows(Object.fromEntries(i.items.map((x) => [x.lineNo, { result: x.result ?? "", remarks: x.remarks ?? "" }]))); }, [i]);

  const body = () => ({ items: Object.entries(rows).map(([lineNo, r]) => ({ lineNo: Number(lineNo), result: r.result || null, remarks: r.remarks || null })) });
  const save = () => void act.run(async () => { await api(`${c.base}/ehs/inspections/${id}/results`, { method: "PUT", body: body() }); await ins.reload(); }, "Results saved.");
  const complete = () => void act.run(async () => {
    await api(`${c.base}/ehs/inspections/${id}/results`, { method: "PUT", body: body() });
    await api(`${c.base}/ehs/inspections/${id}/complete`, { method: "POST", body: { actionOwner: owner || null, actionDueDate: due || null } });
    await ins.reload();
  }, "Inspection completed.");
  const cancel = () => void act.run(async () => { await api(`${c.base}/ehs/inspections/${id}/cancel`, { method: "POST", body: { reason } }); await ins.reload(); }, "Inspection cancelled.");

  if (ins.loading && !i) return <Loading />;
  if (!i) return <Alert>{ins.error}</Alert>;
  const draft = canManage && i.status === "Draft";
  const failures = Object.values(rows).filter((r) => r.result === "Fail").length;
  return (
    <>
      <PageHeader title={`Inspection ${i.number}`} subtitle={`${i.checklistName} · ${i.area} · ${date(i.inspectionDate)}${i.inspector ? ` · ${i.inspector}` : ""}`} />
      <div className="toolbar"><StatusBadge status={i.status} />{i.score !== null && <span>Score <strong>{i.score}%</strong> ({i.passed} passed, {i.failed} failed)</span>}</div>
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {i.cancelReason && <Alert kind="info">Cancelled: {i.cancelReason}</Alert>}
      <div className="card"><div className="table-wrap"><table data-testid="inspection-items">
        <thead><tr><th>#</th><th>Check</th><th>Result</th><th>Remarks</th><th>Action</th></tr></thead>
        <tbody>{i.items.map((x) => {
          const r = rows[x.lineNo] ?? { result: "", remarks: "" };
          const set = (p: Partial<Row>) => setRows((all) => ({ ...all, [x.lineNo]: { ...r, ...p } }));
          return (
            <tr key={x.lineNo}>
              <td>{x.lineNo}</td><td>{x.text}</td>
              <td>{draft ? (
                <div className="checks">{(["Pass", "Fail", "NotApplicable"] as ChecklistResult[]).map((v) => (
                  <label key={v} className="check"><input type="radio" name={`line-${x.lineNo}`} aria-label={`Line ${x.lineNo} ${RESULT_LABEL[v]}`} checked={r.result === v} onChange={() => set({ result: v })} /> {RESULT_LABEL[v]}</label>))}</div>
              ) : x.result ? RESULT_LABEL[x.result] : "—"}</td>
              <td>{draft ? <input aria-label={`Line ${x.lineNo} remarks`} value={r.remarks} maxLength={1000} placeholder={r.result === "Fail" ? "What was found (required)" : ""} onChange={(e) => set({ remarks: e.target.value })} /> : x.remarks ?? ""}</td>
              <td>{x.actionId ? <a href={`${c.path}/ehs/actions`}>Action raised</a> : ""}</td>
            </tr>
          );
        })}</tbody>
      </table></div></div>
      {draft && (
        <div className="card"><div className="card-body">
          <p className="muted small">Completing needs a result on every line and a remark on every failure. One action is raised per failed line.</p>
          <div className="form-grid">
            <Field label="Action owner" hint={`For the ${failures} failed line(s)`}><input aria-label="Action owner" value={owner} maxLength={100} onChange={(e) => setOwner(e.target.value)} /></Field>
            <Field label="Action due date"><input aria-label="Action due date" type="date" value={due} onChange={(e) => setDue(e.target.value)} /></Field>
          </div>
          <Button busy={act.busy} onClick={save}>Save results</Button>
          <Button variant="primary" busy={act.busy} onClick={complete}>Complete inspection</Button>
          <div className="toolbar">
            <input aria-label="Cancel reason" placeholder="Reason to cancel" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
            <Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={cancel}>Cancel inspection</Button>
          </div>
        </div></div>
      )}
    </>
  );
}
