"use client";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import type { Allocation, ResourceLoad } from "@/lib/phase3bTypes";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";

type ProjectRef = { id: string; code: string; name: string; status: string };
type EmployeeRef = { id: string; code: string; name: string };

const addDays = (iso: string, n: number) => { const d = new Date(`${iso}T00:00:00`); d.setDate(d.getDate() + n); return d.toISOString().slice(0, 10); };

/** 14 Project resource allocation: who works on which project, when, and at what share of their time (never over 100% on a day). */
export default function ProjectResourcesPage() {
  const c = useCompany();
  const canManage = c.has("company.manage");
  const [from, setFrom] = useState(todayIso());
  const [to, setTo] = useState(addDays(todayIso(), 90));
  const load = useApi<ResourceLoad>(`${c.base}/projects/resource-load${qs({ from, to })}`);
  const projects = useApi<ProjectRef[]>(`${c.base}/projects`);
  const employees = useApi<Paged<EmployeeRef>>(canManage && c.has("hr.view") ? `${c.base}/employees?status=Active&pageSize=200` : null);
  const [projectId, setProjectId] = useState("");
  const allocations = useApi<Allocation[]>(projectId ? `${c.base}/projects/${projectId}/allocations` : null);
  const act = useAction();
  const [f, setF] = useState({ employeeId: "", role: "", fromDate: todayIso(), toDate: addDays(todayIso(), 30), percent: "50" });
  const [cancelId, setCancelId] = useState<string | null>(null);
  const [reason, setReason] = useState("");
  const refresh = () => { allocations.reload(); load.reload(); };
  const create = () => void act.run(async () => {
    await api(`${c.base}/projects/${projectId}/allocations`, { method: "POST", body: {
      employeeId: f.employeeId, role: f.role || null, fromDate: f.fromDate, toDate: f.toDate, percent: Number(f.percent) } });
    refresh();
  }, "Allocated.");
  const cancel = () => cancelId && void act.run(async () => {
    await api(`${c.base}/projects/${projectId}/allocations/${cancelId}/cancel`, { method: "POST", body: { reason } });
    setCancelId(null); setReason(""); refresh();
  });
  const open = (projects.data ?? []).filter((p) => p.status !== "Completed" && p.status !== "Cancelled");

  return (
    <>
      <PageHeader title="Project resources" subtitle="Allocate people to projects and see each person's load" />
      <p className="muted small">An allocation gives a share of a person&apos;s working time to a project between two dates. On any single day a person&apos;s active
        allocations cannot add up to more than 100%. Cancelled allocations are kept with their reason.</p>

      <div className="card"><div className="card-head"><h2>Allocations by project</h2></div><div className="card-body">
        <Field label="Project"><select aria-label="Project" value={projectId} onChange={(e) => setProjectId(e.target.value)}>
          <option value="">Choose a project…</option>{(projects.data ?? []).map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name} ({p.status})</option>)}</select></Field>
        {projectId && canManage && open.some((p) => p.id === projectId) && (
          <div className="form-grid">
            <Field label="Employee" required><select aria-label="Employee" value={f.employeeId} onChange={(e) => setF({ ...f, employeeId: e.target.value })}>
              <option value="">Choose…</option>{(employees.data?.items ?? []).map((e) => <option key={e.id} value={e.id}>{e.code} · {e.name}</option>)}</select></Field>
            <Field label="Role"><input aria-label="Role" value={f.role} maxLength={100} onChange={(e) => setF({ ...f, role: e.target.value })} /></Field>
            <Field label="From"><input aria-label="From date" type="date" value={f.fromDate} onChange={(e) => setF({ ...f, fromDate: e.target.value })} /></Field>
            <Field label="To"><input aria-label="To date" type="date" value={f.toDate} onChange={(e) => setF({ ...f, toDate: e.target.value })} /></Field>
            <Field label="Share of time (%)"><input aria-label="Share of time" inputMode="numeric" value={f.percent} onChange={(e) => setF({ ...f, percent: e.target.value })} /></Field>
            <div><Button variant="primary" busy={act.busy} disabled={!f.employeeId || !(Number(f.percent) >= 1 && Number(f.percent) <= 100)} onClick={create}>Allocate</Button></div>
          </div>
        )}
        <Alert>{act.error}</Alert>{act.notice && <Alert kind="success">{act.notice}</Alert>}
        {projectId && (allocations.loading && !allocations.data ? <Loading /> : !allocations.data?.length ? <p className="muted">Nobody allocated yet.</p> : (
          <div className="table-wrap"><table data-testid="allocations">
            <thead><tr><th>Employee</th><th>Role</th><th>From</th><th>To</th><th className="num">Share</th><th /></tr></thead>
            <tbody>{allocations.data.map((a) => (
              <tr key={a.id}><td>{a.employeeCode} · {a.employeeName}</td><td>{a.role ?? ""}</td><td>{date(a.fromDate)}</td><td>{date(a.toDate)}</td>
                <td className="num">{a.percent}%</td>
                <td>{a.isCancelled ? <><Badge>Cancelled</Badge> <span className="muted small">{a.cancelReason}</span></> : canManage && (cancelId === a.id ? (
                  <span className="inline-form"><input aria-label="Cancel reason" placeholder="Reason" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
                    <Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={cancel}>Cancel allocation</Button></span>
                ) : <Button variant="ghost" onClick={() => { setCancelId(a.id); setReason(""); }}>Cancel</Button>)}</td></tr>))}</tbody>
          </table></div>
        ))}
      </div></div>

      <div className="card"><div className="card-head"><h2>Resource load</h2>
        <div className="filters"><input aria-label="Load from" type="date" value={from} onChange={(e) => setFrom(e.target.value)} />
          <input aria-label="Load to" type="date" value={to} onChange={(e) => setTo(e.target.value)} /></div></div>
        <Alert>{load.error}</Alert>
        {load.loading && !load.data ? <Loading /> : !load.data?.people.length ? <Empty title="Nobody is allocated in this window." /> : (
          <div className="table-wrap"><table data-testid="resource-load">
            <thead><tr><th>Employee</th><th className="num">Projects</th><th className="num">Peak load</th><th>Allocations</th></tr></thead>
            <tbody>{load.data.people.map((p) => (
              <tr key={p.employeeId}><td>{p.employeeCode} · {p.employeeName}</td><td className="num">{p.projects}</td>
                <td className="num"><Badge tone={p.peakPercent >= 100 ? "warn" : "good"}>{p.peakPercent}%</Badge></td>
                <td className="small">{p.allocations.map((a) => `${a.projectCode} ${a.percent}% (${date(a.fromDate)} – ${date(a.toDate)})`).join("; ")}</td></tr>))}</tbody>
          </table></div>
        )}
        {load.data && <p className="muted small">{load.data.explanation}</p>}
      </div>
    </>
  );
}
