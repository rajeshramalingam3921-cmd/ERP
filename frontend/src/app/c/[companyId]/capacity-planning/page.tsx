"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api, download, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { WorkCentre } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT, rich } from "@/lib/i18n";

type CapacitySummary = {
  activeWorkCentres: number;
  scheduledOrders: number;
  onHoldOrders: number;
  overdueOrders: number;
  ordersWithoutRouting: number;
  overloadedBuckets: number;
  totalAvailableMinutes: number;
  totalLoadMinutes: number;
  overallUtilisationPercent: number | null;
};

type WorkCentreLoadRow = {
  workCentreId: string;
  code: string;
  name: string;
  capacityHoursPerDay: number;
  dailyCapacityMinutes: number;
  periodAvailableMinutes: number;
  scheduledMinutes: number;
  utilisationPercent: number | null;
  peakDayUtilisationPercent: number;
  overloadedDays: number;
  orderCount: number;
};

type ScheduledOrderSlot = {
  orderId: string;
  orderNumber: string | null;
  finishedItemCode: string;
  finishedItemName: string;
  status: string;
  onHold: boolean;
  scheduleDate: string;
  orderDate: string;
  plannedDate: string | null;
  plannedQuantity: number;
  completedQuantity: number;
  operationSequence: number;
  operationDescription: string;
  remainingMinutes: number;
  rescheduleCount: number;
  workCentreId: string;
  workCentreCode: string;
};

type CapacityBucket = {
  workCentreId: string;
  workCentreCode: string;
  date: string;
  availableMinutes: number;
  scheduledMinutes: number;
  utilisationPercent: number;
  isOverloaded: boolean;
  orders: ScheduledOrderSlot[];
};

type UnroutedOrderRow = {
  orderId: string;
  orderNumber: string | null;
  finishedItemCode: string;
  finishedItemName: string;
  status: string;
  onHold: boolean;
  scheduleDate: string;
  plannedQuantity: number;
};

type CapacityPlanReport = {
  from: string;
  to: string;
  includeDrafts: boolean;
  method: string;
  summary: CapacitySummary;
  workCentres: WorkCentreLoadRow[];
  dailyLoad: CapacityBucket[];
  schedule: ScheduledOrderSlot[];
  ordersWithoutRouting: UnroutedOrderRow[];
};

type RescheduleModalState = {
  orderId: string;
  orderLabel: string;
  itemLabel: string;
  orderDate: string;
  plannedDate: string;
  reason: string;
};

const ORDER_STATUS_TONE: Record<string, "neutral" | "info" | "warn" | "good" | "bad"> = {
  Draft: "neutral",
  PendingApproval: "warn",
  Released: "info",
  InProgress: "warn",
  Completed: "good",
  Cancelled: "bad",
};

const ORDER_STATUS_LABEL: Record<string, string> = {
  Draft: "Draft",
  PendingApproval: "Pending approval",
  Released: "Released",
  InProgress: "In progress",
  Completed: "Completed",
  Cancelled: "Cancelled",
};

function addDaysIso(days: number): string {
  const d = new Date();
  d.setDate(d.getDate() + days);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
}

function pctFmt(n: number | null | undefined): string {
  return n === null || n === undefined ? "—" : `${n.toFixed(1)}%`;
}

function hoursFmt(minutes: number): string {
  return `${qtyFmt(Math.round((minutes / 60) * 10) / 10)} h`;
}

function CapacityBar({ percent, overloaded }: { percent: number | null; overloaded?: boolean }) {
  const val = percent ?? 0;
  const width = Math.max(0, Math.min(100, val));
  const isOver = Boolean(overloaded) || val > 100;
  const color = isOver ? "var(--bad)" : val >= 85 ? "var(--warn)" : "var(--good)";
  return (
    <div style={{ display: "flex", alignItems: "center", gap: 8, minWidth: 150 }}>
      <div
        role="progressbar"
        aria-valuenow={Math.round(val)}
        aria-valuemin={0}
        aria-valuemax={100}
        style={{
          flex: 1,
          height: 8,
          borderRadius: 999,
          background: "var(--surface-2)",
          border: "1px solid var(--border)",
          overflow: "hidden",
        }}
      >
        <div
          style={{
            width: `${width}%`,
            height: "100%",
            background: color,
            borderRadius: 999,
            transition: "width .2s ease",
          }}
        />
      </div>
      <span className={`num small ${isOver ? "neg" : ""}`} style={{ minWidth: 46, fontWeight: isOver ? 650 : 500 }}>
        {pctFmt(percent)}
      </span>
    </div>
  );
}

