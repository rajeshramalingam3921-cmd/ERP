"use client";
import Link from "@/components/Link";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { SalesReturnRegister } from "@/lib/registerTypes";
import { useReportParams } from "@/lib/useReportParams";
import { Alert, Badge, Loading, PageHeader } from "@/components/ui";

function Returns() {
  const c = useCompany();
  const p = useReportParams();
  const { data, error, loading } = useApi<SalesReturnRegister>(`${c.base}/sales-returns${qs({ from: p.from, to: p.to })}`);
  return (
    <>
      <PageHeader title="Customer returns register" subtitle={`Sales returns ${date(p.from)} to ${date(p.to)}`} />
      <div className="card no-print"><div className="card-body row wrap gap-sm">
        <label className="field"><span>From</span><input type="date" aria-label="From" value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></label>
        <label className="field"><span>To</span><input type="date" aria-label="To" value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></label>
        {c.has("sales.create") && <Link className="btn btn-secondary" href={`${c.path}/customer-notes/new`}>Record a return (credit note)</Link>}
      </div></div>
      <p className="muted small">A return is a credit note with reason Sales return. When it is posted, the goods come back into the named warehouse
        and the customer is credited. Drafts and notes waiting for approval are listed as pending; cancelled notes are left out.</p>
      <Alert>{error}</Alert>
      {data?.truncated && <Alert kind="info">Only the first 2,000 lines are listed; the totals cover every line.</Alert>}
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="kpi-row" aria-label="Returns summary">
            <div className="card stat"><div className="stat-label">Return notes</div><div className="stat-value">{data.summary.notes}</div>
              <div className="stat-sub">{data.summary.posted} posted · {data.summary.pending} pending</div></div>
            <div className="card stat"><div className="stat-label">Value before tax</div><div className="stat-value">{money(data.summary.taxableAmount)}</div></div>
            <div className="card stat"><div className="stat-label">Value with tax</div><div className="stat-value">{money(data.summary.totalAmount)}</div></div>
          </div>
          <div className="card"><div className="card-head"><h2>Returned lines</h2></div><div className="table-wrap"><table className="table" aria-label="Returned lines">
            <thead><tr><th>Note</th><th>Date</th><th>Customer</th><th>Invoice</th><th>Item</th><th className="num">Qty</th><th className="num">Before tax</th>
              <th className="num">With tax</th><th>Reason</th><th>Stock</th></tr></thead>
            <tbody>{data.rows.length === 0 ? <tr><td colSpan={10} className="muted">No sales returns in this period.</td></tr> : data.rows.map((r, i) => (
              <tr key={`${r.noteId}-${i}`}>
                <td className="mono"><Link href={`${c.path}/customer-notes/${r.noteId}`}>{r.noteNumber ?? "Draft"}</Link>{r.status !== "Posted" && <> <Badge tone="warn">Pending</Badge></>}</td>
                <td>{date(r.noteDate)}</td><td>{r.customerCode} · {r.customerName}</td>
                <td className="mono"><Link href={`${c.path}/sales-invoices/${r.invoiceId}`}>{r.invoiceNumber ?? "—"}</Link></td>
                <td>{r.itemCode ? `${r.itemCode} · ` : ""}{r.description}</td><td className="num">{r.quantity}</td>
                <td className="num">{money(r.taxableAmount)}</td><td className="num">{money(r.totalAmount)}</td><td>{r.reason ?? "—"}</td>
                <td>{r.stockReturned ? <Badge tone="good">Back in {r.warehouseCode}</Badge> : r.itemId ? <span className="muted">Not yet</span> : <span className="muted">Service</span>}</td>
              </tr>))}</tbody>
          </table></div></div>
          <div className="grid grid-2">
            <Group title="By item" rows={data.byItem} />
            <Group title="By customer" rows={data.byCustomer} />
          </div>
        </>
      )}
    </>
  );
}

function Group({ title, rows }: { title: string; rows: SalesReturnRegister["byItem"] }) {
  return (
    <div className="card"><div className="card-head"><h2>{title}</h2></div>
      <table className="table" aria-label={`Returns ${title.toLowerCase()}`}>
        <thead><tr><th>{title === "By item" ? "Item" : "Customer"}</th><th className="num">Notes</th><th className="num">Qty</th><th className="num">Before tax</th></tr></thead>
        <tbody>{rows.length === 0 ? <tr><td colSpan={4} className="muted">None.</td></tr> : rows.map((g) => (
          <tr key={g.id}><td>{g.code} · {g.name}</td><td className="num">{g.notes}</td><td className="num">{g.quantity}</td><td className="num">{money(g.taxableAmount)}</td></tr>))}</tbody>
      </table>
    </div>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Returns /></Suspense>; }
