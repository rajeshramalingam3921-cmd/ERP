"use client";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction, useApi } from "@/lib/hooks";
import type { CharacteristicInput, InspectionPlan } from "@/lib/enterpriseP4Types";
import { Alert, Button, Field, Loading, PageHeader } from "@/components/ui";
import { AqlCalculator } from "@/components/AqlCalculator";
import { useItems } from "@/components/inventory";
import { useT } from "@/lib/i18n";

type Row = { name: string; kind: "Measured" | "PassFail"; lower: string; upper: string; unit: string };
const toRow = (c: CharacteristicInput): Row => ({ name: c.name, kind: c.kind, lower: c.lowerLimit?.toString() ?? "", upper: c.upperLimit?.toString() ?? "", unit: c.unit ?? "" });

export default function InspectionPlansPage() {
  const tl = useT();
  const c = useCompany();
  const { items } = useItems();
  const [itemId, setItemId] = useState("");
  const { data, error, loading } = useApi<InspectionPlan>(itemId ? `${c.base}/quality/plans/${itemId}` : null);
  const [rows, setRows] = useState<Row[]>([]);
  const act = useAction();
  const can = c.has("quality.manage");
  useEffect(() => { setRows(data ? data.characteristics.map(toRow) : []); }, [data]);
  const set = (i: number, p: Partial<Row>) => setRows(rows.map((r, j) => (j === i ? { ...r, ...p } : r)));
  const save = () => act.run(async () => {
    await api(`${c.base}/quality/plans/${itemId}`, { method: "PUT", body: { characteristics: rows.map((r) => ({ name: r.name, kind: r.kind,
      lowerLimit: r.kind === "Measured" && r.lower.trim() ? Number(r.lower) : null, upperLimit: r.kind === "Measured" && r.upper.trim() ? Number(r.upper) : null, unit: r.unit || null })) } });
  }, tl("Inspection plan saved."));
  return (
    <div className="stack">
      <PageHeader title="Inspection plans" subtitle="What to check on each item. New inspection lots copy the item's plan." />
      <div className="filters"><Field label="Item"><select aria-label={tl("Item")} value={itemId} onChange={(e) => setItemId(e.target.value)}><option value="">{tl("Select item…")}</option>
        {items.map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}</select></Field></div>
      <Alert>{error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {itemId && (loading && !data ? <Loading /> : <div className="card">
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Characteristic")}</th><th>{tl("Kind")}</th><th className="num">{tl("Lower limit")}</th><th className="num">{tl("Upper limit")}</th><th>{tl("Unit")}</th><th /></tr></thead>
          <tbody>{rows.map((r, i) => (
            <tr key={i}>
              <td><input aria-label={tl("Characteristic {n} name", { n: i + 1 })} value={r.name} disabled={!can} onChange={(e) => set(i, { name: e.target.value })} /></td>
              <td><select aria-label={tl("Characteristic {n} kind", { n: i + 1 })} value={r.kind} disabled={!can} onChange={(e) => set(i, { kind: e.target.value as Row["kind"] })}>
                <option value="Measured">{tl("Measured")}</option><option value="PassFail">{tl("Pass / fail")}</option></select></td>
              <td><input aria-label={tl("Characteristic {n} lower limit", { n: i + 1 })} className="num" value={r.lower} disabled={!can || r.kind !== "Measured"} onChange={(e) => set(i, { lower: e.target.value })} /></td>
              <td><input aria-label={tl("Characteristic {n} upper limit", { n: i + 1 })} className="num" value={r.upper} disabled={!can || r.kind !== "Measured"} onChange={(e) => set(i, { upper: e.target.value })} /></td>
              <td><input aria-label={tl("Characteristic {n} unit", { n: i + 1 })} value={r.unit} disabled={!can || r.kind !== "Measured"} onChange={(e) => set(i, { unit: e.target.value })} /></td>
              <td>{can && <Button variant="ghost" onClick={() => setRows(rows.filter((_, j) => j !== i))}>{tl("Remove")}</Button>}</td>
            </tr>))}</tbody>
        </table></div>
        {rows.length === 0 && <p className="muted">{tl("No characteristics yet.")}</p>}
        {can && <div className="card-body row gap-sm"><Button onClick={() => setRows([...rows, { name: "", kind: "Measured", lower: "", upper: "", unit: "" }])}>{tl("Add characteristic")}</Button>
          <Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save plan")}</Button></div>}
      </div>)}
      <AqlCalculator />
    </div>
  );
}
