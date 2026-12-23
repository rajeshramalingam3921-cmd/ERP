"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, SalesOrder } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { CustomerSelect, progressBadge, useCustomers } from "@/components/sales";

export default function SalesOrdersPage() {
  const c = useCompany();
  const router = useRouter();
  const { customers } = useCustomers(true);
  const [status, setStatus] = useState("");
  const [customerId, setCustomerId] = useState("");
  const [openOnly, setOpenOnly] = useState(false);
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, customerId, openOnly]);
  const { data, error, loading } = useApi<Paged<SalesOrder>>(`${c.base}/sales-orders${qs({ status, customerId, openOnly: openOnly || undefined, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Sales orders" subtitle="Confirmed customer orders, tracked through delivery and invoicing."
        actions={c.has("sales.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/sales-orders/new`)}>New sales order</Button>} />
      <div className="filters">
        <CustomerSelect value={customerId} onChange={setCustomerId} customers={customers} allowAll />
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All</option>
          {[["Draft", "Draft"], ["PendingApproval", "Pending approval"], ["Approved", "Approved"], ["Closed", "Closed"], ["Cancelled", "Cancelled"]].map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select></Field>
        <label className="check field"><input type="checkbox" checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} /> Not fully invoiced</label>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No sales orders found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>Date</th><th>Number</th><th>Customer</th><th>Customer PO</th><th>Status</th><th>Progress</th><th className="num">Total</th></tr></thead>
            <tbody>{data.items.map((o) => (
              <tr key={o.id} className="clickable" onClick={() => router.push(`${c.path}/sales-orders/${o.id}`)}>
                <td>{date(o.orderDate)}</td>
                <td className="mono"><Link href={`${c.path}/sales-orders/${o.id}`} onClick={(e) => e.stopPropagation()}>{o.number}</Link></td>
                <td>{o.customerName}</td><td className="mono">{o.customerPoNumber}</td>
                <td><StatusBadge status={o.status} /> {o.creditHoldNote && o.status === "PendingApproval" && <Badge tone="warn">Credit hold</Badge>}</td>
                <td>{progressBadge(o)}</td>
                <td className="num">{money(o.totalAmount)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
