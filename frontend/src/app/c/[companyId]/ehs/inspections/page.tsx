"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Checklist, SafetyInspection } from "@/lib/ehsTypes";
import { Alert, Button, Field, Loading, PageHeader, StatusBadge, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Tab = "inspections" | "checklists";

/** Safety inspections against reusable checklists; failed items raise EHS actions when the inspection is completed. */
export default function InspectionsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [tab, setTab] = useState<Tab>("inspections");
  const list = useApi<SafetyInspection[]>(`${c.base}/ehs/inspections`);
  const checklists = useApi<Checklist[]>(`${c.base}/ehs/checklists`);
  const canManage = c.has("ehs.manage");
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const [f, setF] = useState({ branchId: c.branches[0]?.id ?? "", checklistId: "", inspectionDate: todayIso(), area: "", inspector: "" });
  const [cl, setCl] = useState<{ id: string | null; code: string; name: string; isActive: boolean; items: string } | null>(null);

  const create = () => void act.run(async () => {
    const r = await api<SafetyInspection>(`${c.base}/ehs/inspections`, { method: "POST", headers: { "Idempotency-Key": key.current },
      body: { ...f, inspector: f.inspector || null, notes: null } });
    router.push(`${c.path}/ehs/inspections/${r.id}`);
  });
  const saveChecklist = () => cl && void act.run(async () => {
    const body = { code: cl.code, name: cl.name, isActive: cl.isActive, items: cl.items.split("\n").map((x) => x.trim()).filter(Boolean) };
    await api(`${c.base}/ehs/checklists${cl.id ? `/${cl.id}` : ""}`, { method: cl.id ? "PUT" : "POST", body });
    setCl(null);
    await checklists.reload();
  }, tl("Checklist saved."));
  const active = (checklists.data ?? []).filter((x) => x.isActive);

  return (
    <>
      <PageHeader title="Safety inspections" subtitle="Walk-through inspections against checklists" />
      <Tabs tabs={[{ id: "inspections", label: "Inspections" }, { id: "checklists", label: "Checklists" }]} value={tab} onChange={setTab} />
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {tab === "inspections" ? (
        <>
          {canManage && (
            <div className="card"><div className="card-body">
              {active.length === 0 ? <p className="muted">{tl("Create a checklist first (Checklists tab).")}</p> : (
                <>
                  <div className="form-grid">
                    <Field label="Branch"><select aria-label={tl("Branch")} value={f.branchId} onChange={(e) => setF({ ...f, branchId: e.target.value })}>
                      {c.branches.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>
                    <Field label="Checklist"><select aria-label={tl("Checklist")} value={f.checklistId} onChange={(e) => setF({ ...f, checklistId: e.target.value })}>
                      <option value="">{tl("Choose…")}</option>{active.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
                    <Field label="Date"><input type="date" aria-label={tl("Inspection date")} value={f.inspectionDate} onChange={(e) => setF({ ...f, inspectionDate: e.target.value })} /></Field>
                    <Field label="Area" required><input aria-label={tl("Area")} value={f.area} maxLength={200} onChange={(e) => setF({ ...f, area: e.target.value })} /></Field>
                    <Field label="Inspector"><input aria-label={tl("Inspector")} value={f.inspector} maxLength={100} onChange={(e) => setF({ ...f, inspector: e.target.value })} /></Field>
                  </div>
                  <Button variant="primary" busy={act.busy} disabled={!f.checklistId || !f.area.trim()} onClick={create}>{tl("Start inspection")}</Button>
                </>
              )}
            </div></div>
          )}
          <Alert>{list.error}</Alert>
          {list.loading && !list.data ? <Loading /> : (
            <div className="card"><div className="table-wrap"><table data-testid="inspections">
              <thead><tr><th>{tl("Number")}</th><th>{tl("Date")}</th><th>{tl("Area")}</th><th>{tl("Checklist")}</th><th className="num">{tl("Failed")}</th><th className="num">{tl("Score")}</th><th>{tl("Status")}</th></tr></thead>
              <tbody>{(list.data ?? []).length === 0 ? <tr><td colSpan={7} className="muted">{tl("No inspections yet.")}</td></tr> : (list.data ?? []).map((i) => (
                <tr key={i.id}>
                  <td><Link className="mono" href={`${c.path}/ehs/inspections/${i.id}`}>{i.number}</Link></td><td>{date(i.inspectionDate)}</td><td>{i.area}</td>
                  <td>{i.checklistName}</td><td className="num">{i.failed}</td><td className="num">{i.score === null ? "—" : `${i.score}%`}</td><td><StatusBadge status={i.status} /></td>
                </tr>))}</tbody>
            </table></div></div>
          )}
        </>
      ) : (
        <>
          {canManage && !cl && <Button variant="primary" onClick={() => setCl({ id: null, code: "", name: "", isActive: true, items: "" })}>{tl("New checklist")}</Button>}
          {cl && (
            <div className="card"><div className="card-body">
              <div className="form-grid">
                <Field label="Code" required><input aria-label={tl("Checklist code")} value={cl.code} maxLength={20} onChange={(e) => setCl({ ...cl, code: e.target.value })} /></Field>
                <Field label="Name" required><input aria-label={tl("Checklist name")} value={cl.name} maxLength={200} onChange={(e) => setCl({ ...cl, name: e.target.value })} /></Field>
                <Field label="Active"><label className="check"><input type="checkbox" checked={cl.isActive} onChange={(e) => setCl({ ...cl, isActive: e.target.checked })} />{" "}{tl("In use")}</label></Field>
                <Field label="Items to check" hint="One per line. Past inspections keep the items they were done with." wide>
                  <textarea aria-label={tl("Checklist items")} rows={6} value={cl.items} onChange={(e) => setCl({ ...cl, items: e.target.value })} /></Field>
              </div>
              <Button variant="primary" busy={act.busy} disabled={!cl.code.trim() || !cl.name.trim() || !cl.items.trim()} onClick={saveChecklist}>{tl("Save checklist")}</Button>
              <Button variant="ghost" onClick={() => setCl(null)}>{tl("Close")}</Button>
            </div></div>
          )}
          <div className="card"><div className="table-wrap"><table data-testid="checklists">
            <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th className="num">{tl("Items")}</th><th>{tl("Status")}</th><th></th></tr></thead>
            <tbody>{(checklists.data ?? []).length === 0 ? <tr><td colSpan={5} className="muted">{tl("No checklists yet.")}</td></tr> : (checklists.data ?? []).map((x) => (
              <tr key={x.id}><td className="mono">{x.code}</td><td>{x.name}</td><td className="num">{x.items.length}</td><td>{x.isActive ? tl("Active") : tl("Inactive")}</td>
                <td className="actions">{canManage && <Button variant="ghost" onClick={() => setCl({ id: x.id, code: x.code, name: x.name, isActive: x.isActive, items: x.items.join("\n") })}>{tl("Edit")}</Button>}</td></tr>))}</tbody>
          </table></div></div>
        </>
      )}
    </>
  );
}
