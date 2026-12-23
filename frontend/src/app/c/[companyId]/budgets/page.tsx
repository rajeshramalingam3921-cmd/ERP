"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { BudgetSummary, BudgetView } from "@/lib/types";
import { useYears, YearSelect } from "@/components/budgets";
import { Alert, Button, Empty, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function BudgetsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { years, current } = useYears();
  const [fy, setFy] = useState("");
  useEffect(() => { if (!fy && current) setFy(current.id); }, [fy, current]);
  const { data, error, loading } = useApi<BudgetSummary[]>(fy ? `${c.base}/budgets${qs({ financialYearId: fy })}` : null);
  const [open, setOpen] = useState(false);
  const [form, setForm] = useState({ name: "", scope: "" });
  const act = useAction();
  const create = () => void act.run(async () => {
    const v = await api<BudgetView>(`${c.base}/budgets`, { method: "POST", body: { financialYearId: fy, branchId: form.scope || null, name: form.name, lines: [] } });
    router.push(`${c.path}/budgets/${v.summary.id}`);
  });
  const scopes = [...(c.membership.allBranches ? [{ id: "", label: tl("Whole company") }] : []), ...c.branches.map((b) => ({ id: b.id, label: `${b.code} · ${b.name}` }))];
  return (
    <>
      <PageHeader title="Budgets" subtitle="Monthly amounts for income and expense ledgers, for the whole company or one branch. Approved by a second person; changes are new revisions."
        actions={c.has("budget.manage") && fy ? <Button variant="primary" onClick={() => { setForm({ name: "", scope: scopes[0]?.id ?? "" }); setOpen(true); }}>{tl("New budget")}</Button> : undefined} />
      <div className="filters"><YearSelect value={fy} onChange={setFy} years={years} /></div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.length === 0 ? <Empty title="No budgets for this year." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Scope")}</th><th>{tl("Name")}</th><th className="num">{tl("Revision")}</th><th>{tl("Status")}</th><th className="num">{tl("Income")}</th><th className="num">{tl("Expenses")}</th><th className="num">{tl("Net")}</th></tr></thead>
            <tbody>{data.map((b) => (
              <tr key={b.id}><td>{b.branchName ?? tl("Whole company")}</td><td><Link href={`${c.path}/budgets/${b.id}`}>{b.name}</Link></td><td className="num">{b.revision}</td>
                <td><StatusBadge status={b.status} /></td><td className="num">{money(b.income)}</td><td className="num">{money(b.expenses)}</td><td className="num">{money(b.net)}</td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      <Modal title="New budget" open={open} onClose={() => setOpen(false)}
        footer={<><Button onClick={() => setOpen(false)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={create}>{tl("Create budget")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Budget name"><input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} maxLength={100} /></Field>
          <Field label="Scope"><select value={form.scope} onChange={(e) => setForm({ ...form, scope: e.target.value })}>
            {scopes.map((s) => <option key={s.id} value={s.id}>{s.label}</option>)}</select></Field>
        </div>
      </Modal>
    </>
  );
}
