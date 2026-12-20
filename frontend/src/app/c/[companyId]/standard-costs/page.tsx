"use client";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Bom, StandardCost, StandardCostStatus } from "@/lib/phase10Types";
import type { Item, Paged } from "@/lib/types";
import { Alert, Button, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";

const SOURCE_LABEL: Record<string, string> = {
  Standard: "Released standard", RollUp: "Rolled up from its BOM", MovingAverage: "Moving average on hand", LastReceipt: "Last receipt", Rate: "Rate", None: "No cost found",
};

/** Standard costs: roll up from BOM + routing, or enter by hand; a second person releases. Benchmarks only — stock stays at moving average. */
export default function StandardCostsPage() {
  const c = useCompany();
  const [status, setStatus] = useState<StandardCostStatus | "">("");
  const { data, error, loading, reload } = useApi<StandardCost[]>(`${c.base}/standard-costs${qs({ status: status || undefined })}`);
  const { data: items } = useApi<Paged<Item>>(`${c.base}/items?type=Stock&pageSize=200`);
  const { data: boms } = useApi<Bom[]>(`${c.base}/manufacturing/boms`);
  const [mode, setMode] = useState<"RollUp" | "Manual">("RollUp");
  const [itemId, setItemId] = useState("");
  const [bomId, setBomId] = useState("");
  const [effectiveFrom, setEffectiveFrom] = useState(todayIso());
  const [lotSize, setLotSize] = useState("1");
  const [material, setMaterial] = useState("");
  const [conversion, setConversion] = useState("0");
  const [overhead, setOverhead] = useState("0");
  const [notes, setNotes] = useState("");
  const [open, setOpen] = useState<string | null>(null);
  const act = useAction();
  const canPrepare = c.has("items.manage");
  const canRelease = c.has("inventory.approve");
  const valid = mode === "RollUp" ? parseDecimal(lotSize, 3) !== null
    : [material, conversion, overhead].every((v) => parseDecimal(v, 4) !== null);
  const itemBoms = (boms ?? []).filter((b) => b.finishedItemId === itemId && b.isActive);

  const create = () => void act.run(async () => {
    const s = mode === "RollUp"
      ? await api<StandardCost>(`${c.base}/standard-costs/roll-up`, { method: "POST",
        body: { itemId, bomId: bomId || null, effectiveFrom, lotSize: parseDecimal(lotSize, 3), notes: notes || null } })
      : await api<StandardCost>(`${c.base}/standard-costs`, { method: "POST",
        body: { itemId, effectiveFrom, materialCost: parseDecimal(material, 4), conversionCost: parseDecimal(conversion, 4), overheadCost: parseDecimal(overhead, 4), notes: notes || null } });
    setOpen(s.id);
    await reload();
  }, "Draft standard cost saved. Another person with approval rights releases it.");
  const action = (s: StandardCost, verb: "release" | "cancel") => void act.run(async () => {
    await api(`${c.base}/standard-costs/${s.id}/${verb}`, { method: "POST" });
    await reload();
  }, verb === "release" ? `Standard for ${s.itemCode} released.` : "Draft cancelled.");

  return (
    <>
      <PageHeader title="Standard costs" subtitle="Planned unit cost of each item, for variance analysis" />
      <p className="muted small">
        A roll-up costs the BOM&apos;s components (at their released standard, else rolled up from their own BOM, else the moving-average cost on hand, else the last
        receipt cost), adds routing time at each work centre&apos;s hourly rate (setup spread over the lot size) and the BOM&apos;s standard overhead. A standard is a
        benchmark: stock stays valued at moving average and nothing is posted. Another person with inventory approval releases it; a released standard is never
        changed — release a newer one from a later date.
      </p>
      {canPrepare && (
        <div className="card"><div className="card-body">
          <div className="form-grid">
            <Field label="Method"><select aria-label="Method" value={mode} onChange={(e) => setMode(e.target.value as typeof mode)}>
              <option value="RollUp">Roll up from BOM</option><option value="Manual">Enter by hand</option></select></Field>
            <Field label="Item"><select aria-label="Item" value={itemId} onChange={(e) => { setItemId(e.target.value); setBomId(""); }}>
              <option value="">Choose…</option>{(items?.items ?? []).map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}</select></Field>
            <Field label="Effective from"><input type="date" value={effectiveFrom} onChange={(e) => setEffectiveFrom(e.target.value)} /></Field>
            {mode === "RollUp" ? (
              <>
                <Field label="BOM" hint={itemBoms.length > 1 ? "This item has more than one active BOM" : undefined}>
                  <select aria-label="BOM" value={bomId} onChange={(e) => setBomId(e.target.value)}>
                    <option value="">{itemBoms.length === 1 ? `${itemBoms[0].code} (only active BOM)` : "Choose…"}</option>
                    {itemBoms.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</select></Field>
                <Field label="Lot size" hint="Spreads setup time"><input inputMode="decimal" value={lotSize} onChange={(e) => setLotSize(e.target.value)} /></Field>
              </>
            ) : (
              <>
                <Field label="Material cost"><input inputMode="decimal" value={material} onChange={(e) => setMaterial(e.target.value)} /></Field>
                <Field label="Conversion cost"><input inputMode="decimal" value={conversion} onChange={(e) => setConversion(e.target.value)} /></Field>
                <Field label="Overhead cost"><input inputMode="decimal" value={overhead} onChange={(e) => setOverhead(e.target.value)} /></Field>
              </>
            )}
            <Field label="Notes"><input value={notes} maxLength={1000} onChange={(e) => setNotes(e.target.value)} /></Field>
          </div>
          <Button variant="primary" busy={act.busy} disabled={!itemId || !valid} onClick={create}>{mode === "RollUp" ? "Roll up" : "Save draft"}</Button>
        </div></div>
      )}
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <div className="toolbar">
        <Field label="Status"><select aria-label="Status" value={status} onChange={(e) => setStatus(e.target.value as typeof status)}>
          <option value="">All</option><option value="Draft">Draft</option><option value="Released">Released</option><option value="Cancelled">Cancelled</option></select></Field>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table data-testid="standard-costs">
          <thead><tr><th>Item</th><th>From</th><th>Source</th><th className="num">Material</th><th className="num">Conversion</th><th className="num">Overhead</th>
            <th className="num">Total</th><th>Status</th><th></th></tr></thead>
          <tbody>{(data ?? []).length === 0 ? <tr><td colSpan={9} className="muted">No standard costs yet.</td></tr> : (data ?? []).flatMap((s) => [
            <tr key={s.id} data-testid={`std-${s.itemCode}-${s.status}`}>
              <td><button className="link" onClick={() => setOpen(open === s.id ? null : s.id)}><span className="mono">{s.itemCode}</span> {s.itemName}</button></td>
              <td>{date(s.effectiveFrom)}</td>
              <td>{s.source === "RollUp" ? `Roll-up${s.bomCode ? ` · ${s.bomCode}` : ""} · lot ${s.lotSize}` : "Manual"}</td>
              <td className="num">{money(s.materialCost)}</td><td className="num">{money(s.conversionCost)}</td><td className="num">{money(s.overheadCost)}</td>
              <td className="num"><strong>{money(s.totalCost)}</strong></td>
              <td><StatusBadge status={s.status} />{s.hasMissingCosts && s.status === "Draft" && <div className="text-bad small">Missing costs</div>}</td>
              <td className="actions">
                {s.status === "Draft" && canRelease && <Button variant="secondary" busy={act.busy} onClick={() => action(s, "release")}>Release</Button>}
                {s.status === "Draft" && canPrepare && <Button variant="ghost" busy={act.busy} onClick={() => action(s, "cancel")}>Cancel</Button>}
              </td>
            </tr>,
            open === s.id && s.lines.length > 0 && (
              <tr key={`${s.id}-lines`}><td colSpan={9}>
                <table className="nested" data-testid="std-lines">
                  <thead><tr><th>#</th><th>Element</th><th>Description</th><th className="num">Qty / minutes</th><th className="num">Unit cost</th><th className="num">Amount</th><th>Cost basis</th></tr></thead>
                  <tbody>{s.lines.map((l) => (
                    <tr key={l.lineNo}><td>{l.lineNo}</td><td>{l.kind}</td><td>{l.description}</td><td className="num">{l.quantity}</td>
                      <td className="num">{money(l.unitCost)}</td><td className="num">{money(l.amount)}</td>
                      <td className={l.costSource === "None" ? "text-bad" : ""}>{SOURCE_LABEL[l.costSource] ?? l.costSource}</td></tr>))}</tbody>
                </table>
              </td></tr>
            ),
          ])}</tbody>
        </table></div></div>
      )}
    </>
  );
}
