"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, Quotation } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { CustomerSelect, useCustomers } from "@/components/sales";
import { useT } from "@/lib/i18n";

export default function QuotationsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { customers } = useCustomers(true);
  const [status, setStatus] = useState("");
  const [customerId, setCustomerId] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, customerId]);
  const { data, error, loading } = useApi<Paged<Quotation>>(`${c.base}/quotations${qs({ status, customerId, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Quotations" subtitle="Price offers to customers; an accepted quotation becomes a sales order."
        actions={c.has("sales.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/quotations/new`)}>{tl("New quotation")}</Button>} />
      <div className="filters">
        <CustomerSelect value={customerId} onChange={setCustomerId} customers={customers} allowAll />
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
          {["Draft", "Sent", "Accepted", "Lost", "Cancelled"].map((s) => <option key={s} value={s}>{tl(s)}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No quotations found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Customer")}</th><th>{tl("Valid until")}</th><th>{tl("Status")}</th><th>{tl("Order")}</th><th className="num">{tl("Total")}</th></tr></thead>
            <tbody>{data.items.map((q) => (
              <tr key={q.id} className="clickable" onClick={() => router.push(`${c.path}/quotations/${q.id}`)}>
                <td>{date(q.quoteDate)}</td>
                <td className="mono"><Link href={`${c.path}/quotations/${q.id}`} onClick={(e) => e.stopPropagation()}>{q.number}</Link></td>
                <td>{q.customerName}</td>
                <td>{date(q.validUntil)} {q.isExpired && ["Draft", "Sent"].includes(q.status) && <Badge tone="warn">{tl("Expired")}</Badge>}</td>
                <td><StatusBadge status={q.status} /></td><td className="mono">{q.salesOrderNumber}</td>
                <td className="num">{money(q.totalAmount)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
