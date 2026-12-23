"use client";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Bom, StandardCost, StandardCostStatus } from "@/lib/phase10Types";
import type { Item, Paged } from "@/lib/types";
import { Alert, Button, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

const SOURCE_LABEL: Record<string, string> = {
  Standard: "Released standard", RollUp: "Rolled up from its BOM", MovingAverage: "Moving average on hand", LastReceipt: "Last receipt", Rate: "Rate", None: "No cost found",
};

/** Standard costs: roll up from BOM + routing, or enter by hand; a second person releases. Benchmarks only — stock stays at moving average. */
export default function StandardCostsPage() {
  const tl = useT();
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
  }, tl("Draft standard cost saved. Another person with approval rights releases it."));
  const action = (s: StandardCost, verb: "release" | "cancel") => void act.run(async () => {
    await api(`${c.base}/standard-costs/${s.id}/${verb}`, { method: "POST" });
    await reload();
  }, verb === "release" ? tl("Standard for {itemCode} released.", { itemCode: s.itemCode }) : tl("Draft cancelled."));

  return (
    <>
      <PageHeader title="Standard costs" subtitle="Planned unit cost of each item, for variance analysis" />
      <p className="muted small">
        {tl("A roll-up costs the BOM's components (at their released standard, else rolled up from their own BOM, else the moving-average cost on hand, else the last receipt cost), adds routing time at each work centre's hourly rate (setup spread over the lot size) and the BOM's standard overhead. A standard is a benchmark: stock stays valued at moving average and nothing is posted. Another person with inventory approval releases it; a released standard is never changed — release a newer one from a later date.")}
      </p>
      {canPrepare && (
        <div className="card"><div className="card-body">
          <div className="form-grid">
            <Field label="Method"><select aria-label={tl("Method")} value={mode} onChange={(e) => setMode(e.target.value as typeof mode)}>
              <option value="RollUp">{tl("Roll up from BOM")}</option><option value="Manual">{tl("Enter by hand")}</option></select></Field>
            <Field label="Item"><select aria-label={tl("Item")} value={itemId} onChange={(e) => { setItemId(e.target.value); setBomId(""); }}>
              <option value="">{tl("Choose…")}</option>{(items?.items ?? []).map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}</select></Field>
            <Field label="Effective from"><input type="date" value={effectiveFrom} onChange={(e) => setEffectiveFrom(e.target.value)} /></Field>
            {mode === "RollUp" ? (
              <>
                <Field label="BOM" hint={itemBoms.length > 1 ? tl("This item has more than one active BOM") : undefined}>
                  <select aria-label={tl("BOM")} value={bomId} onChange={(e) => setBomId(e.target.value)}>
                    <option value="">{itemBoms.length === 1 ? tl("{code} (only active BOM)", { code: itemBoms[0].code }) : tl("Choose…")}</option>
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
          <Button variant="primary" busy={act.busy} disabled={!itemId || !valid} onClick={create}>{mode === "RollUp" ? tl("Roll up") : tl("Save draft")}</Button>
        </div></div>
      )}
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <div className="toolbar">
        <Field label="Status"><select aria-label={tl("Status")} value={status} onChange={(e) => setStatus(e.target.value as typeof status)}>
          <option value="">{tl("All")}</option><option value="Draft">{tl("Draft")}</option><option value="Released">{tl("Released")}</option><option value="Cancelled">{tl("Cancelled")}</option></select></Field>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table data-testid="standard-costs">
          <thead><tr><th>{tl("Item")}</th><th>{tl("From")}</th><th>{tl("Source")}</th><th className="num">{tl("Material")}</th><th className="num">{tl("Conversion")}</th><th className="num">{tl("Overhead")}</th>
            <th className="num">{tl("Total")}</th><th>{tl("Status")}</th><th></th></tr></thead>
          <tbody>{(data ?? []).length === 0 ? <tr><td colSpan={9} className="muted">{tl("No standard costs yet.")}</td></tr> : (data ?? []).flatMap((s) => [
            <tr key={s.id} data-testid={`std-${s.itemCode}-${s.status}`}>
              <td><button className="link" onClick={() => setOpen(open === s.id ? null : s.id)}><span className="mono">{s.itemCode}</span> {s.itemName}</button></td>
              <td>{date(s.effectiveFrom)}</td>
              <td>{s.source === "RollUp" ? `${tl("Roll-up")}${s.bomCode ? ` · ${s.bomCode}` : ""} · ${tl("lot {size}", { size: s.lotSize })}` : tl("Manual")}</td>
              <td className="num">{money(s.materialCost)}</td><td className="num">{money(s.conversionCost)}</td><td className="num">{money(s.overheadCost)}</td>
              <td className="num"><strong>{money(s.totalCost)}</strong></td>
              <td><StatusBadge status={s.status} />{s.hasMissingCosts && s.status === "Draft" && <div className="text-bad small">{tl("Missing costs")}</div>}</td>
              <td className="actions">
                {s.status === "Draft" && canRelease && <Button variant="secondary" busy={act.busy} onClick={() => action(s, "release")}>{tl("Release")}</Button>}
                {s.status === "Draft" && canPrepare && <Button variant="ghost" busy={act.busy} onClick={() => action(s, "cancel")}>{tl("Cancel")}</Button>}
              </td>
            </tr>,
            open === s.id && s.lines.length > 0 && (
              <tr key={`${s.id}-lines`}><td colSpan={9}>
                <table className="nested" data-testid="std-lines">
                  <thead><tr><th>#</th><th>{tl("Element")}</th><th>{tl("Description")}</th><th className="num">{tl("Qty / minutes")}</th><th className="num">{tl("Unit cost")}</th><th className="num">{tl("Amount")}</th><th>{tl("Cost basis")}</th></tr></thead>
                  <tbody>{s.lines.map((l) => (
                    <tr key={l.lineNo}><td>{l.lineNo}</td><td>{tl(l.kind)}</td><td>{l.description}</td><td className="num">{l.quantity}</td>
                      <td className="num">{money(l.unitCost)}</td><td className="num">{money(l.amount)}</td>
                      <td className={l.costSource === "None" ? "text-bad" : ""}>{tl(SOURCE_LABEL[l.costSource] ?? l.costSource)}</td></tr>))}</tbody>
                </table>
              </td></tr>
            ),
          ])}</tbody>
        </table></div></div>
      )}
    </>
  );
}
