"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, MODE_LABEL, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, SupplierPayment } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { useSuppliers } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

export default function PaymentList() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { suppliers } = useSuppliers(true);
  const [status, setStatus] = useState("");
  const [supplierId, setSupplierId] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, supplierId]);
  const { data, error, loading } = useApi<Paged<SupplierPayment>>(`${c.base}/supplier-payments${qs({ status, supplierId, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Supplier payments" subtitle="Payments to suppliers, allocated against their invoices."
        actions={c.has("payments.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/supplier-payments/new`)}>{tl("Pay supplier")}</Button>} />
      <div className="filters">
        <Field label="Supplier"><select value={supplierId} onChange={(e) => setSupplierId(e.target.value)}><option value="">{tl("All")}</option>{suppliers.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select></Field>
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option><option value="Draft">{tl("Draft")}</option><option value="PendingApproval">{tl("Pending approval")}</option><option value="Posted">{tl("Posted")}</option><option value="Cancelled">{tl("Cancelled")}</option></select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No payments found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Supplier")}</th><th>{tl("Mode")}</th><th>{tl("Reference")}</th><th>{tl("Status")}</th><th className="num">{tl("Amount")}</th><th className="num">{tl("Allocated")}</th></tr></thead>
            <tbody>{data.items.map((p) => (
              <tr key={p.id} className="clickable" onClick={() => router.push(`${c.path}/supplier-payments/${p.id}`)}>
                <td>{date(p.paymentDate)}</td>
                <td className="mono"><Link href={`${c.path}/supplier-payments/${p.id}`} onClick={(e) => e.stopPropagation()}>{p.number}</Link></td>
                <td>{p.supplierName}</td><td>{tl(MODE_LABEL[p.mode])}</td><td className="mono">{p.reference}</td>
                <td><StatusBadge status={p.status} /></td><td className="num">{money(p.amount)}</td><td className="num">{money(p.allocatedAmount)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
