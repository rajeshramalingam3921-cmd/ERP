"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Delivery, Paged } from "@/lib/types";
import { Alert, Badge, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { CustomerSelect, useCustomers } from "@/components/sales";
import { useT } from "@/lib/i18n";

export default function DeliveriesPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { customers } = useCustomers(true);
  const [status, setStatus] = useState("");
  const [customerId, setCustomerId] = useState("");
  const [uninvoiced, setUninvoiced] = useState(false);
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, customerId, uninvoiced]);
  const { data, error, loading } = useApi<Paged<Delivery>>(`${c.base}/deliveries${qs({ status, customerId, uninvoiced: uninvoiced || undefined, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Deliveries" subtitle="Delivery challans: dispatch and proof-of-delivery tracking. Create one from an approved sales order." />
      <div className="filters">
        <CustomerSelect value={customerId} onChange={setCustomerId} customers={customers} allowAll />
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
          {["Draft", "Dispatched", "Delivered", "Cancelled"].map((s) => <option key={s} value={s}>{tl(s)}</option>)}</select></Field>
        <label className="check field"><input type="checkbox" checked={uninvoiced} onChange={(e) => setUninvoiced(e.target.checked)} />{" "}{tl("Not fully invoiced")}</label>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No deliveries found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Customer")}</th><th>{tl("Order")}</th><th>{tl("Transporter")}</th><th>{tl("Status")}</th><th>{tl("Billing")}</th></tr></thead>
            <tbody>{data.items.map((d) => (
              <tr key={d.id} className="clickable" onClick={() => router.push(`${c.path}/deliveries/${d.id}`)}>
                <td>{date(d.deliveryDate)}</td>
                <td className="mono"><Link href={`${c.path}/deliveries/${d.id}`} onClick={(e) => e.stopPropagation()}>{d.number}</Link></td>
                <td>{d.customerName}</td><td className="mono">{d.salesOrderNumber}</td><td>{d.transporter}{d.vehicleNumber && <span className="muted small"> · {d.vehicleNumber}</span>}</td>
                <td><StatusBadge status={d.status} /></td>
                <td>{["Dispatched", "Delivered"].includes(d.status) && (d.fullyInvoiced ? <Badge tone="good">{tl("Invoiced")}</Badge> : <Badge tone="warn">{tl("To invoice")}</Badge>)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
