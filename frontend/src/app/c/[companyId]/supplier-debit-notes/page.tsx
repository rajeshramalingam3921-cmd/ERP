"use client";
import Link from "@/components/Link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import { DEBIT_NOTE_REASON_LABEL, type SupplierDebitNote } from "@/lib/p9AccountingTypes";
import { Alert, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { SupplierSelect, useSuppliers } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

function List() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const { suppliers } = useSuppliers(true);
  const [status, setStatus] = useState(sp.get("status") ?? "");
  const [supplierId, setSupplierId] = useState("");
  const invoiceId = sp.get("invoiceId") ?? "";
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, supplierId]);
  const { data, error, loading } = useApi<Paged<SupplierDebitNote>>(`${c.base}/supplier-debit-notes${qs({ status, supplierId, invoiceId, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Debit notes & purchase returns" subtitle="Reductions of posted supplier bills: goods returned, price corrections and shortages. Raise one from the supplier invoice." />
      <div className="filters">
        <SupplierSelect value={supplierId} onChange={setSupplierId} suppliers={suppliers} label={tl("Supplier")} />
        <Field label="Status"><select aria-label={tl("Status")} value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option><option value="Draft">{tl("Draft")}</option><option value="PendingApproval">{tl("Pending approval")}</option><option value="Posted">{tl("Posted")}</option><option value="Cancelled">{tl("Cancelled")}</option></select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No debit notes found."><Link href={`${c.path}/supplier-invoices?status=Posted`}>{tl("Posted supplier invoices")}</Link></Empty> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Supplier")}</th><th>{tl("Bill")}</th><th>{tl("Reason")}</th><th>{tl("Status")}</th><th className="num">{tl("Total")}</th><th className="num">{tl("Payable reduced")}</th></tr></thead>
            <tbody>{data.items.map((n) => (
              <tr key={n.id} className="clickable" onClick={() => router.push(`${c.path}/supplier-debit-notes/${n.id}`)}>
                <td>{date(n.noteDate)}</td>
                <td className="mono"><Link href={`${c.path}/supplier-debit-notes/${n.id}`} onClick={(e) => e.stopPropagation()}>{n.number ?? tl("Draft")}</Link></td>
                <td>{n.supplierName}</td><td className="mono">{n.supplierInvoiceNumber}</td><td>{tl(DEBIT_NOTE_REASON_LABEL[n.reason])}</td>
                <td><StatusBadge status={n.status} /></td><td className="num">{money(n.totalAmount)}</td><td className="num">{money(n.payableAmount)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}

export default function SupplierDebitNotesPage() { return <Suspense fallback={<Loading />}><List /></Suspense>; }
