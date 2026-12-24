"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { CRITICALITY_TONE, type Criticality, type Equipment, type WorkCentre } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Form = { id: string | null; code: string; name: string; branchId: string; workCentreId: string; location: string; manufacturer: string; model: string;
  serialNo: string; installedOn: string; criticality: Criticality; notes: string; isActive: boolean };

export default function EquipmentPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<Equipment[]>(`${c.base}/maintenance/equipment`);
  const wcs = useApi<WorkCentre[]>(c.has("inventory.view") ? `${c.base}/manufacturing/work-centres` : null);
  const [form, setForm] = useState<Form | null>(null);
  const act = useAction();
  const can = c.has("maintenance.manage");
  const blank = (): Form => ({ id: null, code: "", name: "", branchId: c.branches[0]?.id ?? "", workCentreId: "", location: "", manufacturer: "", model: "", serialNo: "",
    installedOn: "", criticality: "Medium", notes: "", isActive: true });
  const save = () => act.run(async () => {
    if (!form) return;
    await api(`${c.base}/maintenance/equipment${form.id ? `/${form.id}` : ""}`, { method: form.id ? "PUT" : "POST", body: {
      code: form.code, name: form.name, branchId: form.branchId, workCentreId: form.workCentreId || null, location: form.location || null,
      manufacturer: form.manufacturer || null, model: form.model || null, serialNo: form.serialNo || null, installedOn: form.installedOn || null,
      criticality: form.criticality, notes: form.notes || null, isActive: form.isActive } });
    setForm(null); await reload();
  }, tl("Equipment saved."));
  const set = (p: Partial<Form>) => form && setForm({ ...form, ...p });
  return (
    <>
      <PageHeader title="Equipment" subtitle="Machines and installations that are maintained. Status comes from the work orders people record; no machine signals are connected."
        actions={can && <Button variant="primary" onClick={() => setForm(blank())}>{tl("New equipment")}</Button>} />
      <Alert>{error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.length ? <Empty title="No equipment yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Branch")}</th><th>{tl("Work centre")}</th><th>{tl("Location")}</th><th>{tl("Criticality")}</th><th>{tl("Status")}</th><th className="num">{tl("Open WOs")}</th><th className="num">{tl("Plans due")}</th><th /></tr></thead>
          <tbody>{data.map((e) => (
            <tr key={e.id}><td className="mono">{e.code}</td><td>{e.name}{e.model && <span className="muted small"> · {e.manufacturer} {e.model}</span>}</td>
              <td>{c.branches.find((b) => b.id === e.branchId)?.code ?? ""}</td><td>{e.workCentreCode ?? ""}</td><td>{e.location ?? ""}</td>
              <td><Badge tone={CRITICALITY_TONE[e.criticality]}>{e.criticality}</Badge></td>
              <td>{!e.isActive ? <Badge>{tl("Inactive")}</Badge> : e.down ? <Badge tone="bad">{tl("Breakdown open")}</Badge> : <Badge tone="good">{tl("Running")}</Badge>}</td>
              <td className="num">{e.openWorkOrders}</td><td className="num">{e.plansDue > 0 ? <Badge tone="warn">{e.plansDue}</Badge> : 0}</td>
              <td>{can && <Button variant="ghost" onClick={() => setForm({ id: e.id, code: e.code, name: e.name, branchId: e.branchId, workCentreId: e.workCentreId ?? "",
                location: e.location ?? "", manufacturer: e.manufacturer ?? "", model: e.model ?? "", serialNo: e.serialNo ?? "", installedOn: e.installedOn ?? "",
                criticality: e.criticality, notes: e.notes ?? "", isActive: e.isActive })}>{tl("Edit")}</Button>}</td></tr>
          ))}</tbody>
        </table></div>}
      </div>
      <Modal title={form?.id ? tl("Edit equipment") : tl("New equipment")} open={form !== null} onClose={() => setForm(null)} size="lg"
        footer={<><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <div className="form-grid">
            <Field label="Code" required><input value={form.code} maxLength={20} onChange={(e) => set({ code: e.target.value })} /></Field>
            <Field label="Name" required><input value={form.name} maxLength={200} onChange={(e) => set({ name: e.target.value })} /></Field>
            <Field label="Branch" required><select aria-label={tl("Branch")} value={form.branchId} onChange={(e) => set({ branchId: e.target.value })}>
              {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</select></Field>
            <Field label="Work centre"><select aria-label={tl("Work centre")} value={form.workCentreId} onChange={(e) => set({ workCentreId: e.target.value })}>
              <option value="">{tl("None")}</option>{(wcs.data ?? []).map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}</select></Field>
            <Field label="Criticality"><select aria-label={tl("Criticality")} value={form.criticality} onChange={(e) => set({ criticality: e.target.value as Criticality })}>
              <option value="Low">{tl("Low")}</option><option value="Medium">{tl("Medium")}</option><option value="High">{tl("High")}</option></select></Field>
            <Field label="Location"><input value={form.location} maxLength={100} onChange={(e) => set({ location: e.target.value })} /></Field>
            <Field label="Manufacturer"><input value={form.manufacturer} maxLength={100} onChange={(e) => set({ manufacturer: e.target.value })} /></Field>
            <Field label="Model"><input value={form.model} maxLength={100} onChange={(e) => set({ model: e.target.value })} /></Field>
            <Field label="Serial number"><input value={form.serialNo} maxLength={100} onChange={(e) => set({ serialNo: e.target.value })} /></Field>
            <Field label="Installed on"><input type="date" value={form.installedOn} onChange={(e) => set({ installedOn: e.target.value })} /></Field>
          </div>
          <Field label="Notes"><input value={form.notes} maxLength={1000} onChange={(e) => set({ notes: e.target.value })} /></Field>
          {form.id && <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => set({ isActive: e.target.checked })} />{" "}{tl("Active")}</label>}
          {form.installedOn && <p className="small muted">{tl("Installed {installedOn}", { installedOn: date(form.installedOn) })}</p>}
        </div>}
      </Modal>
    </>
  );
}
