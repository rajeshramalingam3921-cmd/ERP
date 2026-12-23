"use client";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { fyRange } from "@/lib/format";
import { pct as pctOrDash } from "@/lib/enterpriseP4Types";
import { useApi } from "@/lib/hooks";
import type { LeadTimeReport } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function LeadTimesPage() {
  const tl = useT();
  const c = useCompany();
  const [range, setRange] = useState(() => fyRange(4));
  const { data, error, loading } = useApi<LeadTimeReport>(`${c.base}/supply-chain/lead-times?from=${range.from}&to=${range.to}`);
  return (
    <>
      <PageHeader title="Lead-time monitoring" subtitle="Actual supplier lead times from purchase orders to posted goods receipts, against the planned lead time." />
      <div className="filters">
        <Field label="From"><input type="date" value={range.from} onChange={(e) => setRange({ ...range, from: e.target.value })} /></Field>
        <Field label="To"><input type="date" value={range.to} onChange={(e) => setRange({ ...range, to: e.target.value })} /></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.rows.length ? <Empty title="No posted receipts in this period." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Supplier")}</th><th>{tl("Item")}</th><th className="num">{tl("Receipts")}</th><th className="num">{tl("Average days")}</th><th className="num">{tl("Min–max")}</th><th className="num">{tl("Last")}</th>
            <th className="num">{tl("On time")}</th><th className="num">{tl("Planned")}</th><th /></tr></thead>
          <tbody>{data.rows.map((r) => (
            <tr key={`${r.supplierId}-${r.itemId}`}><td>{r.supplierName}</td><td>{r.itemCode} · {r.itemName}</td><td className="num">{r.receipts}</td>
              <td className="num">{r.averageDays}</td><td className="num">{r.minDays}–{r.maxDays}</td><td className="num">{r.lastDays}</td>
              <td className="num">{pctOrDash(r.onTimePercent)}</td><td className="num">{r.plannedLeadDays ?? "—"}</td>
              <td>{r.slowerThanPlanned && <Badge tone="bad">{tl("Slower than planned")}</Badge>}</td></tr>
          ))}</tbody>
        </table></div>}
        {data && <p className="small muted">{tl(data.explanation)}</p>}
      </div>
    </>
  );
}
