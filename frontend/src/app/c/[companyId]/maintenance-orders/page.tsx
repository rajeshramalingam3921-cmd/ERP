"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import { MWO_STATUS, PRIORITY_TONE, type Equipment, type MaintenancePriority, type MaintenanceStatus, type MaintenanceWorkOrder } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Pagination } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Form = { equipmentId: string; type: "Breakdown" | "Corrective"; priority: MaintenancePriority; description: string; plannedDate: string; breakdownAt: string; assignedTo: string; key: string };
const localNow = () => { const d = new Date(); d.setMinutes(d.getMinutes() - d.getTimezoneOffset()); return d.toISOString().slice(0, 16); };

export default function MaintenanceOrdersPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState<MaintenanceStatus | "">("");
  const [page, setPage] = useState(1);
  const { data, error, loading } = useApi<Paged<MaintenanceWorkOrder>>(`${c.base}/maintenance/work-orders${qs({ status: status || undefined, page, pageSize: 50 })}`);
  const eqs = useApi<Equipment[]>(`${c.base}/maintenance/equipment`);
  const [form, setForm] = useState<Form | null>(null);
  // The first one unless another is chosen: the list can arrive after the form opens, and what the form shows is what it saves.
  const equipmentId = form?.equipmentId || eqs.data?.find((e) => e.isActive)?.id || "";
  const act = useAction();
  const can = c.has("maintenance.manage");
  const set = (p: Partial<Form>) => form && setForm({ ...form, ...p });
  const create = () => act.run(async () => {
    if (!form) return;
    const wo = await api<MaintenanceWorkOrder>(`${c.base}/maintenance/work-orders`, { method: "POST", headers: { "Idempotency-Key": form.key }, body: {
      equipmentId, type: form.type, priority: form.priority, description: form.description, plannedDate: form.plannedDate,
      breakdownAt: form.type === "Breakdown" && form.breakdownAt ? new Date(form.breakdownAt).toISOString() : null, assignedTo: form.assignedTo || null } });
    router.push(`${c.path}/maintenance-orders/${wo.id}`);
  });
  return (
    <>
      <PageHeader title="Maintenance work orders" subtitle="Breakdown, corrective and preventive work. Preventive work orders are generated from maintenance plans."
        actions={can && <Button variant="primary" onClick={() => setForm({ equipmentId: "", type: "Breakdown", priority: "High",
          description: "", plannedDate: todayIso(), breakdownAt: localNow(), assignedTo: "", key: newIdempotencyKey() })}>{tl("Report breakdown / new work order")}</Button>} />
      <div className="filters">
        <Field label="Status"><select aria-label={tl("Status")} value={status} onChange={(e) => { setStatus(e.target.value as MaintenanceStatus | ""); setPage(1); }}>
          <option value="">{tl("All")}</option>{(Object.keys(MWO_STATUS) as MaintenanceStatus[]).map((s) => <option key={s} value={s}>{tl(MWO_STATUS[s].label)}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.items.length ? <Empty title="No work orders." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Number")}</th><th>{tl("Equipment")}</th><th>{tl("Type")}</th><th>{tl("Priority")}</th><th>{tl("Description")}</th><th>{tl("Planned")}</th><th>{tl("Assigned")}</th><th>{tl("Status")}</th></tr></thead>
            <tbody>{data.items.map((w) => (
              <tr key={w.id}><td><Link href={`${c.path}/maintenance-orders/${w.id}`} className="mono">{w.number ?? "—"}</Link></td>
                <td>{w.equipmentCode} · {w.equipmentName}</td><td>{tl(w.type)}</td><td><Badge tone={PRIORITY_TONE[w.priority]}>{w.priority}</Badge></td>
                <td>{w.description}</td><td>{date(w.plannedDate)}{w.overdue && <> <Badge tone="bad">{tl("Overdue")}</Badge></>}</td><td>{w.assignedTo ?? ""}</td>
                <td><Badge tone={MWO_STATUS[w.status].tone}>{MWO_STATUS[w.status].label}</Badge></td></tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
      <Modal title="New maintenance work order" open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} disabled={!equipmentId} onClick={() => void create()}>{tl("Create")}</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Equipment" required><select aria-label={tl("Equipment")} value={equipmentId} onChange={(e) => set({ equipmentId: e.target.value })}>
            {(eqs.data ?? []).filter((e) => e.isActive).map((e) => <option key={e.id} value={e.id}>{e.code} · {e.name}</option>)}</select></Field>
          <div className="form-grid">
            <Field label="Type"><select aria-label={tl("Type")} value={form.type} onChange={(e) => set({ type: e.target.value as Form["type"] })}>
              <option value="Breakdown">{tl("Breakdown")}</option><option value="Corrective">{tl("Corrective")}</option></select></Field>
            <Field label="Priority"><select aria-label={tl("Priority")} value={form.priority} onChange={(e) => set({ priority: e.target.value as MaintenancePriority })}>
              <option value="Low">{tl("Low")}</option><option value="Normal">{tl("Normal")}</option><option value="High">{tl("High")}</option><option value="Urgent">{tl("Urgent")}</option></select></Field>
            <Field label="Planned date"><input type="date" value={form.plannedDate} onChange={(e) => set({ plannedDate: e.target.value })} /></Field>
            {form.type === "Breakdown" && <Field label="Stopped at" required><input type="datetime-local" value={form.breakdownAt} onChange={(e) => set({ breakdownAt: e.target.value })} /></Field>}
          </div>
          <Field label="Problem / work" required><textarea rows={3} value={form.description} maxLength={1000} onChange={(e) => set({ description: e.target.value })} /></Field>
          <Field label="Assigned to"><input value={form.assignedTo} maxLength={100} onChange={(e) => set({ assignedTo: e.target.value })} /></Field>
        </div>}
      </Modal>
    </>
  );
}
