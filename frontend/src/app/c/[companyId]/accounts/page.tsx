"use client";
import Link from "@/components/Link";
import { useMemo, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction } from "@/lib/hooks";
import { ACCOUNT_SUBTYPE_LABEL, ACCOUNT_TYPES, type Account, type AccountType } from "@/lib/types";
import { Alert, Badge, Button, Field, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Form = { code: string; name: string; type: AccountType; subtype: string; parentId: string; isGroup: boolean; description: string; isActive: boolean; cashFlowCategory: string };

export default function AccountsPage() {
  const tl = useT();
  const c = useCompany();
  const [q, setQ] = useState("");
  const [showInactive, setShowInactive] = useState(false);
  const [edit, setEdit] = useState<{ id: string | null; form: Form } | null>(null);
  const act = useAction();
  const canEdit = c.has("accounts.manage");

  // Depth-first ordering so children render under their group.
  const ordered = useMemo(() => {
    const byParent = new Map<string | null, Account[]>();
    for (const a of c.accounts) byParent.set(a.parentId, [...(byParent.get(a.parentId) ?? []), a]);
    const out: { a: Account; depth: number }[] = [];
    const walk = (pid: string | null, depth: number) => (byParent.get(pid) ?? []).sort((x, y) => x.code.localeCompare(y.code)).forEach((a) => { out.push({ a, depth }); walk(a.id, depth + 1); });
    walk(null, 0);
    return out;
  }, [c.accounts]);

  const term = q.trim().toLowerCase();
  const visible = ordered.filter(({ a }) => (showInactive || a.isActive) && (!term || a.code.toLowerCase().includes(term) || a.name.toLowerCase().includes(term)));

  const open = (a?: Account, parent?: Account) => {
    act.setError(null);
    setEdit({ id: a?.id ?? null, form: a
      ? { code: a.code, name: a.name, type: a.type, subtype: a.subtype, parentId: a.parentId ?? "", isGroup: a.isGroup, description: a.description ?? "", isActive: a.isActive, cashFlowCategory: a.cashFlowCategory ?? "" }
      : { code: "", name: "", type: parent?.type ?? "Asset", subtype: "None", parentId: parent?.id ?? "", isGroup: false, description: "", isActive: true, cashFlowCategory: "" } });
  };
  const save = () => edit && act.run(async () => {
    const f = edit.form;
    const bs = f.type !== "Income" && f.type !== "Expense" && !f.isGroup && f.subtype !== "Cash" && f.subtype !== "Bank";
    const body = { ...f, parentId: f.parentId || null, description: f.description || null, cashFlowCategory: bs && f.cashFlowCategory ? f.cashFlowCategory : null };
    await api(edit.id ? `${c.base}/accounts/${edit.id}` : `${c.base}/accounts`, { method: edit.id ? "PUT" : "POST", body });
    await c.reloadMasters();
    setEdit(null);
  });
  const set = (patch: Partial<Form>) => edit && setEdit({ ...edit, form: { ...edit.form, ...patch } });
  const groups = c.accounts.filter((a) => a.isGroup && a.id !== edit?.id && (!edit || a.type === edit.form.type));

  return (
    <>
      <PageHeader title="Chart of accounts" subtitle="Groups organise the tree; postings go to ledger accounts."
        actions={canEdit && <Button variant="primary" onClick={() => open()}>{tl("New account")}</Button>} />
      <div className="filters">
        <Field label="Search"><input type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder={tl("Code or name")} /></Field>
        <label className="check" style={{ paddingBottom: 8 }}><input type="checkbox" checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} />{" "}{tl("Show inactive")}</label>
      </div>
      <div className="card"><div className="table-wrap"><table>
        <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Type")}</th><th>{tl("Function")}</th><th /></tr></thead>
        <tbody>
          {visible.map(({ a, depth }) => (
            <tr key={a.id} className={a.isGroup ? "group-row" : ""}>
              <td className="mono">{a.code}</td>
              <td className={term ? "" : `indent-${Math.min(depth, 3)}`}>
                {a.isGroup ? a.name : <Link href={`${c.path}/reports/ledger?account=${a.id}`}>{a.name}</Link>}
                {!a.isActive && <> <Badge tone="bad">{tl("Inactive")}</Badge></>}
              </td>
              <td>{tl(a.type)}</td>
              <td className="muted">{a.isGroup ? tl("Group") : a.subtype === "None" ? "" : tl(ACCOUNT_SUBTYPE_LABEL[a.subtype] ?? a.subtype)}</td>
              <td className="num no-print">
                {canEdit && <>
                  {a.isGroup && <Button variant="ghost" onClick={() => open(undefined, a)}>{tl("+ Child")}</Button>}
                  <Button variant="ghost" onClick={() => open(a)}>{tl("Edit")}</Button>
                </>}
              </td>
            </tr>
          ))}
        </tbody>
      </table></div></div>

      <Modal title={edit?.id ? tl("Edit account") : tl("New account")} open={!!edit} onClose={() => setEdit(null)}
        footer={<><Button onClick={() => setEdit(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()} disabled={!edit?.form.code || !edit?.form.name}>{tl("Save")}</Button></>}>
        {edit && <>
          <Alert>{act.error}</Alert>
          <div className="form-grid">
            <Field label="Code"><input value={edit.form.code} onChange={(e) => set({ code: e.target.value })} maxLength={20} /></Field>
            <Field label="Name"><input value={edit.form.name} onChange={(e) => set({ name: e.target.value })} maxLength={200} /></Field>
            <Field label="Type" hint="Cannot change once entries exist">
              <select value={edit.form.type} onChange={(e) => set({ type: e.target.value as AccountType, parentId: "" })}>{ACCOUNT_TYPES.map((t) => <option key={t} value={t}>{tl(t)}</option>)}</select>
            </Field>
            <Field label="Parent group">
              <select value={edit.form.parentId} onChange={(e) => set({ parentId: e.target.value })}>
                <option value="">{tl("(top level)")}</option>{groups.map((g) => <option key={g.id} value={g.id}>{g.code} · {g.name}</option>)}
              </select>
            </Field>
            <Field label="Function" hint="Used by reports such as cash and receivables">
              <select value={edit.form.subtype} onChange={(e) => set({ subtype: e.target.value })}>{Object.entries(ACCOUNT_SUBTYPE_LABEL).map(([k, v]) => <option key={k} value={k}>{tl(v)}</option>)}</select>
            </Field>
            {edit.form.type !== "Income" && edit.form.type !== "Expense" && !edit.form.isGroup && edit.form.subtype !== "Cash" && edit.form.subtype !== "Bank" && (
              <Field label="Cash flow section" hint="Default: equity is financing, fixed-asset ledgers investing, others operating">
                <select value={edit.form.cashFlowCategory} onChange={(e) => set({ cashFlowCategory: e.target.value })}>
                  <option value="">{tl("Default rule")}</option><option value="Operating">{tl("Operating")}</option><option value="Investing">{tl("Investing")}</option><option value="Financing">{tl("Financing")}</option>
                </select>
              </Field>
            )}
            <Field label="Description" wide><input value={edit.form.description} onChange={(e) => set({ description: e.target.value })} maxLength={500} /></Field>
            <label className="check"><input type="checkbox" checked={edit.form.isGroup} onChange={(e) => set({ isGroup: e.target.checked })} />{" "}{tl("Group (no postings)")}</label>
            <label className="check"><input type="checkbox" checked={edit.form.isActive} onChange={(e) => set({ isActive: e.target.checked })} />{" "}{tl("Active")}</label>
          </div>
        </>}
      </Modal>
    </>
  );
}
