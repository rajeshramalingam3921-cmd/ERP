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
import { rich, useT } from "@/lib/i18n";

const CLASS_TONE = { A: "bad", B: "warn", C: "neutral" } as const;

export default function CycleCountsPage() {
  const tl = useT();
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
    setPlan(null); setNotice(tl("Counting plan saved.")); await due.reload();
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
        <Field label="Show"><select aria-label={tl("Show")} value={onlyDue ? "due" : "all"} onChange={(e) => setOnlyDue(e.target.value === "due")}>
          <option value="due">{tl("Due items")}</option><option value="all">{tl("All items")}</option></select></Field>
      </div>
      {p && <div className="card">
        <div className="card-head"><h2>{tl("Counting plan ·")}{" "}{p.warehouseCode}</h2>
          {canAdjust && !plan && <Button onClick={() => setPlan({ daysA: String(p.daysA), daysB: String(p.daysB), daysC: String(p.daysC) })}>{tl("Change intervals")}</Button>}</div>
        {plan ? <div className="filters">
          {(["daysA", "daysB", "daysC"] as const).map((k) => <Field key={k} label={tl("Class {abc} every (days)", { abc: k.slice(-1) })}>
            <input type="number" min={1} max={3650} value={plan[k]} onChange={(e) => setPlan({ ...plan, [k]: e.target.value })} /></Field>)}
          <Button variant="primary" busy={act.busy} onClick={() => void savePlan()}>{tl("Save plan")}</Button><Button onClick={() => setPlan(null)}>{tl("Cancel")}</Button>
        </div> : <p>{rich(tl("Class A every {a} days · class B every {b} days · class C every {c} days"), { a: <b>{p.daysA}</b>, b: <b>{p.daysB}</b>, c: <b>{p.daysC}</b> })}{p.isDefault && <span className="muted">{" "}{tl("(default — not saved yet)")}</span>}</p>}
        <p className="small muted">{due.data && tl(due.data.method)}{due.data && due.data.skippedTrackedItems > 0 && tl(" {skippedTrackedItems} batch- or serial-tracked item(s) are not listed: count those with a stock adjustment, which records batches and serials.", { skippedTrackedItems: due.data.skippedTrackedItems })}</p>
      </div>}
      <div className="card">
        <div className="card-head"><h2>{onlyDue ? tl("Due for counting") : tl("Items in this warehouse")}</h2>
          {canAdjust && warehouseId && <span className="row wrap gap-sm">
            <label className="check"><input type="checkbox" checked={blind} onChange={(e) => setBlind(e.target.checked)} />{" "}{tl("Blind count (hide book quantity)")}</label>
            <Button variant="primary" busy={act.busy} disabled={!picked.size && !rows.some((r) => r.isDue && !r.onOpenSheet)} onClick={() => void create()}>
              {picked.size ? tl("Create count sheet ({size} items)", { size: picked.size }) : tl("Create count sheet for all due items")}</Button></span>}
        </div>
        {due.loading && !due.data ? <Loading /> : !warehouseId ? <Empty title="Choose a warehouse." /> : rows.length === 0 ? <Empty title={onlyDue ? tl("Nothing is due for counting on this date.") : tl("No stock items in this warehouse.")} /> :
          <div className="table-wrap"><table>
            <thead><tr>{canAdjust && <th />}<th>{tl("Item")}</th><th>{tl("Class")}</th><th className="num">{tl("Issued (12 months)")}</th><th className="num">{tl("On hand")}</th><th>{tl("Last counted")}</th><th>{tl("Next due")}</th><th /></tr></thead>
            <tbody>{rows.map((r) => (
              <tr key={r.itemId}>
                {canAdjust && <td><input type="checkbox" aria-label={tl("Count {itemCode}", { itemCode: r.itemCode })} disabled={r.onOpenSheet} checked={picked.has(r.itemId)}
                  onChange={(e) => { const s = new Set(picked); if (e.target.checked) s.add(r.itemId); else s.delete(r.itemId); setPicked(s); }} /></td>}
                <td><span className="mono">{r.itemCode}</span> · {r.itemName}</td>
                <td><Badge tone={CLASS_TONE[r.abcClass]}>{r.abcClass}</Badge></td>
                <td className="num">{money(r.issueValue12M)}</td><td className="num">{qtyFmt(r.onHand)} {r.unit}</td>
                <td>{r.lastCounted ? date(r.lastCounted) : <span className="muted">{tl("Never")}</span>}</td>
                <td>{r.isDue ? <Badge tone="warn">{tl("Due")}{" "}{date(r.nextDue)}</Badge> : date(r.nextDue)}</td>
                <td>{r.onOpenSheet && <Badge tone="info">{tl("On an open sheet")}</Badge>}</td>
              </tr>
            ))}</tbody>
          </table></div>}
      </div>
      <div className="card">
        <div className="card-head"><h2>{tl("Count sheets")}</h2></div>
        <Alert>{sheets.error}</Alert>
        {sheets.loading && !sheets.data ? <Loading /> : !sheets.data?.items.length ? <Empty title="No count sheets yet." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Warehouse")}</th><th>{tl("Status")}</th><th className="num">{tl("Counted")}</th><th className="num">{tl("Differences")}</th><th>{tl("Adjustment")}</th></tr></thead>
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
