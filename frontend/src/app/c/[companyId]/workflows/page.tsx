"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Role } from "@/lib/types";
import type { ApprovalWorkflow } from "@/lib/phase10Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

const DOC_TYPES = ["Journal", "PurchaseOrder", "SupplierInvoice", "SalesOrder", "ProductionOrder"] as const;
type StepDraft = { stepOrder: number; roleId: string; label: string };

export default function WorkflowsPage() {
  const tl = useT();
  const c = useCompany();
  const { data: workflows, loading, error, reload } = useApi<ApprovalWorkflow[]>(`${c.base}/workflows`);
  const { data: roles } = useApi<Role[]>(c.has("users.view") ? `${c.base}/roles` : null);
  const act = useAction();

  const [editing, setEditing] = useState<ApprovalWorkflow | "new" | null>(null);
  const [docType, setDocType] = useState<string>("PurchaseOrder");
  const [name, setName] = useState("");
  const [minAmount, setMinAmount] = useState("0");
  const [maxAmount, setMaxAmount] = useState("");
  const [isActive, setIsActive] = useState(true);
  const [steps, setSteps] = useState<StepDraft[]>([]);

  const canManage = c.has("company.manage");

  const openNew = () => {
    setEditing("new"); setDocType("PurchaseOrder"); setName(""); setMinAmount("50000"); setMaxAmount(""); setIsActive(true);
    setSteps([{ stepOrder: 1, roleId: roles?.[0]?.id ?? "", label: "Level 1 — Department Approver" }]);
  };

  const openEdit = (w: ApprovalWorkflow) => {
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
    const res = await act.run(() => api<ApprovalWorkflow>(path, { method: editing === "new" ? "POST" : "PUT", body: body }), tl("Workflow saved."));
    if (res) { setEditing(null); reload(); }
  };

  return (
    <div className="stack">
      <PageHeader title="Multi-level approval workflows" subtitle="Release rules by document type and amount band, with the roles that approve one after another"
        actions={canManage && <Button variant="primary" onClick={openNew}>{tl("New workflow")}</Button>} />
      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert tone="good">{act.notice}</Alert>}

      {loading ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Document")}</th><th>{tl("Workflow name")}</th><th>{tl("Amount band")}</th><th>{tl("Approval chain")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>
            {(workflows ?? []).length === 0 ? <tr><td colSpan={6} className="muted">{tl("No multi-level workflows configured yet (default single maker-checker applies).")}</td></tr> : (workflows ?? []).map((w) => (
              <tr key={w.id}>
                <td className="mono">{tl(words(w.documentType))}</td>
                <td><strong>{w.name}</strong></td>
                <td className="small">{money(w.minAmount)} → {w.maxAmount !== null ? money(w.maxAmount) : tl("No upper limit")}</td>
                <td className="small">{w.steps.map((s) => `${s.stepOrder}. ${s.label} (${s.roleName})`).join("  →  ")}</td>
                <td><Badge tone={w.isActive ? "good" : "neutral"}>{w.isActive ? tl("Active") : tl("Inactive")}</Badge></td>
                <td className="num">{canManage && <Button variant="ghost" onClick={() => openEdit(w)}>{tl("Edit")}</Button>}</td>
              </tr>
            ))}
          </tbody>
        </table></div></div>
      )}

      <Modal title={editing === "new" ? tl("New approval workflow") : tl("Edit approval workflow")} open={editing !== null} onClose={() => setEditing(null)}
        footer={<><Button onClick={() => setEditing(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button></>}>
        <div className="stack">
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
                  <input value={s.label} onChange={(e) => setSteps(steps.map((x, i) => i === idx ? { ...x, label: e.target.value } : x))} placeholder={tl("Step label")} style={{ flex: 1 }} />
                  <select value={s.roleId} onChange={(e) => setSteps(steps.map((x, i) => i === idx ? { ...x, roleId: e.target.value } : x))} style={{ width: 180 }}>
                    <option value="">{tl("Select role…")}</option>
                    {(roles ?? []).map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
                  </select>
                  <Button variant="ghost" onClick={() => setSteps(steps.filter((_, i) => i !== idx))}>✕</Button>
                </div>
              ))}
            </div>
          </div>
        </div>
      </Modal>
    </div>
  );
}
