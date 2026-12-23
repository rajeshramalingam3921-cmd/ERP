"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import { COUNT_STATUS, type CycleCount, type CycleCountDueList, type CycleCountPlan } from "@/lib/enterpriseP3Types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, Pagination } from "@/components/ui";
import { defaultWarehouseId, useWarehouses, WarehouseSelect } from "@/components/inventory";

const CLASS_TONE = { A: "bad", B: "warn", C: "neutral" } as const;

export default function CycleCountsPage() {
  const c = useCompany();
  const router = useRouter();
  const { warehouses } = useWarehouses();
  const [warehouseId, setWarehouseId] = useState("");
  const [asOf, setAsOf] = useState(todayIso());
  const [onlyDue, setOnlyDue] = useState(true);
  const [picked, setPicked] = useState<Set<string>>(new Set());
  const [blind, setBlind] = useState(true);
  const [plan, setPlan] = useState<{ daysA: string; daysB: string; daysC: string } | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [page, setPage] = useState(1);
  const act = useAction();
  const canAdjust = c.has("inventory.adjust");

  useEffect(() => { if (!warehouseId && warehouses.length) setWarehouseId(defaultWarehouseId(warehouses)); }, [warehouses, warehouseId]);
  useEffect(() => { setPicked(new Set()); setPlan(null); }, [warehouseId, asOf]);
  const due = useApi<CycleCountDueList>(warehouseId && asOf ? `${c.base}/cycle-counts/due${qs({ warehouseId, asOf })}` : null);
  const sheets = useApi<Paged<CycleCount>>(`${c.base}/cycle-counts${qs({ warehouseId, page, pageSize: 20 })}`);
  const rows = (due.data?.items ?? []).filter((r) => !onlyDue || r.isDue);
  const p = due.data?.plan;

  const savePlan = () => act.run(async () => {
    if (!plan) return;
    await api<CycleCountPlan>(`${c.base}/cycle-counts/plans/${warehouseId}`, { method: "PUT",
      body: { daysA: Number(plan.daysA), daysB: Number(plan.daysB), daysC: Number(plan.daysC), isActive: true } });
    setPlan(null); setNotice("Counting plan saved."); await due.reload();
  });
  const create = () => act.run(async () => {
    const sheet = await api<CycleCount>(`${c.base}/cycle-counts`, { method: "POST", headers: { "Idempotency-Key": newIdempotencyKey() },
      body: { warehouseId, countDate: asOf, blind, itemIds: picked.size ? [...picked] : null } });
    router.push(`${c.path}/cycle-counts/${sheet.id}`);
  });

  return (
    <>
      <PageHeader title="Cycle counting" subtitle="Count a few items often instead of everything once a year. Items are ranked A/B/C by what leaves the warehouse." />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error ?? due.error}</Alert>
      <div className="filters">
        <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} />
        <Field label="Count date"><input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>
        <Field label="Show"><select aria-label="Show" value={onlyDue ? "due" : "all"} onChange={(e) => setOnlyDue(e.target.value === "due")}>
          <option value="due">Due items</option><option value="all">All items</option></select></Field>
      </div>
      {p && <div className="card">
        <div className="card-head"><h2>Counting plan · {p.warehouseCode}</h2>
          {canAdjust && !plan && <Button onClick={() => setPlan({ daysA: String(p.daysA), daysB: String(p.daysB), daysC: String(p.daysC) })}>Change intervals</Button>}</div>
        {plan ? <div className="filters">
          {(["daysA", "daysB", "daysC"] as const).map((k) => <Field key={k} label={`Class ${k.slice(-1)} every (days)`}>
            <input type="number" min={1} max={3650} value={plan[k]} onChange={(e) => setPlan({ ...plan, [k]: e.target.value })} /></Field>)}
          <Button variant="primary" busy={act.busy} onClick={() => void savePlan()}>Save plan</Button><Button onClick={() => setPlan(null)}>Cancel</Button>
        </div> : <p>Class A every <b>{p.daysA}</b> days · class B every <b>{p.daysB}</b> days · class C every <b>{p.daysC}</b> days{p.isDefault && <span className="muted"> (default — not saved yet)</span>}</p>}
        <p className="small muted">{due.data?.method}{due.data && due.data.skippedTrackedItems > 0 && ` ${due.data.skippedTrackedItems} batch- or serial-tracked item(s) are not listed: count those with a stock adjustment, which records batches and serials.`}</p>
      </div>}
      <div className="card">
        <div className="card-head"><h2>{onlyDue ? "Due for counting" : "Items in this warehouse"}</h2>
          {canAdjust && warehouseId && <span className="row gap-sm">
            <label className="check"><input type="checkbox" checked={blind} onChange={(e) => setBlind(e.target.checked)} /> Blind count (hide book quantity)</label>
            <Button variant="primary" busy={act.busy} disabled={!picked.size && !rows.some((r) => r.isDue && !r.onOpenSheet)} onClick={() => void create()}>
              {picked.size ? `Create count sheet (${picked.size} items)` : "Create count sheet for all due items"}</Button></span>}
        </div>
        {due.loading && !due.data ? <Loading /> : !warehouseId ? <Empty title="Choose a warehouse." /> : rows.length === 0 ? <Empty title={onlyDue ? "Nothing is due for counting on this date." : "No stock items in this warehouse."} /> :
          <div className="table-wrap"><table>
            <thead><tr>{canAdjust && <th />}<th>Item</th><th>Class</th><th className="num">Issued (12 months)</th><th className="num">On hand</th><th>Last counted</th><th>Next due</th><th /></tr></thead>
            <tbody>{rows.map((r) => (
              <tr key={r.itemId}>
                {canAdjust && <td><input type="checkbox" aria-label={`Count ${r.itemCode}`} disabled={r.onOpenSheet} checked={picked.has(r.itemId)}
                  onChange={(e) => { const s = new Set(picked); if (e.target.checked) s.add(r.itemId); else s.delete(r.itemId); setPicked(s); }} /></td>}
                <td><span className="mono">{r.itemCode}</span> · {r.itemName}</td>
                <td><Badge tone={CLASS_TONE[r.abcClass]}>{r.abcClass}</Badge></td>
                <td className="num">{money(r.issueValue12M)}</td><td className="num">{qtyFmt(r.onHand)} {r.unit}</td>
                <td>{r.lastCounted ? date(r.lastCounted) : <span className="muted">Never</span>}</td>
                <td>{r.isDue ? <Badge tone="warn">Due {date(r.nextDue)}</Badge> : date(r.nextDue)}</td>
                <td>{r.onOpenSheet && <Badge tone="info">On an open sheet</Badge>}</td>
              </tr>
            ))}</tbody>
          </table></div>}
      </div>
      <div className="card">
        <div className="card-head"><h2>Count sheets</h2></div>
        <Alert>{sheets.error}</Alert>
        {sheets.loading && !sheets.data ? <Loading /> : !sheets.data?.items.length ? <Empty title="No count sheets yet." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>Date</th><th>Number</th><th>Warehouse</th><th>Status</th><th className="num">Counted</th><th className="num">Differences</th><th>Adjustment</th></tr></thead>
            <tbody>{sheets.data.items.map((s) => (
              <tr key={s.id} className="clickable" onClick={() => router.push(`${c.path}/cycle-counts/${s.id}`)}>
                <td>{date(s.countDate)}</td>
                <td className="mono"><Link href={`${c.path}/cycle-counts/${s.id}`} onClick={(e) => e.stopPropagation()}>{s.number}</Link></td>
                <td>{s.warehouseCode}</td><td><Badge tone={COUNT_STATUS[s.status].tone}>{COUNT_STATUS[s.status].label}</Badge></td>
                <td className="num">{s.countedLines} / {s.lineCount}</td><td className="num">{s.status === "Open" && s.blind ? "—" : s.varianceLines}</td>
                <td>{s.adjustmentNumber ? <>{s.adjustmentNumber} · {s.adjustmentStatus}</> : ""}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={sheets.data.page} pageSize={sheets.data.pageSize} total={sheets.data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
