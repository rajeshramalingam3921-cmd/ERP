"use client";
import { Suspense, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { MarginReport } from "@/lib/types";
import { Alert, Field, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";

const pct = (n: number | null) => (n === null ? "—" : `${n.toFixed(2)}%`);

function Margin() {
  const c = useCompany();
  const p = useReportParams();
  const [groupBy, setGroupBy] = useState<"Item" | "Customer" | "Invoice">("Item");
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId, groupBy });
  const { data, error, loading } = useApi<MarginReport>(`${c.base}/reports/sales-margin${query}`);
  return (
    <>
      <PageHeader title="Sales margin" subtitle={`Revenue against the cost of goods dispatched · ${date(p.from)} to ${date(p.to)}`} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/sales-margin${query}&format=csv`} csvName="sales-margin.csv">
        <Field label="Group by">
          <select aria-label="Group by" value={groupBy} onChange={(e) => setGroupBy(e.target.value as typeof groupBy)}>
            <option value="Item">Item</option><option value="Customer">Customer</option><option value="Invoice">Invoice</option>
          </select>
        </Field>
      </ReportToolbar>
      <p className="muted small no-print">Revenue is the taxable value of posted invoices (GST excluded). Cost is the dispatch cost of the delivery challan billed, in proportion to the quantity billed. Credit notes reduce revenue; sales returns put their cost back. Lines with no stock cost (services) are shown as uncosted revenue and left out of the margin %.</p>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="grid grid-4">
            <div className="stat card"><div className="stat-label">Revenue</div><div className="stat-value">{money(data.revenue)}</div></div>
            <div className="stat card"><div className="stat-label">Cost of goods</div><div className="stat-value">{money(data.cost)}</div></div>
            <div className="stat card"><div className="stat-label">Gross margin</div><div className="stat-value" data-testid="total-margin">{money(data.margin)}</div></div>
            <div className="stat card"><div className="stat-label">Margin % (costed sales)</div><div className="stat-value" data-testid="total-margin-pct">{pct(data.marginPercent)}</div>
              {data.uncostedRevenue !== 0 && <div className="stat-sub">{money(data.uncostedRevenue)} uncosted</div>}</div>
          </div>
          <div className="card"><div className="table-wrap"><table data-testid="margin-rows">
            <thead><tr><th>{groupBy === "Invoice" ? "Invoice" : "Code"}</th><th>{groupBy === "Invoice" ? "Customer" : "Name"}</th>{groupBy === "Item" && <th className="num">Quantity</th>}
              <th className="num">Revenue</th><th className="num">Cost</th><th className="num">Margin</th><th className="num">Margin %</th><th className="num">Uncosted revenue</th></tr></thead>
            <tbody>
              {data.rows.length === 0 ? <tr><td colSpan={8} className="muted">No posted sales in this period.</td></tr> : data.rows.map((r) => (
                <tr key={r.key}>
                  <td className="mono">{r.code || "—"}</td><td>{r.name}</td>{groupBy === "Item" && <td className="num">{qtyFmt(r.quantity)}</td>}
                  <td className="num">{money(r.revenue)}</td><td className="num">{money(r.cost)}</td>
                  <td className={`num ${r.margin < 0 ? "text-bad" : ""}`}>{money(r.margin)}</td><td className="num">{pct(r.marginPercent)}</td>
                  <td className="num">{r.uncostedRevenue ? money(r.uncostedRevenue) : ""}</td>
                </tr>))}
            </tbody>
            <tfoot><tr><td colSpan={groupBy === "Item" ? 3 : 2}>Total{data.creditNoteRevenue > 0 && <span className="muted small"> · after credit notes of {money(data.creditNoteRevenue)}</span>}</td>
              <td className="num">{money(data.revenue)}</td><td className="num">{money(data.cost)}</td><td className="num">{money(data.margin)}</td><td className="num">{pct(data.marginPercent)}</td>
              <td className="num">{money(data.uncostedRevenue)}</td></tr></tfoot>
          </table></div></div>
        </>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Margin /></Suspense>; }
