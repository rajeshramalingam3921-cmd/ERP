"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { SlowMovingReport } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { useWarehouses, WarehouseSelect } from "@/components/inventory";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

const CLASS = { NonMoving: <Badge tone="bad">Non-moving</Badge>, SlowMoving: <Badge tone="warn">Slow-moving</Badge>, Moving: <Badge tone="good">Moving</Badge> };

export default function SlowMovingPage() {
  const tl = useT();
  const c = useCompany();
  const { warehouses } = useWarehouses();
  const [asOf, setAsOf] = useState(todayIso());
  const [days, setDays] = useState("90");
  const [warehouseId, setWarehouseId] = useState("");
  const [all, setAll] = useState(false);
  const n = Number(days);
  const valid = Number.isInteger(n) && n >= 1 && n <= 3650;
  const { data, error, loading } = useApi<SlowMovingReport>(valid ? `${c.base}/inventory/slow-moving${qs({ asOf, days: n, warehouseId, includeMoving: all || undefined })}` : null);
  return (
    <>
      <PageHeader title="Slow-moving & non-moving stock" subtitle="Stock not issued in the window (non-moving), or more stock than was issued in the window (slow-moving)."
        actions={<div className="row gap-sm"><ExportButtons path={`${c.base}/inventory/slow-moving${qs({ asOf, days: n, warehouseId, includeMoving: all || undefined })}`} name="slow-moving-stock" disabled={!valid} /><Button onClick={() => window.print()}>{tl("Print / PDF")}</Button></div>} />
      <div className="filters">
        <Field label="As of"><input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>
        <Field label="Window (days)" error={valid ? undefined : "1–3650"}><input inputMode="numeric" value={days} onChange={(e) => setDays(e.target.value.replace(/\D/g, ""))} /></Field>
        <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} allowAll />
        <label className="check field"><input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />{" "}{tl("Include moving items")}</label>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <div className="grid grid-3">
          <div className="card stat"><div className="stat-label">{tl("Non-moving stock value")}</div><div className="stat-value">{money(data.nonMovingValue)}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Slow-moving stock value")}</div><div className="stat-value">{money(data.slowMovingValue)}</div></div>
        </div>
        <div className="card">
          {data.rows.length === 0 ? <Empty title="No slow-moving or non-moving stock." /> : <div className="table-wrap"><table>
            <thead><tr><th>{tl("SKU")}</th><th>{tl("Item")}</th><th className="num">{tl("On hand")}</th><th className="num">{tl("Value")}</th><th>{tl("Last issue")}</th><th className="num">{tl("Days since")}</th><th className="num">{tl("Issued in window")}</th><th>{tl("Class")}</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={r.itemId}>
                <td className="mono"><Link href={`${c.path}/inventory/movements?item=${r.itemId}`}>{r.itemCode}</Link></td><td>{r.itemName}</td>
                <td className="num">{qtyFmt(r.onHand)} {r.unit}</td><td className="num">{money(r.value)}</td><td>{r.lastIssueDate ? date(r.lastIssueDate) : <span className="muted">{tl("Never")}</span>}</td>
                <td className="num">{r.daysSinceLastIssue ?? ""}</td><td className="num">{qtyFmt(r.issuedInWindow)}</td><td>{CLASS[r.class]}</td>
              </tr>
            ))}</tbody>
          </table></div>}
        </div>
      </>}
    </>
  );
}
