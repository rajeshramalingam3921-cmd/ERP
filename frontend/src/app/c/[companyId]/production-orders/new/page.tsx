"use client";
import { useState } from "react";
import { useRouter } from "next/navigation";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Warehouse } from "@/lib/types";
import type { Bom, ProductionOrder } from "@/lib/phase10Types";
import { Alert, Button, Field, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function NewProductionOrderPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { data: boms } = useApi<Bom[]>(`${c.base}/manufacturing/boms?activeOnly=true`);
  const { data: warehouses } = useApi<Warehouse[]>(`${c.base}/warehouses`);
  const act = useAction();

  const [branchId, setBranchId] = useState(c.branches[0]?.id ?? "");
  const [bomId, setBomId] = useState("");
  const [sourceWarehouseId, setSourceWarehouseId] = useState("");
  const [targetWarehouseId, setTargetWarehouseId] = useState("");
  const [orderDate, setOrderDate] = useState(todayIso);
  const [plannedDate, setPlannedDate] = useState("");
  const [plannedQuantity, setPlannedQuantity] = useState("1");
  const [overheadCost, setOverheadCost] = useState("0");
  const [overheadAccountId, setOverheadAccountId] = useState("");
  const [notes, setNotes] = useState("");

  const expenseLedgers = c.accounts.filter((a) => !a.isGroup && a.isActive && (a.type === "Expense" || a.type === "Liability"));

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const res = await act.run(() => api<ProductionOrder>(`${c.base}/manufacturing/orders`, {
      method: "POST",
      headers: { "Idempotency-Key": crypto.randomUUID() },
      body: {
        branchId, bomId, sourceWarehouseId, targetWarehouseId, orderDate, plannedDate: plannedDate || null,
        plannedQuantity: Number(plannedQuantity) || 1, overheadCost: Number(overheadCost) || 0,
        overheadAccountId: overheadAccountId || null, notes: notes || null,
      },
    }));
    if (res) router.push(`${c.path}/production-orders/${res.id}`);
  };

  return (
    <div className="stack">
      <PageHeader title="New production order" subtitle="Create a work order from an active Bill of Materials" />
      {act.error && <Alert>{act.error}</Alert>}
      <form className="card" onSubmit={(e) => void submit(e)}>
        <div className="card-body stack">
          <div className="grid grid-2">
            <Field label="Branch" required>
              <select value={branchId} onChange={(e) => setBranchId(e.target.value)} required>
                {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
              </select>
            </Field>
            <Field label="Bill of Materials (BOM)" required>
              <select value={bomId} onChange={(e) => setBomId(e.target.value)} required>
                <option value="">{tl("Select BOM…")}</option>
                {(boms ?? []).map((b) => <option key={b.id} value={b.id}>{b.code}{" "}· {tl("{finishedName} (output {outputQuantity} {uom})", { finishedName: b.finishedName, outputQuantity: b.outputQuantity, uom: b.uom })}</option>)}
              </select>
            </Field>
            <Field label="Raw material warehouse (Source)" required>
              <select value={sourceWarehouseId} onChange={(e) => setSourceWarehouseId(e.target.value)} required>
                <option value="">{tl("Select warehouse…")}</option>
                {(warehouses ?? []).map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}
              </select>
            </Field>
            <Field label="Finished goods warehouse (Target)" required>
              <select value={targetWarehouseId} onChange={(e) => setTargetWarehouseId(e.target.value)} required>
                <option value="">{tl("Select warehouse…")}</option>
                {(warehouses ?? []).map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}
              </select>
            </Field>
            <Field label="Order date" required><input type="date" value={orderDate} onChange={(e) => setOrderDate(e.target.value)} required /></Field>
            <Field label="Planned completion date"><input type="date" value={plannedDate} onChange={(e) => setPlannedDate(e.target.value)} /></Field>
            <Field label="Planned quantity" required><input type="number" step="0.001" value={plannedQuantity} onChange={(e) => setPlannedQuantity(e.target.value)} required /></Field>
            <Field label="Manufacturing overhead (₹)"><input type="number" step="0.01" value={overheadCost} onChange={(e) => setOverheadCost(e.target.value)} /></Field>
            <Field label="Overhead recovery ledger (required when there is overhead)">
              <select value={overheadAccountId} onChange={(e) => setOverheadAccountId(e.target.value)}>
                <option value="">{tl("None")}</option>
                {expenseLedgers.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
              </select>
            </Field>
            <Field label="Notes"><input value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
          </div>
          <div className="row gap-sm">
            <Button type="submit" variant="primary" busy={act.busy}>{tl("Create draft order")}</Button>
          </div>
        </div>
      </form>
    </div>
  );
}
