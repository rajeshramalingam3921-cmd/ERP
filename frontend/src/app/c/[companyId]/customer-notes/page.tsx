"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, NOTE_REASON_LABEL } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { CustomerNote, Paged } from "@/lib/types";
import { Alert, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { CustomerSelect, useCustomers } from "@/components/sales";

export default function CustomerNotesPage() {
  const c = useCompany();
  const router = useRouter();
  const { customers } = useCustomers(true);
  const [kind, setKind] = useState("");
  const [status, setStatus] = useState("");
  const [customerId, setCustomerId] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [kind, status, customerId]);
  const { data, error, loading } = useApi<Paged<CustomerNote>>(`${c.base}/customer-notes${qs({ kind, status, customerId, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Credit & debit notes" subtitle="Adjustments to posted invoices: returns, price corrections and discounts. Raise one from the invoice." />
      <div className="filters">
        <CustomerSelect value={customerId} onChange={setCustomerId} customers={customers} allowAll />
        <Field label="Type"><select value={kind} onChange={(e) => setKind(e.target.value)}><option value="">All</option><option value="CreditNote">Credit notes</option><option value="DebitNote">Debit notes</option></select></Field>
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All</option><option value="Draft">Draft</option><option value="PendingApproval">Pending approval</option><option value="Posted">Posted</option><option value="Cancelled">Cancelled</option></select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No notes found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>Date</th><th>Number</th><th>Type</th><th>Customer</th><th>Invoice</th><th>Reason</th><th>Status</th><th className="num">Total</th></tr></thead>
            <tbody>{data.items.map((n) => (
              <tr key={n.id} className="clickable" onClick={() => router.push(`${c.path}/customer-notes/${n.id}`)}>
                <td>{date(n.noteDate)}</td>
                <td className="mono"><Link href={`${c.path}/customer-notes/${n.id}`} onClick={(e) => e.stopPropagation()}>{n.number ?? "Draft"}</Link></td>
                <td>{n.kind === "CreditNote" ? "Credit" : "Debit"}</td><td>{n.customerName}</td><td className="mono">{n.invoiceNumber}</td>
                <td>{NOTE_REASON_LABEL[n.reason]}</td><td><StatusBadge status={n.status} /></td><td className="num">{money(n.totalAmount)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
