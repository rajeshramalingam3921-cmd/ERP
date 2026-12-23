"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, parseDecimal } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { WbsReport, WbsRow } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";

type Form = { id: string | null; code: string; name: string; parentId: string; hours: string; cost: string; isActive: boolean };

export default function WbsPage() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const url = `${c.base}/projects/${id}/wbs`;
  const { data, error, loading, setData } = useApi<WbsReport>(url);
  const [form, setForm] = useState<Form | null>(null);
  const act = useAction();
  const can = c.has("company.manage");
  const save = () => act.run(async () => {
    if (!form) return;
    const hours = parseDecimal(form.hours || "0", 2), cost = parseDecimal(form.cost || "0", 2);
    if (hours === null || cost === null) { act.setError("Budgets are numbers with at most 2 decimals."); return; }
    setData(await api<WbsReport>(form.id ? `${url}/${form.id}` : url, { method: form.id ? "PUT" : "POST",
      body: { code: form.code, name: form.name, parentId: form.parentId || null, budgetHours: hours, budgetCost: cost, isActive: form.isActive } }));
    setForm(null);
  }, "WBS element saved.");
  const edit = (w: WbsRow) => setForm({ id: w.id, code: w.code, name: w.name, parentId: w.parentId ?? "", hours: String(w.budgetHours), cost: String(w.budgetCost), isActive: w.isActive });
  if (loading && !data) return <Loading />;
  if (!data) return <Alert>{error}</Alert>;
  return (
    <>
      <PageHeader title={`WBS · ${data.projectCode}`} subtitle={data.projectName}
        actions={<><Link className="btn btn-ghost" href={`${c.path}/projects`}>All projects</Link>
          {can && <Button variant="primary" onClick={() => setForm({ id: null, code: "", name: "", parentId: "", hours: "0", cost: "0", isActive: true })}>Add element</Button>}</>} />
      <Alert kind="success">{act.notice}</Alert>
      <div className="grid grid-4">
        <div className="stat card"><div className="stat-label">Approved hours</div><div className="stat-value">{data.projectHours}</div></div>
        <div className="stat card"><div className="stat-label">Labour cost</div><div className="stat-value">{data.costVisible ? money(data.projectLabourCost) : "Hidden"}</div></div>
        <div className="stat card"><div className="stat-label">Hours not on a WBS element</div><div className="stat-value">{data.unassignedHours}</div></div>
        <div className="stat card"><div className="stat-label">Hours awaiting approval</div><div className="stat-value">{data.pendingHours}</div></div>
      </div>
      <div className="card">
        {!data.elements.length ? <Empty title="No WBS elements yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>Element</th><th className="num">Budget hours</th><th className="num">Actual hours</th><th className="num">Used</th>
            <th className="num">Budget cost</th>{data.costVisible && <th className="num">Labour cost</th>}<th /></tr></thead>
          <tbody>{data.elements.map((w) => (
            <tr key={w.id}><td style={{ paddingLeft: 12 + w.level * 20 }}><span className="mono">{w.code}</span> {w.name}{!w.isActive && <> <Badge>Inactive</Badge></>}</td>
              <td className="num">{w.totalBudgetHours}</td><td className="num">{w.totalHours}</td>
              <td className="num">{w.hoursUsedPercent === null ? "—" : <Badge tone={w.hoursUsedPercent > 100 ? "bad" : w.hoursUsedPercent > 80 ? "warn" : "good"}>{w.hoursUsedPercent}%</Badge>}</td>
              <td className="num">{money(w.totalBudgetCost)}</td>{data.costVisible && <td className="num">{money(w.totalLabourCost)}</td>}
              <td>{can && <Button variant="ghost" onClick={() => edit(w)}>Edit</Button>}</td></tr>
          ))}</tbody>
        </table></div>}
        {data.costVisible && data.uncostedHours > 0 && <p className="small"><Badge tone="warn">{data.uncostedHours} h uncosted</Badge> These employees have no costing rate on the work date.</p>}
        <p className="small muted">{data.method}</p>
      </div>
      <Modal title={form?.id ? "Edit WBS element" : "Add WBS element"} open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>Cancel</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>Save</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Code" required><input value={form.code} maxLength={30} onChange={(e) => setForm({ ...form, code: e.target.value })} /></Field>
          <Field label="Name" required><input value={form.name} maxLength={200} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
          <Field label="Under"><select aria-label="Under" value={form.parentId} onChange={(e) => setForm({ ...form, parentId: e.target.value })}>
            <option value="">Top level</option>{data.elements.filter((w) => w.id !== form.id).map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}</select></Field>
          <Field label="Budget hours"><input inputMode="decimal" value={form.hours} onChange={(e) => setForm({ ...form, hours: e.target.value })} /></Field>
          <Field label="Budget cost"><input inputMode="decimal" value={form.cost} onChange={(e) => setForm({ ...form, cost: e.target.value })} /></Field>
          {form.id && <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> Active</label>}
        </div>}
      </Modal>
    </>
  );
}
