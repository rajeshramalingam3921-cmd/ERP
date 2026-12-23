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
import { useT } from "@/lib/i18n";

function Returns() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const { data, error, loading } = useApi<SalesReturnRegister>(`${c.base}/sales-returns${qs({ from: p.from, to: p.to })}`);
  return (
    <>
      <PageHeader title="Customer returns register" subtitle={tl("Sales returns {from} to {to}", { from: date(p.from), to: date(p.to) })} />
      <div className="card no-print"><div className="card-body row wrap gap-sm">
        <label className="field"><span>{tl("From")}</span><input type="date" aria-label={tl("From")} value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></label>
        <label className="field"><span>{tl("To")}</span><input type="date" aria-label={tl("To")} value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></label>
        {c.has("sales.create") && <Link className="btn btn-secondary" href={`${c.path}/customer-notes/new`}>{tl("Record a return (credit note)")}</Link>}
      </div></div>
      <p className="muted small">{tl("A return is a credit note with reason Sales return. When it is posted, the goods come back into the named warehouse and the customer is credited. Drafts and notes waiting for approval are listed as pending; cancelled notes are left out.")}</p>
      <Alert>{error}</Alert>
      {data?.truncated && <Alert kind="info">{tl("Only the first 2,000 lines are listed; the totals cover every line.")}</Alert>}
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="kpi-row" aria-label={tl("Returns summary")}>
            <div className="card stat"><div className="stat-label">{tl("Return notes")}</div><div className="stat-value">{data.summary.notes}</div>
              <div className="stat-sub">{tl("{posted} posted · {pending} pending", { posted: data.summary.posted, pending: data.summary.pending })}</div></div>
            <div className="card stat"><div className="stat-label">{tl("Value before tax")}</div><div className="stat-value">{money(data.summary.taxableAmount)}</div></div>
            <div className="card stat"><div className="stat-label">{tl("Value with tax")}</div><div className="stat-value">{money(data.summary.totalAmount)}</div></div>
          </div>
          <div className="card"><div className="card-head"><h2>{tl("Returned lines")}</h2></div><div className="table-wrap"><table className="table" aria-label={tl("Returned lines")}>
            <thead><tr><th>{tl("Note")}</th><th>{tl("Date")}</th><th>{tl("Customer")}</th><th>{tl("Invoice")}</th><th>{tl("Item")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Before tax")}</th>
              <th className="num">{tl("With tax")}</th><th>{tl("Reason")}</th><th>{tl("Stock")}</th></tr></thead>
            <tbody>{data.rows.length === 0 ? <tr><td colSpan={10} className="muted">{tl("No sales returns in this period.")}</td></tr> : data.rows.map((r, i) => (
              <tr key={`${r.noteId}-${i}`}>
                <td className="mono"><Link href={`${c.path}/customer-notes/${r.noteId}`}>{r.noteNumber ?? tl("Draft")}</Link>{r.status !== "Posted" && <> <Badge tone="warn">{tl("Pending")}</Badge></>}</td>
                <td>{date(r.noteDate)}</td><td>{r.customerCode} · {r.customerName}</td>
                <td className="mono"><Link href={`${c.path}/sales-invoices/${r.invoiceId}`}>{r.invoiceNumber ?? "—"}</Link></td>
                <td>{r.itemCode ? `${r.itemCode} · ` : ""}{r.description}</td><td className="num">{r.quantity}</td>
                <td className="num">{money(r.taxableAmount)}</td><td className="num">{money(r.totalAmount)}</td><td>{r.reason ?? "—"}</td>
                <td>{r.stockReturned ? <Badge tone="good">{tl("Back in {warehouse}", { warehouse: r.warehouseCode })}</Badge> : r.itemId ? <span className="muted">{tl("Not yet")}</span> : <span className="muted">{tl("Service")}</span>}</td>
              </tr>))}</tbody>
          </table></div></div>
          <div className="grid grid-2">
            <Group by="item" rows={data.byItem} />
            <Group by="customer" rows={data.byCustomer} />
          </div>
        </>
      )}
    </>
  );
}

function Group({ by, rows }: { by: "item" | "customer"; rows: SalesReturnRegister["byItem"] }) {
  const tl = useT();
  return (
    <div className="card"><div className="card-head"><h2>{by === "item" ? tl("By item") : tl("By customer")}</h2></div>
      <table className="table" aria-label={by === "item" ? tl("Returns by item") : tl("Returns by customer")}>
        <thead><tr><th>{by === "item" ? tl("Item") : tl("Customer")}</th><th className="num">{tl("Notes")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Before tax")}</th></tr></thead>
        <tbody>{rows.length === 0 ? <tr><td colSpan={4} className="muted">{tl("None.")}</td></tr> : rows.map((g) => (
          <tr key={g.id}><td>{g.code} · {g.name}</td><td className="num">{g.notes}</td><td className="num">{g.quantity}</td><td className="num">{money(g.taxableAmount)}</td></tr>))}</tbody>
      </table>
    </div>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Returns /></Suspense>; }
