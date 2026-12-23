"use client";
import Link from "@/components/Link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, SalesInvoice } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { CustomerSelect, useCustomers } from "@/components/sales";

function InvoiceList() {
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const { customers } = useCustomers(true);
  const [status, setStatus] = useState(sp.get("status") ?? "");
  const [customerId, setCustomerId] = useState(sp.get("customer") ?? "");
  const [openOnly, setOpenOnly] = useState(false);
  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, customerId, openOnly, search]);
  const { data, error, loading } = useApi<Paged<SalesInvoice>>(`${c.base}/sales-invoices${qs({ status, customerId, openOnly: openOnly || undefined, search, page, pageSize: 25 })}`);
  const today = todayIso();
  return (
    <>
      <PageHeader title="Sales invoices" subtitle="GST tax invoices to customers; posting debits the customer's receivable."
        actions={c.has("sales.invoice") && <Button variant="primary" onClick={() => router.push(`${c.path}/sales-invoices/new`)}>New invoice</Button>} />
      <div className="filters">
        <Field label="Search"><input type="search" placeholder="Invoice or PO number" value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
        <CustomerSelect value={customerId} onChange={setCustomerId} customers={customers} allowAll />
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All</option><option value="Draft">Draft</option><option value="PendingApproval">Pending approval</option><option value="Posted">Posted</option><option value="Cancelled">Cancelled</option></select></Field>
        <label className="check field"><input type="checkbox" checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} /> Unpaid only</label>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No sales invoices found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>Date</th><th>Number</th><th>Customer</th><th>Status</th><th>Due</th><th className="num">Total</th><th className="num">Outstanding</th></tr></thead>
            <tbody>{data.items.map((i) => (
              <tr key={i.id} className="clickable" onClick={() => router.push(`${c.path}/sales-invoices/${i.id}`)}>
                <td>{date(i.invoiceDate)}</td>
                <td className="mono"><Link href={`${c.path}/sales-invoices/${i.id}`} onClick={(e) => e.stopPropagation()}>{i.number ?? "Draft"}</Link></td>
                <td>{i.customerName}</td>
                <td><StatusBadge status={i.status} /> {i.creditHoldNote && i.status === "PendingApproval" && <Badge tone="warn">Credit hold</Badge>}</td>
                <td className={i.status === "Posted" && i.outstanding > 0 && i.dueDate < today ? "neg" : ""}>{date(i.dueDate)}</td>
                <td className="num">{money(i.totalAmount)}</td><td className="num">{i.status === "Posted" ? money(i.outstanding) : ""}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}

export default function SalesInvoicesPage() { return <Suspense fallback={<Loading />}><InvoiceList /></Suspense>; }
