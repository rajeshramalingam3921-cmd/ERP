"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, MODE_LABEL, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { CustomerReceipt, Paged } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { CustomerSelect, useCustomers } from "@/components/sales";
import { useT } from "@/lib/i18n";

export default function ReceiptsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { customers } = useCustomers(true);
  const [status, setStatus] = useState("");
  const [customerId, setCustomerId] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, customerId]);
  const { data, error, loading } = useApi<Paged<CustomerReceipt>>(`${c.base}/customer-receipts${qs({ status, customerId, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Customer receipts" subtitle="Money received from customers, applied to their invoices; any balance stays on account as an advance."
        actions={c.has("receipts.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/customer-receipts/new`)}>{tl("Record receipt")}</Button>} />
      <div className="filters">
        <CustomerSelect value={customerId} onChange={setCustomerId} customers={customers} allowAll />
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option><option value="Draft">{tl("Draft")}</option><option value="Posted">{tl("Posted")}</option><option value="Cancelled">{tl("Cancelled")}</option></select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No receipts found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Customer")}</th><th>{tl("Mode")}</th><th>{tl("Reference")}</th><th>{tl("Status")}</th><th className="num">{tl("Amount")}</th><th className="num">{tl("Unapplied")}</th></tr></thead>
            <tbody>{data.items.map((r) => (
              <tr key={r.id} className="clickable" onClick={() => router.push(`${c.path}/customer-receipts/${r.id}`)}>
                <td>{date(r.receiptDate)}</td>
                <td className="mono"><Link href={`${c.path}/customer-receipts/${r.id}`} onClick={(e) => e.stopPropagation()}>{r.number}</Link></td>
                <td>{r.customerName}</td><td>{tl(MODE_LABEL[r.mode])}</td><td className="mono">{r.reference}</td><td><StatusBadge status={r.status} /></td>
                <td className="num">{money(r.amount)}</td><td className="num">{r.amount > r.allocatedAmount ? money(r.amount - r.allocatedAmount) : ""}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
