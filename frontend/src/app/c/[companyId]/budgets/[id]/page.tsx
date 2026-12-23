"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useEffect, useMemo, useState } from "react";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { dateTime, money, parseAmount } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { BudgetView } from "@/lib/types";
import { shortMonth } from "@/components/budgets";
import { ReasonModal } from "@/components/purchasing";
import { Alert, Button, Empty, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Row = { accountId: string; values: string[] };

/** Splits an annual amount into equal monthly amounts; the rounding difference goes to the last month. */
function spread(total: number, n: number): string[] {
  const paise = Math.round(total * 100);
  const each = Math.floor(paise / n);
  return Array.from({ length: n }, (_, i) => ((i === n - 1 ? paise - each * (n - 1) : each) / 100).toFixed(2));
}

export default function BudgetPage() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const router = useRouter();
  const { data, error, loading, setData } = useApi<BudgetView>(`${c.base}/budgets/${id}`);
  const [rows, setRows] = useState<Row[]>([]);
  const [name, setName] = useState("");
  const [notes, setNotes] = useState("");
  const [dirty, setDirty] = useState(false);
  const [add, setAdd] = useState("");
  const [annual, setAnnual] = useState<Record<string, string>>({});
  const [returning, setReturning] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();

  useEffect(() => {
    if (!data) return;
    setRows(data.rows.map((r) => ({ accountId: r.accountId, values: r.months.map((m) => (m ? m.toFixed(2) : "")) })));
    setName(data.summary.name); setNotes(data.notes ?? ""); setDirty(false);
  }, [data]);

  const ledgers = useMemo(() => c.accounts.filter((a) => !a.isGroup && (a.type === "Income" || a.type === "Expense")), [c.accounts]);
  const acc = (aid: string) => ledgers.find((a) => a.id === aid) ?? c.accounts.find((a) => a.id === aid);
  if (loading && !data) return <Loading />;
  if (!data) return <Alert>{error}</Alert>;

  const s = data.summary;
  const editable = s.status === "Draft" && c.has("budget.manage");
  const isMaker = s.createdBy === me?.user.id || s.submittedBy === me?.user.id;
  const canDecide = s.status === "PendingApproval" && c.has("budget.approve") && !isMaker;
  const months = data.months;
  const num = (v: string) => parseAmount(v) ?? NaN;
  const rowTotal = (r: Row) => r.values.reduce((t, v) => t + (num(v) || 0), 0);
  const invalid = rows.some((r) => r.values.some((v) => parseAmount(v) === null));
  const typeTotal = (t: string, i?: number) => rows.filter((r) => acc(r.accountId)?.type === t)
    .reduce((sum, r) => sum + (i === undefined ? rowTotal(r) : num(r.values[i]) || 0), 0);
  const change = (f: () => void) => { f(); setDirty(true); setNotice(null); };
  const setCell = (ri: number, mi: number, v: string) => change(() => setRows(rows.map((r, i) => i === ri ? { ...r, values: r.values.map((x, j) => (j === mi ? v : x)) } : r)));

  const after = (v: BudgetView, msg: string) => { setData(v); setNotice(msg); };
  const doSave = async () => {
    const lines = rows.flatMap((r) => r.values.map((v, i) => ({ accountId: r.accountId, month: months[i], amount: parseAmount(v) ?? 0 })).filter((l) => l.amount > 0));
    after(await api<BudgetView>(`${c.base}/budgets/${id}`, { method: "PUT", body: { name, notes: notes || null, lines } }), tl("Budget saved."));
  };
  const save = () => act.run(doSave);
  const action = (path: string, msg: string, body?: unknown) => void act.run(async () => {
    if (path === "submit" && dirty) await doSave();
    const v = await api<BudgetView>(`${c.base}/budgets/${id}/${path}`, { method: "POST", body: body ?? {} });
    if (path === "revise") { router.push(`${c.path}/budgets/${v.summary.id}`); return; }
    after(v, msg);
  });
  const sorted = [...rows.keys()].sort((a, b) => {
    const x = acc(rows[a].accountId), y = acc(rows[b].accountId);
    return (x?.type === "Income" ? 0 : 1) - (y?.type === "Income" ? 0 : 1) || (x?.code ?? "").localeCompare(y?.code ?? "");
  });

  return (
    <>
      <PageHeader title={`${s.name} · ${s.financialYear}`} subtitle={<>{s.branchName ?? tl("Whole company")}{" "}{tl("· revision")}{" "}{s.revision} · <StatusBadge status={s.status} /></>}
        actions={<div className="row gap-sm">
          {editable && <Button busy={act.busy} disabled={!dirty || invalid} onClick={() => void save()}>{tl("Save")}</Button>}
          {editable && <Button variant="primary" busy={act.busy} disabled={invalid || rows.length === 0} onClick={() => action("submit", tl("Submitted for approval."))}>{tl("Submit for approval")}</Button>}
          {canDecide && <Button variant="primary" busy={act.busy} onClick={() => action("approve", tl("Budget approved."))}>{tl("Approve")}</Button>}
          {canDecide && <Button onClick={() => setReturning(true)}>{tl("Return")}</Button>}
          {s.status === "Approved" && c.has("budget.manage") && <Button busy={act.busy} onClick={() => action("revise", "")}>{tl("Revise")}</Button>}
          {editable && <Button variant="ghost" busy={act.busy} onClick={() => void act.run(async () => {
            await api(`${c.base}/budgets/${id}`, { method: "DELETE" }); router.push(`${c.path}/budgets`);
          })}>{tl("Discard draft")}</Button>}
        </div>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {s.rejectionReason && s.status === "Draft" && <Alert kind="warning">{tl("Returned:")}{" "}{s.rejectionReason}</Alert>}
      {s.status === "PendingApproval" && isMaker && <Alert kind="info">{tl("Another user with budget approval rights approves this budget.")}</Alert>}
      {s.status === "Superseded" && <Alert kind="info">{tl("Replaced by a later approved revision.")}</Alert>}
      {s.supersedesId && <p className="small muted">{tl("Revises")}{" "}<Link href={`${c.path}/budgets/${s.supersedesId}`}>{tl("revision")}{" "}{s.revision - 1}</Link>.</p>}

      {editable && (
        <div className="filters">
          <Field label="Budget name"><input value={name} maxLength={100} onChange={(e) => change(() => setName(e.target.value))} /></Field>
          <Field label="Notes"><input value={notes} maxLength={1000} onChange={(e) => change(() => setNotes(e.target.value))} style={{ minWidth: 320 }} /></Field>
        </div>
      )}
      {invalid && <Alert>{tl("Amounts must be positive numbers with at most two decimals.")}</Alert>}

      <div className="card">
        <div className="card-head"><h2>{tl("Monthly amounts")}</h2><span className="muted small">{tl("Income and expenses both as positive expected amounts")}</span></div>
        {rows.length === 0 && !editable ? <Empty title="No amounts." /> : (
          <div className="table-wrap"><table className="budget-grid">
            <thead><tr><th>{tl("Ledger")}</th>{months.map((m) => <th key={m} className="num">{shortMonth(m)}</th>)}<th className="num">{tl("Year")}</th>{editable && <th>{tl("Spread a yearly amount")}</th>}</tr></thead>
            <tbody>
              {sorted.map((ri) => {
                const r = rows[ri]; const a = acc(r.accountId);
                return (
                  <tr key={r.accountId}>
                    <td>{a?.code} · {a?.name}<div className="muted small">{a && tl(a.type)}</div></td>
                    {r.values.map((v, mi) => (
                      <td key={mi} className="num">{editable
                        ? <input aria-label={`${a?.code} ${shortMonth(months[mi])}`} value={v} inputMode="decimal" style={{ width: 92, textAlign: "right" }}
                            onChange={(e) => setCell(ri, mi, e.target.value)} aria-invalid={parseAmount(v) === null} />
                        : v ? money(num(v)) : ""}</td>
                    ))}
                    <td className="num"><strong>{money(rowTotal(r))}</strong></td>
                    {editable && <td><div className="row gap-sm">
                      <input aria-label={tl("{code} yearly amount", { code: a?.code })} value={annual[r.accountId] ?? ""} inputMode="decimal" style={{ width: 110 }}
                        onChange={(e) => setAnnual({ ...annual, [r.accountId]: e.target.value })} />
                      <Button variant="ghost" onClick={() => {
                        const t = parseAmount(annual[r.accountId] ?? "");
                        if (t !== null) change(() => setRows(rows.map((x, i) => (i === ri ? { ...x, values: spread(t, months.length) } : x))));
                      }}>{tl("Spread")}</Button>
                      <Button variant="ghost" onClick={() => change(() => setRows(rows.filter((_, i) => i !== ri)))}>{tl("Remove")}</Button>
                    </div></td>}
                  </tr>
                );
              })}
            </tbody>
            <tfoot>
              {(["Income", "Expense"] as const).map((t) => (
                <tr key={t}><td>{tl("Total")}{" "}{t === "Income" ? tl("income") : tl("expenses")}</td>{months.map((m, i) => <td key={m} className="num">{money(typeTotal(t, i))}</td>)}
                  <td className="num"><strong>{money(typeTotal(t))}</strong></td>{editable && <td />}</tr>
              ))}
              <tr><td><strong>{tl("Net")}</strong></td>{months.map((m, i) => <td key={m} className="num">{money(typeTotal("Income", i) - typeTotal("Expense", i))}</td>)}
                <td className="num"><strong>{money(typeTotal("Income") - typeTotal("Expense"))}</strong></td>{editable && <td />}</tr>
            </tfoot>
          </table></div>
        )}
        {editable && (
          <div className="card-body row gap-sm">
            <Field label="Add ledger">
              <select value={add} onChange={(e) => setAdd(e.target.value)}>
                <option value="">{tl("Choose an income or expense ledger…")}</option>
                {ledgers.filter((a) => !rows.some((r) => r.accountId === a.id)).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name} ({tl(a.type)})</option>)}
              </select>
            </Field>
            <Button disabled={!add} onClick={() => change(() => { setRows([...rows, { accountId: add, values: months.map(() => "") }]); setAdd(""); })}>{tl("Add")}</Button>
          </div>
        )}
        <div className="card-body small muted">{tl("Created")}{" "}{dateTime(s.createdAt)}{s.approvedAt && tl(" · approved {approvedAt}", { approvedAt: dateTime(s.approvedAt) })}
          {s.status === "Approved" && <> · <Link href={`${c.path}/reports/budget-vs-actual?fy=${s.financialYearId}${s.branchId ? `&branchId=${s.branchId}` : ""}`}>{tl("Budget vs actual")}</Link></>}</div>
      </div>
      <ReasonModal title={tl("Return budget")} action="Return" open={returning} onClose={() => setReturning(false)} busy={act.busy}
        note={tl("The budget goes back to its preparer as a draft with your reason.")}
        onConfirm={(reason) => { setReturning(false); action("reject", tl("Budget returned to the preparer."), { reason }); }} />
    </>
  );
}
