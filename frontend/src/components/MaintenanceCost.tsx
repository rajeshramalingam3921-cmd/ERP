"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, parseDecimal, words } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import { Alert, Button, Field, Modal } from "./ui";
import { useT } from "@/lib/i18n";

export type MaintenanceCostRow = {
  workOrderId: string; number: string | null; branchId: string; equipmentCode: string; equipmentName: string; type: string; completedDate: string | null;
  outsideCost: number; labourHours: number; sparesCost: number; costJournalId: string | null; journalNumber: string | null;
  journalStatus: "Draft" | "PendingApproval" | "Posted" | "Reversed" | "Cancelled" | null; journalAmount: number | null; open: boolean;
};
export type MaintenanceCostList = { from: string; to: string; rows: MaintenanceCostRow[]; outsideCost: number; labourHours: number; sparesCost: number };
type Result = { journalId: string; status: string; amount: number; replayed: boolean };

const NOT_CREDIT = new Set(["Payable", "Receivable", "Bank", "Cash"]);

/**
 * Raises the draft journal for a completed work order's outside cost and labour. The journal is then submitted and approved like any
 * other journal, so nothing reaches the ledger without a second person where approval is on.
 */
export function MaintenanceCostModal({ open, onClose, workOrderId, number, completedDate, outsideCost, labourHours, onDone }: {
  open: boolean; onClose: () => void; workOrderId: string; number: string | null; completedDate: string; outsideCost: number; labourHours: number;
  onDone: (r: Result) => void;
}) {
  const tl = useT();
  const c = useCompany();
  const act = useAction();
  const ledger = c.accounts.filter((a) => !a.isGroup && a.isActive);
  const expenses = ledger.filter((a) => a.type === "Expense");
  const credits = ledger.filter((a) => a.type !== "Expense" && !NOT_CREDIT.has(a.subtype) && a.subtype !== "Inventory");
  const [f, setF] = useState({
    date: completedDate, expense: expenses.find((a) => a.code === "5200")?.id ?? "", centre: "", outside: outsideCost > 0,
    outsideCredit: credits.find((a) => a.code === "2150")?.id ?? "", rate: "", labourCredit: credits.find((a) => a.code === "2150")?.id ?? "",
  });
  const [key] = useState(() => crypto.randomUUID());
  const rate = f.rate.trim() ? parseDecimal(f.rate, 2) : 0;
  const labour = rate === null ? null : Math.round(labourHours * rate * 100) / 100;
  const total = (f.outside ? outsideCost : 0) + (labour ?? 0);
  const save = () => act.run(async () => {
    if (rate === null) { act.setError(tl("Enter the labour rate with at most 2 decimals.")); return; }
    const r = await api<Result>(`${c.base}/maintenance/work-orders/${workOrderId}/cost-journal`, {
      method: "POST", headers: { "Idempotency-Key": key },
      body: { journalDate: f.date, expenseAccountId: f.expense, costCentreId: f.centre || null, includeOutsideCost: f.outside,
        outsideCreditAccountId: f.outside ? f.outsideCredit || null : null, labourRate: rate || null, labourCreditAccountId: rate ? f.labourCredit || null : null },
    });
    onDone(r);
  });
  return (
    <Modal title={number ? tl("Book cost of {number} to the ledger", { number }) : tl("Book cost of the work order to the ledger")} open={open} onClose={onClose} size="lg"
      footer={<><Button onClick={onClose}>{tl("Back")}</Button><Button variant="primary" busy={act.busy} disabled={!f.expense || total <= 0} onClick={() => void save()}>{tl("Raise draft journal")}</Button></>}>
      <div className="stack">
        <Alert>{act.error}</Alert>
        <p className="small muted">{tl("Spares issued from stock are already in the ledger through their stock issues and are not booked again. The journal is created as a draft; submit it on the journal page for approval and posting.")}</p>
        <div className="form-grid">
          <Field label="Journal date"><input type="date" aria-label={tl("Journal date")} min={completedDate} value={f.date} onChange={(e) => setF({ ...f, date: e.target.value })} /></Field>
          <Field label="Maintenance expense account">
            <select aria-label={tl("Expense account")} value={f.expense} onChange={(e) => setF({ ...f, expense: e.target.value })}>
              <option value="">{tl("Select account…")}</option>{expenses.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
            </select></Field>
          <Field label="Cost centre">
            <select aria-label={tl("Cost centre")} value={f.centre} onChange={(e) => setF({ ...f, centre: e.target.value })}>
              <option value="">{tl("— None —")}</option>{c.costCentres.filter((x) => x.isActive).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
            </select></Field>
        </div>
        <fieldset className="stack"><legend>{tl("Outside parts and services: {outsideCost}", { outsideCost: money(outsideCost) })}</legend>
          <label className="check"><input type="checkbox" aria-label={tl("Book outside cost")} checked={f.outside} disabled={outsideCost <= 0} onChange={(e) => setF({ ...f, outside: e.target.checked })} />{" "}{tl("Book it here (leave unticked if it was billed on a supplier invoice)")}</label>
          {f.outside && <Field label="Credit (accrual) account">
            <select aria-label={tl("Outside cost credit account")} value={f.outsideCredit} onChange={(e) => setF({ ...f, outsideCredit: e.target.value })}>
              <option value="">{tl("Select account…")}</option>{credits.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
            </select></Field>}
        </fieldset>
        <fieldset className="stack"><legend>{tl("Labour: {labourHours} h", { labourHours })}</legend>
          <div className="form-grid">
            <Field label="Rate per hour"><input aria-label={tl("Labour rate")} inputMode="decimal" value={f.rate} placeholder="0.00" onChange={(e) => setF({ ...f, rate: e.target.value })} /></Field>
            {!!rate && <Field label="Credit (absorption) account">
              <select aria-label={tl("Labour credit account")} value={f.labourCredit} onChange={(e) => setF({ ...f, labourCredit: e.target.value })}>
                <option value="">{tl("Select account…")}</option>{credits.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
              </select></Field>}
          </div>
          {labour !== null && labour > 0 && <p className="small">{tl("Labour cost {labour}", { labour: money(labour) })}</p>}
        </fieldset>
        <p><strong>{tl("Journal total: {total}", { total: money(total) })}</strong></p>
      </div>
    </Modal>
  );
}

export function CostJournalLink({ id, number, status }: { id: string; number?: string | null; status?: string | null }) {
  const tl = useT();
  const c = useCompany();
  return <Link href={`${c.path}/journals/${id}`}>{number ?? tl("Draft journal")}{status ? ` (${status === "PendingApproval" ? tl("Awaiting approval") : tl(words(status))})` : ""}</Link>;
}
