"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction, useApi } from "@/lib/hooks";
import type { Carrier, TransportMode } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

const MODES: TransportMode[] = ["Road", "Rail", "Air", "Sea", "Courier"];
type Form = { id: string | null; code: string; name: string; mode: TransportMode; gstin: string; phone: string; isActive: boolean };

export default function CarriersPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<Carrier[]>(`${c.base}/transport/carriers`);
  const [form, setForm] = useState<Form | null>(null);
  const act = useAction();
  const can = c.has("sales.deliver");
  const save = () => act.run(async () => {
    if (!form) return;
    await api(`${c.base}/transport/carriers${form.id ? `/${form.id}` : ""}`, { method: form.id ? "PUT" : "POST",
      body: { code: form.code, name: form.name, mode: form.mode, gstin: form.gstin || null, phone: form.phone || null, isActive: form.isActive } });
    setForm(null); await reload();
  }, tl("Carrier saved."));
  const set = (p: Partial<Form>) => form && setForm({ ...form, ...p });
  return (
    <>
      <PageHeader title="Carriers" subtitle="Transporters and couriers that carry your shipments."
        actions={can && <Button variant="primary" onClick={() => setForm({ id: null, code: "", name: "", mode: "Road", gstin: "", phone: "", isActive: true })}>{tl("New carrier")}</Button>} />
      <Alert>{error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.length ? <Empty title="No carriers yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Mode")}</th><th>{tl("GSTIN / transporter id")}</th><th>{tl("Phone")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>{data.map((x) => (
            <tr key={x.id}><td className="mono">{x.code}</td><td>{x.name}</td><td>{tl(x.mode)}</td><td className="mono">{x.gstin ?? ""}</td><td>{x.phone ?? ""}</td>
              <td>{x.isActive ? <Badge tone="good">{tl("Active")}</Badge> : <Badge>{tl("Inactive")}</Badge>}</td>
              <td>{can && <Button variant="ghost" onClick={() => setForm({ id: x.id, code: x.code, name: x.name, mode: x.mode, gstin: x.gstin ?? "", phone: x.phone ?? "", isActive: x.isActive })}>{tl("Edit")}</Button>}</td></tr>
          ))}</tbody>
        </table></div>}
      </div>
      <Modal title={form?.id ? tl("Edit carrier") : tl("New carrier")} open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <div className="form-grid">
            <Field label="Code" required><input value={form.code} maxLength={20} onChange={(e) => set({ code: e.target.value })} /></Field>
            <Field label="Name" required><input value={form.name} maxLength={200} onChange={(e) => set({ name: e.target.value })} /></Field>
            <Field label="Mode"><select aria-label={tl("Mode")} value={form.mode} onChange={(e) => set({ mode: e.target.value as TransportMode })}>{MODES.map((m) => <option key={m} value={m}>{tl(m)}</option>)}</select></Field>
            <Field label="GSTIN" hint="Optional; used as the transporter id"><input value={form.gstin} maxLength={15} onChange={(e) => set({ gstin: e.target.value.toUpperCase() })} /></Field>
            <Field label="Phone"><input value={form.phone} maxLength={30} onChange={(e) => set({ phone: e.target.value })} /></Field>
          </div>
          <label className="row gap-sm"><input type="checkbox" checked={form.isActive} onChange={(e) => set({ isActive: e.target.checked })} />{" "}{tl("Active")}</label>
        </div>}
      </Modal>
    </>
  );
}
