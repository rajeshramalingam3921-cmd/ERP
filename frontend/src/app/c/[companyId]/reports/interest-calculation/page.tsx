"use client";
import { useState } from "react";
import Link from "@/components/Link";
import { useCompany } from "@/lib/company";
import { date, money, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Customer, Paged } from "@/lib/types";
import type { OverdueInterestReport } from "@/lib/phase11Types";
import { ExportButtons } from "@/components/ExportButtons";
import { Alert, Field, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function InterestCalculationPage() {
  const tl = useT();
  const c = useCompany();
  const [asOf, setAsOf] = useState(todayIso);
  const [rate, setRate] = useState("18");
  const [grace, setGrace] = useState("0");
  const [customerId, setCustomerId] = useState("");
  const { data: custPage } = useApi<Paged<Customer>>(`${c.base}/customers?pageSize=200`);
  const qs = `asOf=${asOf}&annualRate=${rate || 18}&graceDays=${grace || 0}${customerId ? `&customerId=${customerId}` : ""}`;
  const path = `${c.base}/reports/sales/interest-calculation?${qs}`;
  const { data, loading, error } = useApi<OverdueInterestReport>(path);

  return (
    <div className="stack">
      <PageHeader title="Overdue bill interest calculation" subtitle="Tally-style bill-by-bill simple interest on overdue customer invoices"
        actions={<ExportButtons path={path} name={`overdue-interest_${asOf}`} />} />

      <div className="card"><div className="card-body row wrap gap">
        <Field label="As of date"><input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>
        <Field label="Annual rate (%)"><input type="number" step="0.5" value={rate} onChange={(e) => setRate(e.target.value)} style={{ width: 100 }} /></Field>
        <Field label="Grace days"><input type="number" min="0" value={grace} onChange={(e) => setGrace(e.target.value)} style={{ width: 90 }} /></Field>
        <Field label="Customer">
          <select value={customerId} onChange={(e) => setCustomerId(e.target.value)}>
            <option value="">{tl("All customers")}</option>
            {(custPage?.items ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
          </select>
        </Field>
      </div></div>

      {error && <Alert>{error}</Alert>}
      {loading ? <Loading /> : data && (
        <div className="stack">
          <div className="grid grid-3">
            <div className="stat card"><div className="stat-label">{tl("Overdue invoices")}</div><div className="stat-value">{data.rows.length}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Total overdue principal")}</div><div className="stat-value">{money(data.totalOutstanding)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Total interest ({rate}% p.a.)", { rate: data.annualRatePercent })}</div><div className="stat-value text-bad">{money(data.totalInterest)}</div></div>
          </div>
          <div className="card"><div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Invoice #")}</th><th>{tl("Customer")}</th><th>{tl("Invoice date")}</th><th>{tl("Due date")}</th><th className="num">{tl("Outstanding")}</th><th className="num">{tl("Overdue days")}</th><th className="num">{tl("Interest (₹)")}</th></tr></thead>
            <tbody>
              {data.rows.length === 0 ? <tr><td colSpan={7} className="muted">{tl("No overdue invoices as of {date}.", { date: date(data.asOf) })}</td></tr> : data.rows.map((r) => (
                <tr key={r.invoiceId}>
                  <td className="mono"><Link href={`${c.path}/sales-invoices/${r.invoiceId}`}>{r.invoiceNumber}</Link></td>
                  <td>{r.customerName}</td>
                  <td>{date(r.invoiceDate)}</td>
                  <td>{date(r.dueDate)}</td>
                  <td className="num">{money(r.outstanding)}</td>
                  <td className="num">{r.overdueDays}</td>
                  <td className="num text-bad"><strong>{money(r.interestAmount)}</strong></td>
                </tr>
              ))}
            </tbody>
          </table></div></div>
        </div>
      )}
    </div>
  );
}
