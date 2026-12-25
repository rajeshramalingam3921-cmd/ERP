"use client";
import Link from "@/components/Link";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Equipment, MaintenancePlan } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Form = { id: string | null; equipmentId: string; name: string; interval: string; tasks: string; lastDone: string; isActive: boolean };

export default function MaintenancePlansPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<MaintenancePlan[]>(`${c.base}/maintenance/plans`);
  const eqs = useApi<Equipment[]>(`${c.base}/maintenance/equipment`);
  const firstEquipment = eqs.data?.[0]?.id;
  const [form, setForm] = useState<Form | null>(null);
  // Equipment can arrive after the form opens; fill the empty choice then.
  useEffect(() => { if (firstEquipment) setForm((f) => (f && !f.id && !f.equipmentId ? { ...f, equipmentId: firstEquipment } : f)); }, [firstEquipment, form?.equipmentId]);
  const [ahead, setAhead] = useState("0");
  const act = useAction();
  const can = c.has("maintenance.manage");
  const save = () => act.run(async () => {
    if (!form) return;
    await api(`${c.base}/maintenance/plans${form.id ? `/${form.id}` : ""}`, { method: form.id ? "PUT" : "POST", body: {
      equipmentId: form.equipmentId, name: form.name, intervalDays: Number(form.interval), tasks: form.tasks || null, lastDoneDate: form.lastDone || null, isActive: form.isActive } });
    setForm(null); await reload();
  }, tl("Plan saved."));
  const generate = () => act.run(async () => {
    const r = await api<{ created: number }>(`${c.base}/maintenance/plans/generate?lookAheadDays=${Number(ahead) || 0}`, { method: "POST" });
    await reload();
    act.setNotice(r.created === 0 ? tl("No plan is due without an open work order.") : tl("{count} preventive work order(s) created.", { count: r.created }));
  });
  const set = (p: Partial<Form>) => form && setForm({ ...form, ...p });
  return (
    <>
      <PageHeader title="Maintenance plans" subtitle="Preventive maintenance at a fixed interval. The next due date moves when the plan's work order is completed."
        actions={can && <div className="row wrap gap-sm">
          <select aria-label={tl("Look ahead")} value={ahead} onChange={(e) => setAhead(e.target.value)}>
            <option value="0">{tl("Due today")}</option><option value="7">{tl("Due within 7 days")}</option><option value="30">{tl("Due within 30 days")}</option></select>
          <Button busy={act.busy} onClick={() => void generate()}>{tl("Generate work orders")}</Button>
          <Button variant="primary" onClick={() => setForm({ id: null, equipmentId: eqs.data?.[0]?.id ?? "", name: "", interval: "30", tasks: "", lastDone: "", isActive: true })}>{tl("New plan")}</Button>
        </div>} />
      <Alert>{error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.length ? <Empty title="No maintenance plans yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Equipment")}</th><th>{tl("Plan")}</th><th className="num">{tl("Every (days)")}</th><th>{tl("Last done")}</th><th>{tl("Next due")}</th><th>{tl("Work order")}</th><th /></tr></thead>
          <tbody>{data.map((p) => (
            <tr key={p.id}><td className="mono">{p.equipmentCode}</td><td>{p.name}{p.tasks && <div className="small muted">{p.tasks}</div>}</td><td className="num">{p.intervalDays}</td>
              <td>{p.lastDoneDate ? date(p.lastDoneDate) : <span className="muted">{tl("Never")}</span>}</td>
              <td>{date(p.nextDue)} {!p.isActive ? <Badge>{tl("Inactive")}</Badge> : p.due && <Badge tone="warn">{tl("Due")}</Badge>}</td>
              <td>{p.openWorkOrderId ? <Link href={`${c.path}/maintenance-orders/${p.openWorkOrderId}`}>{tl("Open work order")}</Link> : ""}</td>
              <td>{can && <Button variant="ghost" onClick={() => setForm({ id: p.id, equipmentId: p.equipmentId, name: p.name, interval: String(p.intervalDays), tasks: p.tasks ?? "",
                lastDone: p.lastDoneDate ?? "", isActive: p.isActive })}>{tl("Edit")}</Button>}</td></tr>
          ))}</tbody>
        </table></div>}
      </div>
      <Modal title={form?.id ? tl("Edit plan") : tl("New maintenance plan")} open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Equipment" required><select aria-label={tl("Equipment")} value={form.equipmentId} disabled={!!form.id} onChange={(e) => set({ equipmentId: e.target.value })}>
            <option value="" disabled>{eqs.loading ? tl("Loading equipment…") : tl("Choose equipment")}</option>
            {(eqs.data ?? []).map((e) => <option key={e.id} value={e.id}>{e.code} · {e.name}</option>)}</select></Field>
          <Field label="Name" required><input value={form.name} maxLength={200} onChange={(e) => set({ name: e.target.value })} /></Field>
          <Field label="Interval (days)" required><input inputMode="numeric" value={form.interval} onChange={(e) => set({ interval: e.target.value })} /></Field>
          <Field label="Tasks"><textarea rows={3} value={form.tasks} maxLength={2000} onChange={(e) => set({ tasks: e.target.value })} /></Field>
          <Field label="Last done" hint={form.id && form.lastDone ? tl("Moves forward when the plan's work orders are completed.") : tl("Leave blank if it was never done: the plan is due now.")}>
            <input type="date" value={form.lastDone} disabled={!!form.id && !!data?.find((p) => p.id === form.id)?.lastDoneDate} onChange={(e) => set({ lastDone: e.target.value })} /></Field>
          {form.id && <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => set({ isActive: e.target.checked })} />{" "}{tl("Active")}</label>}
        </div>}
      </Modal>
    </>
  );
}
