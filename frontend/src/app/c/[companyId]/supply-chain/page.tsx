"use client";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { parseDecimal, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { monthShort, type DemandReport, type DemandRow, type ForecastMethod } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";

type Form = { row: DemandRow; lead: string; method: "Fixed" | "DaysOfDemand"; qty: string; days: string };

export default function SupplyChainPage() {
  const c = useCompany();
  const [history, setHistory] = useState("12");
  const [method, setMethod] = useState<ForecastMethod>("MovingAverage3");
  const { data, error, loading, reload } = useApi<DemandReport>(`${c.base}/supply-chain/demand${qs({ historyMonths: history, horizonMonths: 3, method })}`);
  const [form, setForm] = useState<Form | null>(null);
  const act = useAction();
  const can = c.has("items.manage");
  const save = () => act.run(async () => {
    if (!form) return;
    const qty = parseDecimal(form.qty || "0", 3);
    if (qty === null) { act.setError("Safety quantity: at most 3 decimals."); return; }
    await api(`${c.base}/supply-chain/items/${form.row.itemId}/planning`, { method: "PUT",
      body: { leadTimeDays: Number(form.lead) || 0, safetyMethod: form.method, safetyQuantity: qty, safetyDays: Number(form.days) || 0 } });
    setForm(null); await reload();
  }, "Planning saved.");
  const apply = (r: DemandRow) => act.run(async () => {
    await api(`${c.base}/supply-chain/items/${r.itemId}/apply-reorder-point${qs({ historyMonths: history })}`, { method: "POST" });
    await reload();
  }, `Reorder level of ${r.code} updated.`);
  return (
    <>
      <PageHeader title="Demand planning" subtitle="Sales demand per item, a forecast for the next 3 months, safety stock and reorder points. Nothing is ordered automatically." />
      <div className="filters">
        <Field label="History"><select aria-label="History" value={history} onChange={(e) => setHistory(e.target.value)}>
          <option value="6">6 months</option><option value="12">12 months</option><option value="24">24 months</option></select></Field>
        <Field label="Forecast method"><select aria-label="Forecast method" value={method} onChange={(e) => setMethod(e.target.value as ForecastMethod)}>
          <option value="MovingAverage3">3-month moving average</option><option value="LinearTrend">Linear trend</option></select></Field>
      </div>
      <Alert>{error ?? (form ? null : act.error)}</Alert><Alert kind="success">{act.notice}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.items.length ? <Empty title="No sales demand or planned items yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>Item</th><th>Last 3 months</th><th>Forecast</th><th className="num">Per day</th><th className="num">On hand</th><th className="num">On order</th>
            <th className="num">Cover (months)</th><th className="num">Safety stock</th><th className="num">Reorder point</th><th className="num">Reorder level</th><th /></tr></thead>
          <tbody>{data.items.map((r) => (
            <tr key={r.itemId}><td>{r.code} · {r.name}</td>
              <td className="small">{r.history.slice(-3).map((h) => `${monthShort(h.month)} ${qtyFmt(h.quantity)}`).join(" · ")}</td>
              <td className="small">{r.forecast.map((f) => `${monthShort(f.month)} ${qtyFmt(f.quantity)}`).join(" · ")}</td>
              <td className="num">{qtyFmt(r.averageDaily)}</td><td className="num">{qtyFmt(r.onHand)}</td><td className="num">{qtyFmt(r.openPurchase)}</td>
              <td className="num">{r.monthsOfCover ?? "—"}</td><td className="num">{r.safetyStock === null ? "—" : qtyFmt(r.safetyStock)}</td>
              <td className="num">{r.reorderPoint === null ? <span className="muted">Not planned</span> : <>{qtyFmt(r.reorderPoint)}{r.belowReorderPoint && <> <Badge tone="bad">Below</Badge></>}</>}</td>
              <td className="num">{qtyFmt(r.currentReorderLevel)}</td>
              <td className="row gap-sm">{can && <Button variant="ghost" onClick={() => setForm({ row: r, lead: String(r.profile?.leadTimeDays ?? 7), method: r.profile?.safetyMethod ?? "DaysOfDemand",
                qty: String(r.profile?.safetyQuantity ?? 0), days: String(r.profile?.safetyDays ?? 7) })}>Planning</Button>}
                {can && r.reorderPoint !== null && r.reorderPoint !== r.currentReorderLevel && <Button variant="ghost" busy={act.busy} onClick={() => void apply(r)}>Apply reorder point</Button>}</td></tr>
          ))}</tbody>
        </table></div>}
        {data && <p className="small muted">{data.explanation}</p>}
      </div>
      <Modal title={form ? `Planning · ${form.row.code}` : ""} open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>Cancel</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>Save</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Planned lead time (days)"><input inputMode="numeric" value={form.lead} onChange={(e) => setForm({ ...form, lead: e.target.value })} /></Field>
          <Field label="Safety stock"><select aria-label="Safety stock" value={form.method} onChange={(e) => setForm({ ...form, method: e.target.value as Form["method"] })}>
            <option value="DaysOfDemand">Days of average demand</option><option value="Fixed">Fixed quantity</option></select></Field>
          {form.method === "Fixed"
            ? <Field label={`Safety quantity (${form.row.unit})`}><input inputMode="decimal" value={form.qty} onChange={(e) => setForm({ ...form, qty: e.target.value })} /></Field>
            : <Field label="Safety days"><input inputMode="numeric" value={form.days} onChange={(e) => setForm({ ...form, days: e.target.value })} /></Field>}
        </div>}
      </Modal>
    </>
  );
}
