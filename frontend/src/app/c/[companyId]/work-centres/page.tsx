"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { WorkCentre } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Form = { id: string | null; code: string; name: string; branchId: string; rate: string; capacity: string; notes: string; isActive: boolean };

export default function WorkCentresPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<WorkCentre[]>(`${c.base}/manufacturing/work-centres`);
  const [form, setForm] = useState<Form | null>(null);
  const act = useAction();
  const can = c.has("shopfloor.manage");
  const save = () => act.run(async () => {
    if (!form) return;
    const body = { code: form.code, name: form.name, branchId: form.branchId || null, costRatePerHour: Number(form.rate) || 0,
      capacityHoursPerDay: Number(form.capacity) || 0, notes: form.notes || null, isActive: form.isActive };
    await api(`${c.base}/manufacturing/work-centres${form.id ? `/${form.id}` : ""}`, { method: form.id ? "PUT" : "POST", body });
    setForm(null); await reload();
  }, tl("Work centre saved."));
  return (
    <>
      <PageHeader title="Work centres" subtitle="Machines, lines and benches where routing operations run, with their hourly cost and daily capacity."
        actions={can && <Button variant="primary" onClick={() => setForm({ id: null, code: "", name: "", branchId: "", rate: "0", capacity: "8", notes: "", isActive: true })}>{tl("New work centre")}</Button>} />
      <Alert>{error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.length ? <Empty title="No work centres yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Branch")}</th><th className="num">{tl("Cost / hour")}</th><th className="num">{tl("Capacity h / day")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>{data.map((w) => (
            <tr key={w.id}><td className="mono">{w.code}</td><td>{w.name}</td><td>{c.branches.find((b) => b.id === w.branchId)?.code ?? tl("All")}</td>
              <td className="num">{money(w.costRatePerHour)}</td><td className="num">{qtyFmt(w.capacityHoursPerDay)}</td>
              <td><Badge tone={w.isActive ? "good" : "neutral"}>{w.isActive ? tl("Active") : tl("Inactive")}</Badge></td>
              <td>{can && <Button variant="ghost" onClick={() => setForm({ id: w.id, code: w.code, name: w.name, branchId: w.branchId ?? "", rate: String(w.costRatePerHour),
                capacity: String(w.capacityHoursPerDay), notes: w.notes ?? "", isActive: w.isActive })}>{tl("Edit")}</Button>}</td></tr>
          ))}</tbody>
        </table></div>}
      </div>
      <Modal title={form?.id ? tl("Edit work centre") : tl("New work centre")} open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button></>}>
        {form && <div className="stack">
          <Alert>{act.error}</Alert>
          <Field label="Code" required><input value={form.code} maxLength={20} onChange={(e) => setForm({ ...form, code: e.target.value })} /></Field>
          <Field label="Name" required><input value={form.name} maxLength={200} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
          <Field label="Branch"><select aria-label={tl("Branch")} value={form.branchId} onChange={(e) => setForm({ ...form, branchId: e.target.value })}>
            <option value="">{tl("All branches")}</option>{c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</select></Field>
          <Field label="Cost per hour (₹)" hint="Machine and labour; used to value confirmed time in reports, not posted"><input inputMode="decimal" value={form.rate} onChange={(e) => setForm({ ...form, rate: e.target.value })} /></Field>
          <Field label="Capacity (hours per day)"><input inputMode="decimal" value={form.capacity} onChange={(e) => setForm({ ...form, capacity: e.target.value })} /></Field>
          <Field label="Notes"><input value={form.notes} maxLength={1000} onChange={(e) => setForm({ ...form, notes: e.target.value })} /></Field>
          <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} />{" "}{tl("Active")}</label>
        </div>}
      </Modal>
    </>
  );
}
