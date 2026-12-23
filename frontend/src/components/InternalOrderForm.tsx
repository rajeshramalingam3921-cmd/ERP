"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { parseAmount } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import { ORDER_TYPES, type InternalOrder } from "@/lib/enterpriseP3Types";
import { Alert, Button, Field } from "./ui";
import { useT } from "@/lib/i18n";

export function InternalOrderForm({ existing, onSaved, onCancel }: { existing?: InternalOrder; onSaved: (o: InternalOrder) => void; onCancel?: () => void }) {
  const tl = useT();
  const c = useCompany();
  const [f, setF] = useState({
    code: existing?.code ?? "", name: existing?.name ?? "", orderType: existing?.orderType ?? "Overhead", costCentreId: existing?.costCentreId ?? "",
    budget: existing ? String(existing.budget) : "", startDate: existing?.startDate ?? "", endDate: existing?.endDate ?? "", description: existing?.description ?? "",
  });
  const act = useAction();
  const save = () => {
    const budget = parseAmount(f.budget || "0");
    if (!f.code.trim() || !f.name.trim()) return act.setError(tl("Code and name are required."));
    if (budget === null) return act.setError(tl("Budget must be a positive amount with at most 2 decimals."));
    void act.run(async () => {
      const body = { ...f, budget, costCentreId: f.costCentreId || null, startDate: f.startDate || null, endDate: f.endDate || null, description: f.description || null };
      onSaved(await api<InternalOrder>(existing ? `${c.base}/internal-orders/${existing.id}` : `${c.base}/internal-orders`, { method: existing ? "PUT" : "POST", body }));
    });
  };
  return (
    <div className="card"><div className="card-body stack">
      <Alert>{act.error}</Alert>
      <div className="form-grid">
        <Field label="Order code"><input value={f.code} maxLength={20} onChange={(e) => setF({ ...f, code: e.target.value.toUpperCase() })} /></Field>
        <Field label="Order name"><input value={f.name} maxLength={200} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Order type"><select value={f.orderType} onChange={(e) => setF({ ...f, orderType: e.target.value })}>{ORDER_TYPES.map((t) => <option key={t} value={t}>{tl(t)}</option>)}</select></Field>
        <Field label="Responsible cost centre"><select value={f.costCentreId} onChange={(e) => setF({ ...f, costCentreId: e.target.value })}>
          <option value="">—</option>{c.costCentres.filter((x) => x.isActive || x.id === f.costCentreId).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
        <Field label="Budget"><input inputMode="decimal" value={f.budget} onChange={(e) => setF({ ...f, budget: e.target.value })} /></Field>
        <Field label="Start date"><input type="date" value={f.startDate} onChange={(e) => setF({ ...f, startDate: e.target.value })} /></Field>
        <Field label="End date"><input type="date" value={f.endDate} min={f.startDate || undefined} onChange={(e) => setF({ ...f, endDate: e.target.value })} /></Field>
        <Field label="Description" wide><textarea value={f.description} maxLength={1000} onChange={(e) => setF({ ...f, description: e.target.value })} /></Field>
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Create order")}</Button>{onCancel && <Button onClick={onCancel}>{tl("Cancel")}</Button>}</div>
    </div></div>
  );
}
