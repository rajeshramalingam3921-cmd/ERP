"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, todayIso as today, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { CompanyUser, Role } from "@/lib/types";
import type { ApprovalDelegation, ApprovalWorkflow } from "@/lib/phase10Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

const DOC_TYPES = [
  "Journal", "PurchaseRequisition", "PurchaseOrder", "SupplierInvoice",
  "PaymentProposal", "SalesOrder", "StockAdjustment", "ProductionOrder",
] as const;
type StepDraft = { stepOrder: number; roleId: string; label: string };

export default function WorkflowsPage() {
  const tl = useT();
  const c = useCompany();
  const { data: workflows, loading, error, reload } = useApi<ApprovalWorkflow[]>(`${c.base}/workflows`, { written: true });
  const { data: delegations, reload: reloadDelegations } = useApi<ApprovalDelegation[]>(`${c.base}/workflows/delegations`, { written: true });
  const { data: roles } = useApi<Role[]>(c.has("users.view") ? `${c.base}/roles` : null);
  const { data: users } = useApi<CompanyUser[]>(c.has("users.view") ? `${c.base}/users` : null);
  const act = useAction();

  const [editing, setEditing] = useState<ApprovalWorkflow | "new" | null>(null);
  const [docType, setDocType] = useState<string>("PurchaseOrder");
  const [name, setName] = useState("");
  const [minAmount, setMinAmount] = useState("0");
  const [maxAmount, setMaxAmount] = useState("");
  const [isActive, setIsActive] = useState(true);
  const [steps, setSteps] = useState<StepDraft[]>([]);

  // Out-of-office delegation modal state
  const [delOpen, setDelOpen] = useState(false);
  const [delegatorUserId, setDelegatorUserId] = useState("");
  const [delegateUserId, setDelegateUserId] = useState("");
  const [delDocType, setDelDocType] = useState("");
  const [delFrom, setDelFrom] = useState(today());
  const [delTo, setDelTo] = useState(today());
  const [delReason, setDelReason] = useState("");

  const canManage = c.has("company.manage");
  const activeUsers = (users ?? []).filter((u) => u.isActive);

  const openNew = () => {
    act.setError(null); act.setNotice(null);
    setEditing("new"); setDocType("PurchaseOrder"); setName(""); setMinAmount("50000"); setMaxAmount(""); setIsActive(true);
    setSteps([{ stepOrder: 1, roleId: roles?.[0]?.id ?? "", label: tl("Level {value} Approver", { value: 1 }) }]);
  };

  const openEdit = (w: ApprovalWorkflow) => {
    act.setError(null); act.setNotice(null);
    setEditing(w); setDocType(w.documentType); setName(w.name); setMinAmount(String(w.minAmount));
    setMaxAmount(w.maxAmount !== null ? String(w.maxAmount) : ""); setIsActive(w.isActive);
    setSteps(w.steps.map((s) => ({ stepOrder: s.stepOrder, roleId: s.roleId, label: s.label })));
  };

  const save = async () => {
    const body = {
      documentType: docType, name, minAmount: Number(minAmount) || 0, maxAmount: maxAmount ? Number(maxAmount) : null, isActive,
      steps: steps.map((s, idx) => ({ stepOrder: idx + 1, roleId: s.roleId, label: s.label })),
    };
    const path = editing === "new" ? `${c.base}/workflows` : `${c.base}/workflows/${(editing as ApprovalWorkflow).id}`;
    const res = await act.run(() => api<ApprovalWorkflow>(path, { method: editing === "new" ? "POST" : "PUT", body }), tl("Workflow saved."));
    if (res) { setEditing(null); reload(); }
  };

  const openNewDelegation = () => {
    act.setError(null); act.setNotice(null);
    setDelegatorUserId(""); setDelegateUserId(""); setDelDocType(""); setDelFrom(today()); setDelTo(today()); setDelReason("");
    setDelOpen(true);
  };

  const saveDelegation = async () => {
    const res = await act.run(() => api<ApprovalDelegation>(`${c.base}/workflows/delegations`, {
      method: "POST",
      body: {
        delegatorUserId: canManage && delegatorUserId ? delegatorUserId : null,
        delegateUserId, documentType: delDocType || null, validFrom: delFrom, validTo: delTo, reason: delReason || null,
      },
    }), tl("Approval delegation saved."));
    if (res) { setDelOpen(false); reloadDelegations(); }
  };

  const revokeDelegation = async (id: string) => {
    const res = await act.run(() => api<ApprovalDelegation>(`${c.base}/workflows/delegations/${id}/revoke`, { method: "POST" }), tl("Approval delegation revoked."));
    if (res) reloadDelegations();
  };

  const complete = name.trim() !== "" && steps.length > 0 && steps.every((s) => s.roleId && s.label.trim());
  return (
    <div className="stack">
      <PageHeader title="Multi-level approval workflows" subtitle="Release rules by document type and amount band, with the roles that approve one after another"
        actions={
          <div className="row gap-sm">
            {activeUsers.length > 1 && <Button variant="secondary" onClick={openNewDelegation}>{tl("New delegation")}</Button>}
            {canManage && <Button variant="primary" onClick={openNew}>{tl("New workflow")}</Button>}
          </div>
        } />
      {error && <Alert>{error}</Alert>}
      {!editing && !delOpen && act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert tone="good">{act.notice}</Alert>}

      <details className="card" open={workflows?.length === 0}>
        <summary className="card-head"><h2>{tl("How approval chains work")}</h2></summary>
        <ul className="card-body small" style={{ paddingInlineStart: 36 }}>
          <li>{tl("An active chain decides on every document of its type whose amount lies in its range. When several chains match, the one with the highest minimum counts.")}</li>
          <li>{tl("A chain for journals decides only on journals entered by hand. Entries that other documents post follow the approval of those documents.")}</li>
          <li>{tl("The steps follow one another. The document takes effect only with the last step; a rejection at any step returns it to the person who prepared it.")}</li>
          <li>{tl("Each step is decided by a different person, and nobody decides on a document they prepared or submitted.")}</li>
          <li>{tl("Every role must be allowed to open the documents. The role of the last step also needs the approval permission and a high enough approval limit.")}</li>
          <li>{tl("A change counts at once, also for documents that already wait. When a chain is switched off, they need the ordinary approval by one other person.")}</li>
        </ul>
      </details>
      {loading && !workflows ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Document")}</th><th>{tl("Workflow name")}</th><th>{tl("Amount band")}</th><th>{tl("Approval chain")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>
            {(workflows ?? []).length === 0 ? <tr><td colSpan={6} className="muted">{tl("No multi-level workflows configured yet (default single maker-checker applies).")}</td></tr> : (workflows ?? []).map((w) => (
              <tr key={w.id}>
                <td className="mono">{tl(words(w.documentType))}</td>
                <td><strong>{w.name}</strong></td>
                <td className="small">{money(w.minAmount)} → {w.maxAmount !== null ? money(w.maxAmount) : tl("No upper limit")}</td>
                <td className="small" style={{ minWidth: 240 }}>
                  {w.steps.map((s) => <div key={s.id}>{s.stepOrder}. {s.label} <span className="muted">— {tl("{role}, active users: {count}", { role: s.roleName, count: s.people })}</span></div>)}
                  {w.isActive && w.warnings.map((text) => <Alert key={text} kind="warning">{text}</Alert>)}
                </td>
                <td><Badge tone={w.isActive ? "good" : "neutral"}>{w.isActive ? tl("Active") : tl("Inactive")}</Badge></td>
                <td className="num">{canManage && <Button variant="ghost" onClick={() => openEdit(w)}>{tl("Edit")}</Button>}</td>
              </tr>
            ))}
          </tbody>
        </table></div></div>
      )}

      <div className="card">
        <div className="card-head">
          <h2>{tl("Out-of-office approval delegations")}</h2>
          <p className="muted small">{tl("Temporarily let another colleague act on your approval-chain steps while you are away; maker-checker rules still apply.")}</p>
        </div>
        <div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Delegator")}</th><th>{tl("Delegate")}</th><th>{tl("Document")}</th><th>{tl("Valid period")}</th><th>{tl("Reason")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>
            {(delegations ?? []).length === 0 ? (
              <tr><td colSpan={7} className="muted">{tl("No approval delegations configured.")}</td></tr>
            ) : (delegations ?? []).map((d) => (
              <tr key={d.id}>
                <td>{d.delegatorName}</td>
                <td><strong>{d.delegateName}</strong></td>
                <td className="mono">{d.documentType ? tl(words(d.documentType)) : tl("All documents")}</td>
                <td className="small mono">{d.validFrom} → {d.validTo}</td>
                <td className="small muted">{d.reason ?? "—"}</td>
                <td><Badge tone={d.isActive ? "good" : "neutral"}>{d.isActive ? tl("Active") : tl("Revoked")}</Badge></td>
                <td className="num">{d.isActive && <Button variant="ghost" busy={act.busy} onClick={() => void revokeDelegation(d.id)}>{tl("Revoke")}</Button>}</td>
              </tr>
            ))}
          </tbody>
        </table></div>
      </div>

      <Modal title={editing === "new" ? tl("New approval workflow") : tl("Edit approval workflow")} open={editing !== null} onClose={() => setEditing(null)}
        footer={<><Button onClick={() => setEditing(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} disabled={!complete} onClick={() => void save()}>{tl("Save")}</Button></>}>
        <div className="stack">
          <Alert>{act.error}</Alert>
          <div className="grid grid-2">
            <Field label="Document type">
              <select value={docType} onChange={(e) => setDocType(e.target.value)}>
                {DOC_TYPES.map((t) => <option key={t} value={t}>{tl(words(t))}</option>)}
              </select>
            </Field>
            <Field label="Name" required><input value={name} onChange={(e) => setName(e.target.value)} placeholder={tl("High-Value PO Release (> ₹50k)")} /></Field>
            <Field label="Min amount (₹)"><input type="number" step="0.01" value={minAmount} onChange={(e) => setMinAmount(e.target.value)} /></Field>
            <Field label="Max amount (₹, blank = unlimited)"><input type="number" step="0.01" value={maxAmount} onChange={(e) => setMaxAmount(e.target.value)} /></Field>
          </div>
          <label className="row gap-sm"><input type="checkbox" checked={isActive} onChange={(e) => setIsActive(e.target.checked)} />{" "}{tl("Active")}</label>
          <div>
            <div className="row" style={{ marginBottom: 8 }}><h3>{tl("Sequential approval steps")}</h3><div className="spacer" />
              <Button variant="secondary" onClick={() => setSteps([...steps, { stepOrder: steps.length + 1, roleId: roles?.[0]?.id ?? "", label: tl("Level {value} Approver", { value: steps.length + 1 }) }])}>{tl("+ Add level")}</Button>
            </div>
            <div className="stack">
              {steps.map((s, idx) => (
                <div key={idx} className="row gap-sm">
                  <span className="mono">#{idx + 1}</span>
                  <input value={s.label} onChange={(e) => setSteps(steps.map((x, i) => i === idx ? { ...x, label: e.target.value } : x))} placeholder={tl("Step label")} aria-label={tl("Step {n}: label", { n: idx + 1 })} maxLength={100} style={{ flex: 1 }} />
                  <select value={s.roleId} aria-label={tl("Step {n}: role", { n: idx + 1 })} onChange={(e) => setSteps(steps.map((x, i) => i === idx ? { ...x, roleId: e.target.value } : x))} style={{ width: 180 }}>
                    <option value="">{tl("Select role…")}</option>
                    {(roles ?? []).map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
                  </select>
                  <Button variant="ghost" aria-label={tl("Remove step {n}", { n: idx + 1 })} onClick={() => setSteps(steps.filter((_, i) => i !== idx))}>✕</Button>
                </div>
              ))}
            </div>
          </div>
        </div>
      </Modal>

      <Modal title={tl("New approval delegation")} open={delOpen} onClose={() => setDelOpen(false)}
        footer={<><Button onClick={() => setDelOpen(false)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} disabled={!delegateUserId || !delFrom || !delTo} onClick={() => void saveDelegation()}>{tl("Save")}</Button></>}>
        <div className="stack">
          <Alert>{act.error}</Alert>
          <div className="grid grid-2">
            {canManage && (
              <Field label="Delegator">
                <select value={delegatorUserId} onChange={(e) => setDelegatorUserId(e.target.value)}>
                  <option value="">{tl("Myself")}</option>
                  {activeUsers.map((u) => <option key={u.id} value={u.id}>{u.fullName}</option>)}
                </select>
              </Field>
            )}
            <Field label="Delegate" required>
              <select value={delegateUserId} onChange={(e) => setDelegateUserId(e.target.value)} required>
                <option value="">{tl("Select colleague…")}</option>
                {activeUsers.map((u) => <option key={u.id} value={u.id}>{u.fullName} ({u.email})</option>)}
              </select>
            </Field>
            <Field label="Document type">
              <select value={delDocType} onChange={(e) => setDelDocType(e.target.value)}>
                <option value="">{tl("All documents")}</option>
                {DOC_TYPES.map((t) => <option key={t} value={t}>{tl(words(t))}</option>)}
              </select>
            </Field>
            <Field label="Valid from" required><input type="date" value={delFrom} onChange={(e) => setDelFrom(e.target.value)} required /></Field>
            <Field label="Valid to" required><input type="date" value={delTo} onChange={(e) => setDelTo(e.target.value)} required /></Field>
            <Field label="Reason"><input value={delReason} onChange={(e) => setDelReason(e.target.value)} maxLength={300} placeholder={tl("Out of office / leave")} /></Field>
          </div>
        </div>
      </Modal>
    </div>
  );
}
