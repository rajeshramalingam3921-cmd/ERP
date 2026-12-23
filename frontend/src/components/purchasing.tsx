"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Account, Paged, Supplier } from "@/lib/types";
import { Button, Field, Modal } from "./ui";
import { useT } from "@/lib/i18n";

/** Active suppliers for pickers (first 200 by name). */
export function useSuppliers(includeInactive = false) {
  const c = useCompany();
  const { data, error } = useApi<Paged<Supplier>>(c.has("suppliers.view") ? `${c.base}/suppliers${qs({ active: includeInactive ? undefined : true, pageSize: 200 })}` : null);
  return { suppliers: data?.items ?? [], error };
}

export function SupplierSelect({ value, onChange, suppliers, label = "Supplier", disabled }: { value: string; onChange: (id: string) => void; suppliers: Supplier[]; label?: string; disabled?: boolean }) {
  const tl = useT();
  return (
    <Field label={label}>
      <select aria-label={tl(label)} value={value} onChange={(e) => onChange(e.target.value)} disabled={disabled}>
        <option value="">{tl("Select supplier…")}</option>
        {suppliers.map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name}{s.stateCode ? ` (${tl("state {code}", { code: s.stateCode })})` : ""}</option>)}
      </select>
    </Field>
  );
}

const NOT_FOR_PURCHASE = new Set(["Cash", "Bank", "Receivable", "Payable", "TaxInput", "TaxOutput", "RetainedEarnings", "OpeningBalance",
  "InputCgst", "InputSgst", "InputIgst", "OutputCgst", "OutputSgst", "OutputIgst", "GrniClearing", "PurchasePriceVariance", "Inventory", "TdsPayable", "TdsReceivable"]);

/** Expense and asset ledgers a purchase line may debit (mirrors the server rule). */
export function purchaseAccounts(accounts: Account[]) {
  return accounts.filter((a) => !a.isGroup && a.isActive && (a.type === "Expense" || a.type === "Asset") && !NOT_FOR_PURCHASE.has(a.subtype));
}

export function AccountSelect({ value, onChange, accounts, label, ariaLabel }: { value: string; onChange: (id: string) => void; accounts: Account[]; label?: string; ariaLabel?: string }) {
  const tl = useT();
  const select = (
    <select aria-label={ariaLabel} value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="">{tl("Select account…")}</option>
      {accounts.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
    </select>
  );
  return label ? <Field label={label}>{select}</Field> : select;
}

export function BranchSelect({ value, onChange, disabled }: { value: string; onChange: (id: string) => void; disabled?: boolean }) {
  const c = useCompany();
  return (
    <Field label="Branch">
      <select value={value} onChange={(e) => onChange(e.target.value)} disabled={disabled}>
        {c.branches.filter((b) => b.isActive).map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
      </select>
    </Field>
  );
}

export const defaultBranchId = (branches: { id: string; isHeadOffice: boolean; isActive: boolean }[]) =>
  (branches.find((b) => b.isHeadOffice && b.isActive) ?? branches.find((b) => b.isActive))?.id ?? "";

export function ReasonModal({ title, open, onClose, onConfirm, busy, action = "Reject", note }: {
  title: string; open: boolean; onClose: () => void; onConfirm: (reason: string) => void; busy?: boolean; action?: string; note?: string;
}) {
  const tl = useT();
  const [reason, setReason] = useState("");
  return (
    <Modal title={title} open={open} onClose={onClose}
      footer={<><Button onClick={onClose}>{tl("Back")}</Button><Button variant="danger" busy={busy} disabled={!reason.trim()} onClick={() => onConfirm(reason)}>{tl(action)}</Button></>}>
      {note && <p className="muted" style={{ marginTop: 0 }}>{note}</p>}
      <Field label="Reason"><textarea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} autoFocus /></Field>
    </Modal>
  );
}

/** Cancel dialog: a posted document needs a reason and a reversal date; a draft does not. */
export function CancelModal({ open, onClose, onConfirm, busy, posted, minDate, what }: {
  open: boolean; onClose: () => void; onConfirm: (body: { reason?: string; reversalDate?: string }) => void; busy?: boolean; posted: boolean; minDate: string; what: string;
}) {
  const tl = useT();
  const [reason, setReason] = useState("");
  const [rev, setRev] = useState(todayIso() < minDate ? minDate : todayIso());
  return (
    <Modal title={tl("Cancel {what}", { what: tl(what) })} open={open} onClose={onClose}
      footer={<><Button onClick={onClose}>{tl("Keep it")}</Button>
        <Button variant="danger" busy={busy} disabled={posted && !reason.trim()} onClick={() => onConfirm(posted ? { reason, reversalDate: rev } : {})}>{tl("Cancel {what}", { what: tl(what) })}</Button></>}>
      {posted ? <>
        <p className="muted" style={{ marginTop: 0 }}>{tl("A reversing journal will be posted and the {what} marked cancelled. Nothing is deleted. This cannot be undone.", { what: tl(what) })}</p>
        <div className="form-grid">
          <Field label="Reversal date"><input type="date" value={rev} min={minDate} onChange={(e) => setRev(e.target.value)} /></Field>
          <Field label="Reason" wide><textarea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} /></Field>
        </div>
      </> : <p>{tl("This {what} has not affected the ledger. It will be marked cancelled and stay visible for audit.", { what: tl(what) })}</p>}
    </Modal>
  );
}

export function JournalLink({ id, children }: { id: string | null; children?: React.ReactNode }) {
  const tl = useT();
  const c = useCompany();
  if (!id || !c.has("journal.view")) return null;
  return <Link href={`${c.path}/journals/${id}`}>{children ?? tl("View journal")}</Link>;
}

/** POST to a document action and return the updated document. */
export const docAction = <T,>(url: string, body: unknown = {}) => api<T>(url, { method: "POST", body });

export function MatchBadge({ status }: { status: string }) {
  const tl = useT();
  const label: Record<string, string> = { NotApplicable: tl("No PO"), Matched: tl("Matched"), Exception: tl("Match exception") };
  const tone = status === "Matched" ? "good" : status === "Exception" ? "warn" : "neutral";
  return <span className={`badge tone-${tone}`}>{tl(label[status] ?? status)}</span>;
}
