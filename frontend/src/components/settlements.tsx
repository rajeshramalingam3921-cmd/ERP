"use client";
import { useEffect, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { parseAmount, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Employee, Settlement, SettlementSuggestion } from "@/lib/hrTypes";
import type { Paged } from "@/lib/types";
import { AccountSelect } from "./purchasing";
import { Alert, Button, Field } from "./ui";
import { useT } from "@/lib/i18n";

type Other = { kind: "OtherEarning" | "OtherDeduction"; description: string; amount: string; accountId: string };

/** Prepare or edit a draft full-and-final settlement. The server works out every amount; this form only collects the inputs. */
export function SettlementForm({ existing, onSaved, onCancel }: { existing?: Settlement; onSaved: (s: Settlement) => void; onCancel?: () => void }) {
  const tl = useT();
  const c = useCompany();
  const { data: exited } = useApi<Paged<Employee>>(existing ? null : `${c.base}/employees?status=Exited&pageSize=200`);
  const [employeeId, setEmployeeId] = useState(existing?.employeeId ?? "");
  const { data: sug, error: sugError } = useApi<SettlementSuggestion>(employeeId ? `${c.base}/final-settlements/suggest?employeeId=${employeeId}` : null);
  const [f, setF] = useState({
    settlementDate: existing?.settlementDate ?? todayIso(), salaryDays: existing ? String(existing.salaryDays) : "",
    gratuityOverride: existing?.gratuityOverride != null ? String(existing.gratuityOverride) : "",
    leaveEncashmentOverride: existing?.leaveEncashmentOverride != null ? String(existing.leaveEncashmentOverride) : "",
    overrideNote: existing?.overrideNote ?? "", notes: existing?.notes ?? "",
  });
  const [others, setOthers] = useState<Other[]>(existing?.lines.filter((l) => l.kind === "OtherEarning" || l.kind === "OtherDeduction")
    .map((l) => ({ kind: l.kind as Other["kind"], description: l.description, amount: String(l.amount), accountId: l.accountId })) ?? []);
  const [key] = useState(newIdempotencyKey);
  const act = useAction();
  useEffect(() => { if (!existing && sug) setF((x) => ({ ...x, salaryDays: String(sug.suggestedSalaryDays) })); }, [sug, existing]);
  const ledgers = c.accounts.filter((a) => !a.isGroup && a.isActive && a.subtype === "None");

  const save = () => {
    const salaryDays = parseDecimal(f.salaryDays, 1);
    const g = f.gratuityOverride.trim() ? parseAmount(f.gratuityOverride) : null, le = f.leaveEncashmentOverride.trim() ? parseAmount(f.leaveEncashmentOverride) : null;
    const lines = others.map((o) => ({ ...o, amount: parseAmount(o.amount) }));
    if (!employeeId) { act.setError(tl("Choose the exited employee.")); return; }
    if (salaryDays === null || (f.gratuityOverride.trim() && g === null) || (f.leaveEncashmentOverride.trim() && le === null) || lines.some((l) => l.amount === null)) {
      act.setError(tl("Check the numbers: days to one decimal, amounts to two.")); return;
    }
    const body = {
      employeeId, settlementDate: f.settlementDate, salaryDays, gratuityOverride: g, leaveEncashmentOverride: le, overrideNote: f.overrideNote.trim() || null,
      notes: f.notes.trim() || null, otherLines: lines.map((l) => ({ ...l, description: l.description.trim() })),
    };
    void act.run(async () => {
      const s = existing
        ? await api<Settlement>(`${c.base}/final-settlements/${existing.id}`, { method: "PUT", body })
        : await api<Settlement>(`${c.base}/final-settlements`, { method: "POST", body, headers: { "Idempotency-Key": key } });
      onSaved(s);
    });
  };

  return (
    <div className="card"><div className="card-body">
      <h2 style={{ marginTop: 0 }}>{existing ? tl("Edit draft settlement") : tl("New full-and-final settlement")}</h2>
      <Alert>{act.error ?? sugError}</Alert>
      <div className="form-grid">
        {existing ? <Field label="Employee"><input value={`${existing.employeeCode} · ${existing.employeeName}`} disabled /></Field> : (
          <Field label="Exited employee">
            <select value={employeeId} onChange={(e) => setEmployeeId(e.target.value)}>
              <option value="">{tl("Select employee…")}</option>
              {(exited?.items ?? []).map((e) => <option key={e.id} value={e.id}>{e.code}{" "}· {tl("{name} (left {exitDate})", { name: e.name, exitDate: e.exitDate })}</option>)}
            </select>
          </Field>
        )}
        <Field label="Settlement date" hint="On or after the exit date."><input type="date" value={f.settlementDate} onChange={(e) => setF({ ...f, settlementDate: e.target.value })} /></Field>
        <Field label="Salary days to pay" hint={sug ? tl("{employedDaysInExitMonth} day(s) employed in the exit month.", { employedDaysInExitMonth: sug.employedDaysInExitMonth }) : undefined}>
          <input inputMode="decimal" value={f.salaryDays} onChange={(e) => setF({ ...f, salaryDays: e.target.value })} />
        </Field>
        <Field label="Gratuity override (optional)" hint={sug && !sug.hasGratuityRule ? tl("No gratuity rule set up.") : tl("Leave blank to use the rule.")}>
          <input inputMode="decimal" value={f.gratuityOverride} onChange={(e) => setF({ ...f, gratuityOverride: e.target.value })} />
        </Field>
        <Field label="Leave encashment override (optional)" hint={sug && !sug.hasLeaveRule ? tl("No leave-encashment rule set up.") : tl("Leave blank to use the rule.")}>
          <input inputMode="decimal" value={f.leaveEncashmentOverride} onChange={(e) => setF({ ...f, leaveEncashmentOverride: e.target.value })} />
        </Field>
        <Field label="Reason for override"><input value={f.overrideNote} maxLength={500} onChange={(e) => setF({ ...f, overrideNote: e.target.value })} /></Field>
      </div>
      {sug && <Alert kind="info">{sug.note}</Alert>}
      <h3>{tl("Other earnings and deductions")}</h3>
      {others.map((o, i) => (
        <div key={i} className="form-grid">
          <Field label="Type"><select value={o.kind} onChange={(e) => setOthers(others.map((x, j) => j === i ? { ...x, kind: e.target.value as Other["kind"], accountId: "" } : x))}>
            <option value="OtherEarning">{tl("Earning")}</option><option value="OtherDeduction">{tl("Deduction")}</option></select></Field>
          <Field label="Description"><input value={o.description} maxLength={200} onChange={(e) => setOthers(others.map((x, j) => j === i ? { ...x, description: e.target.value } : x))} /></Field>
          <Field label="Amount"><input inputMode="decimal" value={o.amount} onChange={(e) => setOthers(others.map((x, j) => j === i ? { ...x, amount: e.target.value } : x))} /></Field>
          <AccountSelect label={o.kind === "OtherEarning" ? tl("Expense ledger") : tl("Credit ledger")} value={o.accountId}
            onChange={(v) => setOthers(others.map((x, j) => j === i ? { ...x, accountId: v } : x))}
            accounts={ledgers.filter((a) => o.kind === "OtherEarning" ? a.type === "Expense" : ["Income", "Liability", "Expense"].includes(a.type))} />
          <Field label=" "><Button variant="ghost" onClick={() => setOthers(others.filter((_, j) => j !== i))}>{tl("Remove")}</Button></Field>
        </div>
      ))}
      {others.length < 20 && <Button onClick={() => setOthers([...others, { kind: "OtherEarning", description: "", amount: "", accountId: "" }])}>{tl("Add line")}</Button>}
      <Field label="Notes" wide><textarea value={f.notes} maxLength={500} onChange={(e) => setF({ ...f, notes: e.target.value })} /></Field>
      <p className="muted small">{tl("Salary, leave encashment, gratuity and advance recovery are worked out by the server from the salary structure, leave balance, provision rules and outstanding advances.")}</p>
      <div className="row gap-sm">
        <Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save draft") : tl("Prepare settlement")}</Button>
        {onCancel && <Button onClick={onCancel}>{tl("Cancel")}</Button>}
      </div>
    </div></div>
  );
}
