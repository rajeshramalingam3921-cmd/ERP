"use client";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, MODE_LABEL } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import type { CustomerRefund } from "@/lib/p9AccountingTypes";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { CustomerSelect, useCustomers } from "@/components/sales";

function List() {
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const { customers } = useCustomers(true);
  const [status, setStatus] = useState(sp.get("status") ?? "");
  const [customerId, setCustomerId] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, customerId]);
  const { data, error, loading } = useApi<Paged<CustomerRefund>>(`${c.base}/customer-refunds${qs({ status, customerId, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Customer refunds" subtitle="Money paid back to customers out of advances or credit notes they have not used."
        actions={c.has("receipts.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/customer-refunds/new`)}>New refund</Button>} />
      <div className="filters">
        <CustomerSelect value={customerId} onChange={setCustomerId} customers={customers} allowAll />
        <Field label="Status"><select aria-label="Status" value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All</option><option value="Draft">Draft</option><option value="PendingApproval">Pending approval</option><option value="Posted">Posted</option><option value="Cancelled">Cancelled</option></select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No refunds found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>Date</th><th>Number</th><th>Customer</th><th>Refund of</th><th>Mode</th><th>Status</th><th className="num">Amount</th></tr></thead>
            <tbody>{data.items.map((r) => (
              <tr key={r.id} className="clickable" onClick={() => router.push(`${c.path}/customer-refunds/${r.id}`)}>
                <td>{date(r.refundDate)}</td>
                <td className="mono"><Link href={`${c.path}/customer-refunds/${r.id}`} onClick={(e) => e.stopPropagation()}>{r.number}</Link></td>
                <td>{r.customerName}</td><td>{r.source === "Receipt" ? "Receipt" : "Credit note"} <span className="mono">{r.sourceNumber}</span></td>
                <td>{MODE_LABEL[r.mode] ?? r.mode}</td><td><StatusBadge status={r.status} /></td><td className="num">{money(r.amount)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}

export default function CustomerRefundsPage() { return <Suspense fallback={<Loading />}><List /></Suspense>; }
