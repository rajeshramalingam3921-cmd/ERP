"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction, useApi } from "@/lib/hooks";
import type { ProfitCentre } from "@/lib/enterpriseP3Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Edit = { id: string | null; code: string; name: string; responsiblePerson: string; description: string; isActive: boolean };

export default function ProfitCentresPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<ProfitCentre[]>(`${c.base}/profit-centres`);
  const [edit, setEdit] = useState<Edit | null>(null);
  const act = useAction();
  const can = c.has("accounts.manage");
  const save = () => edit && act.run(async () => {
    await api(edit.id ? `${c.base}/profit-centres/${edit.id}` : `${c.base}/profit-centres`, { method: edit.id ? "PUT" : "POST",
      body: { code: edit.code, name: edit.name, responsiblePerson: edit.responsiblePerson || null, description: edit.description || null, isActive: edit.isActive } });
    await reload(); setEdit(null);
  });
  return (
    <>
      <PageHeader title="Profit centres" subtitle="Responsibility areas whose profit is measured. Assign cost centres to a profit centre in Company setup › Cost centres."
        actions={<>
          {c.has("reports.view") && <Link className="btn" href={`${c.path}/reports/profit-centres`}>{tl("Profit centre P&L")}</Link>}
          {can && <Button variant="primary" onClick={() => { act.setError(null); setEdit({ id: null, code: "", name: "", responsiblePerson: "", description: "", isActive: true }); }}>{tl("New profit centre")}</Button>}
        </>} />
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.length ? <Empty title="No profit centres yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Responsible")}</th><th className="num">{tl("Cost centres")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>{data.map((p) => (
            <tr key={p.id}><td className="mono">{p.code}</td><td>{p.name}{p.description && <div className="small muted">{p.description}</div>}</td><td>{p.responsiblePerson ?? "—"}</td>
              <td className="num">{p.costCentreCount}</td><td>{p.isActive ? <Badge tone="good">{tl("Active")}</Badge> : <Badge tone="bad">{tl("Inactive")}</Badge>}</td>
              <td className="num">{can && <Button variant="ghost" onClick={() => { act.setError(null); setEdit({ id: p.id, code: p.code, name: p.name, responsiblePerson: p.responsiblePerson ?? "", description: p.description ?? "", isActive: p.isActive }); }}>{tl("Edit")}</Button>}</td></tr>
          ))}</tbody>
        </table></div>}
      </div>
      <Modal title={edit?.id ? tl("Edit profit centre") : tl("New profit centre")} open={!!edit} onClose={() => setEdit(null)}
        footer={<><Button onClick={() => setEdit(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} disabled={!edit?.code || !edit?.name} onClick={() => void save()}>{tl("Save")}</Button></>}>
        {edit && <><Alert>{act.error}</Alert><div className="form-grid">
          <Field label="Code"><input value={edit.code} maxLength={20} onChange={(e) => setEdit({ ...edit, code: e.target.value.toUpperCase() })} /></Field>
          <Field label="Name"><input value={edit.name} maxLength={200} onChange={(e) => setEdit({ ...edit, name: e.target.value })} /></Field>
          <Field label="Responsible person"><input value={edit.responsiblePerson} maxLength={200} onChange={(e) => setEdit({ ...edit, responsiblePerson: e.target.value })} /></Field>
          <Field label="Description" wide><textarea value={edit.description} maxLength={1000} onChange={(e) => setEdit({ ...edit, description: e.target.value })} /></Field>
          <label className="check"><input type="checkbox" checked={edit.isActive} onChange={(e) => setEdit({ ...edit, isActive: e.target.checked })} />{" "}{tl("Active")}</label>
        </div></>}
      </Modal>
    </>
  );
}