export default function CapacityPlanningPage() {
  const tl = useT();
  const c = useCompany();
  const [from, setFrom] = useState(todayIso);
  const [to, setTo] = useState(() => addDaysIso(13));
  const [branchId, setBranchId] = useState("");
  const [workCentreId, setWorkCentreId] = useState("");
  const [includeDrafts, setIncludeDrafts] = useState(false);
  const [resched, setResched] = useState<RescheduleModalState | null>(null);

  const act = useAction();
  const exportAct = useAction();

  const { data: workCentres } = useApi<WorkCentre[]>(`${c.base}/manufacturing/work-centres`);
  const query = qs({
    from,
    to,
    branchId,
    workCentreId,
    includeDrafts: includeDrafts ? true : undefined,
  });
  const planPath = from && to ? `${c.base}/manufacturing/capacity-plan${query}` : null;
  const { data, error, loading, reload } = useApi<CapacityPlanReport>(planPath);

  const canReschedule = c.has("inventory.adjust");
  const activeWorkCentres = (workCentres ?? []).filter((w) => w.isActive);

  const exportCsv = () =>
    exportAct.run(async () => {
      const csvQuery = qs({
        from,
        to,
        branchId,
        workCentreId,
        includeDrafts: includeDrafts ? true : undefined,
        format: "csv",
      });
      await download(`${c.base}/manufacturing/capacity-plan${csvQuery}`, `capacity-plan_${from}_${to}.csv`);
    });

  const openReschedule = (slot: ScheduledOrderSlot) => {
    act.setError(null);
    setResched({
      orderId: slot.orderId,
      orderLabel: slot.orderNumber ?? "(Draft)",
      itemLabel: `${slot.finishedItemCode} · ${slot.finishedItemName}`,
      orderDate: slot.orderDate,
      plannedDate: slot.plannedDate ?? slot.scheduleDate,
      reason: "",
    });
  };

  const saveReschedule = () =>
    act.run(async () => {
      if (!resched) return;
      await api(`${c.base}/manufacturing/orders/${resched.orderId}/reschedule`, {
        method: "POST",
        body: { plannedDate: resched.plannedDate, reason: resched.reason.trim() },
      });
      setResched(null);
      await reload();
    }, tl("Production order rescheduled and capacity load updated."));

  return (
    <div className="stack">
      <PageHeader
        title="Capacity planning & production schedule"
        subtitle="Work-centre daily load versus available capacity from open production orders and BOM routings, with bottleneck alerts and order rescheduling."
        actions={
          <>
            <Link href={`${c.path}/work-centres`}><Button variant="ghost">{tl("Work centres")}</Button></Link>
            <Link href={`${c.path}/production-orders`}><Button variant="ghost">{tl("Production orders")}</Button></Link>
            <Button variant="secondary" disabled={!from || !to} busy={exportAct.busy} onClick={() => void exportCsv()}>
              {tl("Export CSV")}
            </Button>
          </>
        }
      />

      <div className="filters">
        <Field label="From">
          <input type="date" aria-label={tl("From date")} value={from} onChange={(e) => setFrom(e.target.value)} />
        </Field>
        <Field label="To">
          <input type="date" aria-label={tl("To date")} value={to} onChange={(e) => setTo(e.target.value)} />
        </Field>
        <Field label="Branch">
          <select aria-label={tl("Branch")} value={branchId} onChange={(e) => setBranchId(e.target.value)}>
            <option value="">{tl("All branches")}</option>
            {c.branches.map((b) => (
              <option key={b.id} value={b.id}>{b.code} · {b.name}</option>
            ))}
          </select>
        </Field>
        <Field label="Work centre">
          <select aria-label={tl("Work centre")} value={workCentreId} onChange={(e) => setWorkCentreId(e.target.value)}>
            <option value="">{tl("All active work centres")}</option>
            {activeWorkCentres.map((w) => (
              <option key={w.id} value={w.id}>{w.code} · {w.name}</option>
            ))}
          </select>
        </Field>
        <label className="check" style={{ paddingBottom: 8 }}>
          <input type="checkbox" checked={includeDrafts} onChange={(e) => setIncludeDrafts(e.target.checked)} />
          {tl("Include draft orders")}
        </label>
      </div>

      <Alert>{error}</Alert>
      <Alert>{exportAct.error}</Alert>
      {!resched && <Alert>{act.error}</Alert>}
      <Alert kind="success">{act.notice}</Alert>

      {loading && !data ? (
        <Loading label="Calculating work-centre capacity plan…" />
      ) : data && (
        <div className="stack">
          <div className="grid grid-4">
            <div className="stat card">
              <div className="stat-label">{tl("Active work centres / Utilisation")}</div>
              <div className="stat-value">
                {data.summary.activeWorkCentres} <span className="muted" style={{ fontSize: 16, fontWeight: 500 }}>· {pctFmt(data.summary.overallUtilisationPercent)}</span>
              </div>
              <div className="stat-sub">
                {tl("{totalLoadMinutes} scheduled of {totalAvailableMinutes} available", { totalLoadMinutes: hoursFmt(data.summary.totalLoadMinutes), totalAvailableMinutes: hoursFmt(data.summary.totalAvailableMinutes) })}
              </div>
            </div>

            <div className="stat card">
              <div className="stat-label">{tl("Overloaded work-centre days")}</div>
              <div className={`stat-value ${data.summary.overloadedBuckets > 0 ? "neg" : "pos"}`}>
                {data.summary.overloadedBuckets}
              </div>
              <div className="stat-sub">
                {data.summary.overloadedBuckets > 0
                  ? tl("Daily load exceeds available capacity")
                  : tl("All scheduled days within capacity")}
              </div>
            </div>

            <div className="stat card">
              <div className="stat-label">{tl("Scheduled / On-hold / Overdue")}</div>
              <div className="stat-value">
                {data.summary.scheduledOrders} / {data.summary.onHoldOrders} /{" "}
                <span className={data.summary.overdueOrders > 0 ? "neg" : undefined}>{data.summary.overdueOrders}</span>
              </div>
              <div className="stat-sub">
                {data.summary.overdueOrders > 0
                  ? tl("{overdueOrders} open order(s) scheduled before {from}", { overdueOrders: data.summary.overdueOrders, from: date(data.from) })
                  : tl("Horizon {from} – {to}", { from: date(data.from), to: date(data.to) })}
              </div>
            </div>

            <div className="stat card">
              <div className="stat-label">{tl("Orders without routing")}</div>
              <div
                className={`stat-value ${data.summary.ordersWithoutRouting === 0 ? "pos" : ""}`}
                style={data.summary.ordersWithoutRouting > 0 ? { color: "var(--warn)" } : undefined}
              >
                {data.summary.ordersWithoutRouting}
              </div>
              <div className="stat-sub">
                {data.summary.ordersWithoutRouting > 0
                  ? tl("Unscheduled until BOM routing is defined")
                  : tl("All open orders have BOM routings")}
              </div>
            </div>
          </div>

          <div className="card">
            <div className="card-head">
              <h2>{tl("Work-centre load summary")}</h2>
              {data.summary.overloadedBuckets > 0 && (
                <Badge tone="bad">{tl("{overloadedBuckets} overloaded day(s)", { overloadedBuckets: data.summary.overloadedBuckets })}</Badge>
              )}
            </div>
            {data.workCentres.length === 0 ? (
              <Empty title="No active work centres match the selected filter.">
                <Link href={`${c.path}/work-centres`}>{tl("Set up work centres")}</Link>
              </Empty>
            ) : (
              <>
                <div className="table-wrap">
                  <table>
                    <thead>
                      <tr>
                        <th>{tl("Work centre")}</th>
                        <th className="num">{tl("Daily capacity")}</th>
                        <th className="num">{tl("Period capacity")}</th>
                        <th className="num">{tl("Scheduled load")}</th>
                        <th>{tl("Period utilisation")}</th>
                        <th className="num">{tl("Peak day")}</th>
                        <th className="num">{tl("Overloaded days")}</th>
                        <th className="num">{tl("Orders")}</th>
                        <th>{tl("Status")}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {data.workCentres.map((w) => {
                        const periodOver = (w.utilisationPercent ?? 0) > 100;
                        const hasOverload = periodOver || w.overloadedDays > 0;
                        return (
                          <tr key={w.workCentreId}>
                            <td>
                              <span className="mono">{w.code}</span> · {w.name}
                            </td>
                            <td className="num">
                              {qtyFmt(w.capacityHoursPerDay)} h <span className="muted small">({qtyFmt(w.dailyCapacityMinutes)} m)</span>
                            </td>
                            <td className="num">{qtyFmt(w.periodAvailableMinutes)} m</td>
                            <td className="num"><strong>{qtyFmt(w.scheduledMinutes)} m</strong></td>
                            <td>
                              <CapacityBar percent={w.utilisationPercent} overloaded={periodOver} />
                            </td>
                            <td className={`num ${w.peakDayUtilisationPercent > 100 ? "neg" : ""}`}>
                              {pctFmt(w.peakDayUtilisationPercent)}
                            </td>
                            <td className={`num ${w.overloadedDays > 0 ? "neg" : ""}`}>{w.overloadedDays}</td>
                            <td className="num">{w.orderCount}</td>
                            <td>
                              {hasOverload ? (
                                <Badge tone="bad">{tl("Overloaded")}</Badge>
                              ) : (w.utilisationPercent ?? 0) >= 85 || w.peakDayUtilisationPercent >= 85 ? (
                                <Badge tone="warn">{tl("High load")}</Badge>
                              ) : w.scheduledMinutes > 0 ? (
                                <Badge tone="good">{tl("Within capacity")}</Badge>
                              ) : (
                                <Badge tone="neutral">{tl("Idle")}</Badge>
                              )}
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
                <div className="card-body">
                  <p className="small muted" style={{ margin: 0 }}>{tl(data.method)}</p>
                </div>
              </>
            )}
          </div>

          <div className="card">
            <div className="card-head">
              <h2>{tl("Daily capacity load & bottlenecks")}</h2>
              <span className="muted small">{tl("{count} active work-centre day(s)", { count: data.dailyLoad.length })}</span>
            </div>
            {data.dailyLoad.length === 0 ? (
              <Empty title="No scheduled work-centre load in this date range." />
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>{tl("Work centre")}</th>
                      <th>{tl("Date")}</th>
                      <th className="num">{tl("Available mins")}</th>
                      <th className="num">{tl("Scheduled mins")}</th>
                      <th>{tl("Utilisation")}</th>
                      <th>{tl("Status")}</th>
                      <th>{tl("Orders on slot")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.dailyLoad.map((b) => (
                      <tr key={`${b.workCentreId}-${b.date}`}>
                        <td className="mono">{b.workCentreCode}</td>
                        <td>{date(b.date)}</td>
                        <td className="num">{qtyFmt(b.availableMinutes)}</td>
                        <td className={`num ${b.isOverloaded ? "neg" : ""}`}><strong>{qtyFmt(b.scheduledMinutes)}</strong></td>
                        <td>
                          <CapacityBar percent={b.utilisationPercent} overloaded={b.isOverloaded} />
                        </td>
                        <td>
                          {b.isOverloaded ? (
                            <Badge tone="bad">{tl("Overloaded")}</Badge>
                          ) : b.utilisationPercent >= 85 ? (
                            <Badge tone="warn">{tl("High load")}</Badge>
                          ) : (
                            <Badge tone="good">{tl("Within capacity")}</Badge>
                          )}
                        </td>
                        <td>
                          <div className="row wrap gap-sm">
                            {b.orders.map((o) => (
                              <span key={`${o.orderId}-${o.operationSequence}`} className="small">
                                <Link className="mono" href={`${c.path}/production-orders/${o.orderId}`}>
                                  {o.orderNumber ?? tl("(Draft)")}
                                </Link>{" "}
                                <span className="muted">
                                  {tl("Op {operationSequence} ({remainingMinutes}m)", { operationSequence: o.operationSequence, remainingMinutes: qtyFmt(o.remainingMinutes) })}
                                </span>
                                {o.onHold && <> <Badge tone="warn">{tl("On hold")}</Badge></>}
                              </span>
                            ))}
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>

          <div className="card">
            <div className="card-head">
              <h2>{tl("Production schedule board")}</h2>
              <Link href={`${c.path}/production-orders`} className="small">{tl("All production orders →")}</Link>
            </div>
            {data.schedule.length === 0 ? (
              <Empty title="No routed production orders scheduled in this window.">
                <Link href={`${c.path}/production-orders`}>{tl("Review production orders")}</Link>
              </Empty>
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>{tl("Schedule date")}</th>
                      <th>{tl("Order #")}</th>
                      <th>{tl("Finished item")}</th>
                      <th>{tl("Work centre")}</th>
                      <th>{tl("Operation")}</th>
                      <th className="num">{tl("Qty (done / plan)")}</th>
                      <th className="num">{tl("Remaining mins")}</th>
                      <th>{tl("Status")}</th>
                      <th className="num">{tl("Reschedules")}</th>
                      {canReschedule && <th />}
                    </tr>
                  </thead>
                  <tbody>
                    {data.schedule.map((s) => (
                      <tr key={`${s.orderId}-${s.operationSequence}`}>
                        <td>
                          {date(s.scheduleDate)}
                          {!s.plannedDate && <div className="small muted">{tl("Order date")}</div>}
                        </td>
                        <td className="mono">
                          <Link href={`${c.path}/production-orders/${s.orderId}`}>{s.orderNumber ?? tl("(Draft)")}</Link>
                        </td>
                        <td>
                          <strong>{s.finishedItemCode}</strong> · {s.finishedItemName}
                        </td>
                        <td className="mono">{s.workCentreCode}</td>
                        <td>
                          <span className="mono">#{s.operationSequence}</span> · {s.operationDescription}
                        </td>
                        <td className="num">
                          {qtyFmt(s.completedQuantity)} / {qtyFmt(s.plannedQuantity)}
                        </td>
                        <td className="num"><strong>{qtyFmt(s.remainingMinutes)}</strong></td>
                        <td>
                          <Badge tone={ORDER_STATUS_TONE[s.status] ?? "neutral"}>
                            {ORDER_STATUS_LABEL[s.status] ?? s.status}
                          </Badge>
                          {s.onHold && <> <Badge tone="warn">{tl("On hold")}</Badge></>}
                        </td>
                        <td className="num">{s.rescheduleCount > 0 ? `${s.rescheduleCount}×` : "—"}</td>
                        {canReschedule && (
                          <td>
                            <Button variant="ghost" onClick={() => openReschedule(s)}>
                              {tl("Reschedule")}
                            </Button>
                          </td>
                        )}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>

          {data.ordersWithoutRouting.length > 0 && (
            <div className="card">
              <div className="card-head">
                <h2>{tl("Orders without routing ({count})", { count: data.ordersWithoutRouting.length })}</h2>
                <Link href={`${c.path}/boms`}><Button variant="secondary">{tl("Add BOM routings")}</Button></Link>
              </div>
              <div className="card-body" style={{ paddingBottom: 0 }}>
                <Alert kind="warning">
                  {rich(tl("These open production orders use BOMs with no routing operations, so their work-centre load is not included in the capacity plan above. Add routing operations on {link} to schedule them."), { link: <Link href={`${c.path}/boms`}>{tl("Bills of Materials")}</Link> })}
                </Alert>
              </div>
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>{tl("Order #")}</th>
                      <th>{tl("Schedule date")}</th>
                      <th>{tl("Finished item")}</th>
                      <th className="num">{tl("Planned qty")}</th>
                      <th>{tl("Status")}</th>
                      <th />
                    </tr>
                  </thead>
                  <tbody>
                    {data.ordersWithoutRouting.map((u) => (
                      <tr key={u.orderId}>
                        <td className="mono">
                          <Link href={`${c.path}/production-orders/${u.orderId}`}>{u.orderNumber ?? tl("(Draft)")}</Link>
                        </td>
                        <td>{date(u.scheduleDate)}</td>
                        <td>
                          <strong>{u.finishedItemCode}</strong> · {u.finishedItemName}
                        </td>
                        <td className="num">{qtyFmt(u.plannedQuantity)}</td>
                        <td>
                          <Badge tone={ORDER_STATUS_TONE[u.status] ?? "neutral"}>
                            {ORDER_STATUS_LABEL[u.status] ?? u.status}
                          </Badge>
                          {u.onHold && <> <Badge tone="warn">{tl("On hold")}</Badge></>}
                        </td>
                        <td>
                          <Link href={`${c.path}/boms`} className="small">{tl("Set routing →")}</Link>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          )}
        </div>
      )}

      <Modal
        title="Reschedule production order"
        open={resched !== null}
        onClose={() => setResched(null)}
        footer={
          <>
            <Button onClick={() => setResched(null)}>{tl("Cancel")}</Button>
            <Button
              variant="primary"
              busy={act.busy}
              disabled={!resched?.plannedDate || !resched?.reason.trim()}
              onClick={() => void saveReschedule()}
            >
              {tl("Save new date")}
            </Button>
          </>
        }
      >
        {resched && (
          <div className="stack">
            <Alert>{act.error}</Alert>
            <p className="muted" style={{ margin: 0 }}>
              {rich(tl("Order {orderLabel}"), { orderLabel: <strong className="mono">{resched.orderLabel}</strong> })}{" "}· {resched.itemLabel}
            </p>
            <div className="form-grid">
              <Field label="New planned date" required hint={tl("On or after order date ({orderDate})", { orderDate: date(resched.orderDate) })}>
                <input
                  type="date"
                  aria-label={tl("New planned date")}
                  min={resched.orderDate}
                  value={resched.plannedDate}
                  onChange={(e) => setResched({ ...resched, plannedDate: e.target.value })}
                />
              </Field>
              <Field label="Reason" required wide>
                <input
                  aria-label={tl("Reschedule reason")}
                  maxLength={500}
                  placeholder={tl("e.g. Level work-centre overload to next available day")}
                  value={resched.reason}
                  onChange={(e) => setResched({ ...resched, reason: e.target.value })}
                />
              </Field>
            </div>
          </div>
        )}
      </Modal>
    </div>
  );
}
