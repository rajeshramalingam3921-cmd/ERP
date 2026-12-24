"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Supplier } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal } from "@/components/ui";
import { useT } from "@/lib/i18n";

export type SupplierBankAccount = {
  id: string; supplierId: string; accountName: string; accountNumber: string; masked: boolean; ifsc: string; bankName: string | null; branchName: string | null;
  status: "Pending" | "Active" | "Rejected" | "Superseded"; note: string | null; requestedBy: string | null; requestedAt: string;
  decidedBy: string | null; decidedAt: string | null; rejectionReason: string | null;
};

const TONE: Record<SupplierBankAccount["status"], "good" | "warn" | "bad" | "neutral"> = { Active: "good", Pending: "warn", Rejected: "bad", Superseded: "neutral" };
const blank = { accountName: "", accountNumber: "", ifsc: "", bankName: "", branchName: "", note: "" };

/** Supplier bank accounts under maker-checker. The server masks numbers and enforces who may request and approve; this only reflects it. */
export function SupplierBankModal({ supplier, onClose }: { supplier: Supplier; onClose: () => void }) {
  const tl = useT();
  const c = useCompany();
  const url = `${c.base}/suppliers/${supplier.id}/bank-accounts`;
  const { data, error, loading, reload } = useApi<SupplierBankAccount[]>(url);
  const act = useAction();
  const [f, setF] = useState(blank);
  const [requesting, setRequesting] = useState(false);
  const [rejecting, setRejecting] = useState<string | null>(null);
  const [reason, setReason] = useState("");
  const [notice, setNotice] = useState<string | null>(null);
  const canRequest = c.has("suppliers.bank");
  const canApprove = c.has("payments.approve");
  const active = data?.find((b) => b.status === "Active");
  const pending = data?.find((b) => b.status === "Pending");
  const history = data?.filter((b) => b.status === "Rejected" || b.status === "Superseded") ?? [];

  const request = () => {
    const number = f.accountNumber.replace(/[\s-]/g, "").toUpperCase();
    if (!f.accountName.trim()) { act.setError(tl("Account holder name is required.")); return; }
    if (!/^[0-9A-Z]{6,34}$/.test(number)) { act.setError(tl("Account number must be 6–34 letters or digits.")); return; }
    if (!/^[A-Z]{4}0[A-Z0-9]{6}$/.test(f.ifsc.trim().toUpperCase())) { act.setError(tl("IFSC must look like ABCD0123456.")); return; }
    void act.run(async () => {
      await api(url, { method: "POST", body: { accountName: f.accountName.trim(), accountNumber: number, ifsc: f.ifsc.trim().toUpperCase(),
        bankName: f.bankName.trim() || null, branchName: f.branchName.trim() || null, note: f.note.trim() || null } });
      setF(blank); setRequesting(false); setNotice(tl("Change requested. A payment approver must approve it before payments use it.")); await reload();
    });
  };
  const decide = (id: string, approve: boolean) => {
    if (!approve && !reason.trim()) { act.setError(tl("Give a reason for rejecting.")); return; }
    void act.run(async () => {
      await api(`${url}/${id}/${approve ? "approve" : "reject"}`, { method: "POST", body: approve ? {} : { reason: reason.trim() } });
      setRejecting(null); setReason(""); setNotice(approve ? tl("Bank account approved and now active.") : tl("Request rejected.")); await reload();
    });
  };

  const card = (b: SupplierBankAccount) => (
    <div className="card card-body stack" key={b.id} aria-label={tl("{status} bank account", { status: tl(b.status) })}>
      <div className="row gap-sm"><Badge tone={TONE[b.status]}>{b.status}</Badge><strong>{b.accountName}</strong></div>
      <dl className="meta-list">
        <dt>{tl("Account")}</dt><dd className="mono">{b.accountNumber}{b.masked && <span className="muted small">{" "}{tl("(masked)")}</span>}</dd>
        <dt>{tl("IFSC")}</dt><dd className="mono">{b.ifsc}</dd>
        {(b.bankName || b.branchName) && <><dt>{tl("Bank")}</dt><dd>{[b.bankName, b.branchName].filter(Boolean).join(", ")}</dd></>}
        <dt>{tl("Requested")}</dt><dd>{dateTime(b.requestedAt)}</dd>
        {b.decidedAt && <><dt>{tl("Decided")}</dt><dd>{dateTime(b.decidedAt)}</dd></>}
        {b.note && <><dt>{tl("Note")}</dt><dd>{b.note}</dd></>}
        {b.rejectionReason && <><dt>{tl("Rejected because")}</dt><dd>{b.rejectionReason}</dd></>}
      </dl>
      {b.status === "Pending" && canApprove && (rejecting === b.id ? (
        <div className="row gap-sm">
          <Field label="Reason"><input aria-label={tl("Rejection reason")} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} /></Field>
          <Button variant="danger" busy={act.busy} onClick={() => decide(b.id, false)}>{tl("Confirm reject")}</Button>
          <Button variant="ghost" onClick={() => setRejecting(null)}>{tl("Cancel")}</Button>
        </div>
      ) : (
        <div className="row gap-sm">
          <Button variant="primary" busy={act.busy} onClick={() => decide(b.id, true)}>{tl("Approve")}</Button>
          <Button variant="danger" onClick={() => { setRejecting(b.id); setReason(""); }}>{tl("Reject")}</Button>
        </div>
      ))}
    </div>
  );

  return (
    <Modal title={tl("Bank accounts · {code}", { code: supplier.code })} open onClose={onClose} size="lg" footer={<Button onClick={onClose}>{tl("Close")}</Button>}>
      <p className="muted small">{tl("A change needs two people: one requests it, a different payment approver approves it. Only the approved account is used for payments.")}</p>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error ?? error}</Alert>
      {loading && !data ? <Loading /> : (
        <div className="stack">
          {active ? card(active) : <Empty title="No approved bank account." />}
          {pending && card(pending)}
          {canRequest && !pending && (requesting ? (
            <div className="form-grid">
              <Field label="Account holder name"><input aria-label={tl("Account holder name")} value={f.accountName} onChange={(e) => setF({ ...f, accountName: e.target.value })} maxLength={200} /></Field>
              <Field label="Account number"><input aria-label={tl("Account number")} value={f.accountNumber} onChange={(e) => setF({ ...f, accountNumber: e.target.value })} maxLength={40} autoComplete="off" /></Field>
              <Field label="IFSC"><input aria-label={tl("IFSC")} value={f.ifsc} onChange={(e) => setF({ ...f, ifsc: e.target.value.toUpperCase() })} maxLength={11} /></Field>
              <Field label="Bank name"><input value={f.bankName} onChange={(e) => setF({ ...f, bankName: e.target.value })} maxLength={200} /></Field>
              <Field label="Branch"><input value={f.branchName} onChange={(e) => setF({ ...f, branchName: e.target.value })} maxLength={200} /></Field>
              <Field label="Note" hint="E.g. how the change was confirmed with the supplier."><input aria-label={tl("Bank note")} value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} maxLength={500} /></Field>
              <div className="row gap-sm field wide">
                <Button variant="primary" busy={act.busy} onClick={request}>{tl("Submit for approval")}</Button>
                <Button variant="ghost" onClick={() => setRequesting(false)}>{tl("Cancel")}</Button>
              </div>
            </div>
          ) : <Button onClick={() => { setRequesting(true); act.setError(null); }}>{active ? tl("Request change") : tl("Add bank account")}</Button>)}
          {history.length > 0 && (
            <details><summary>{tl("History ({count})", { count: history.length })}</summary><div className="stack" style={{ marginTop: 12 }}>{history.map(card)}</div></details>
          )}
        </div>
      )}
    </Modal>
  );
}
