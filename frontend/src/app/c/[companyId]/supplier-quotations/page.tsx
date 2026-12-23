"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import { QUOTATION_STATUS, type SupplierQuotation } from "@/lib/p9AccountingTypes";
import { Alert, Badge, Empty, Field, Loading, PageHeader, Pagination } from "@/components/ui";
import { SupplierSelect, useSuppliers } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

export default function SupplierQuotationsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { suppliers } = useSuppliers(true);
  const [status, setStatus] = useState("");
  const [supplierId, setSupplierId] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, supplierId]);
  const { data, error, loading } = useApi<Paged<SupplierQuotation>>(`${c.base}/supplier-quotations${qs({ status, supplierId, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Supplier quotations" subtitle="Prices received from suppliers against approved requisitions. Record and compare them from the requisition." />
      <div className="filters">
        <SupplierSelect value={supplierId} onChange={setSupplierId} suppliers={suppliers} />
        <Field label="Status"><select aria-label={tl("Status")} value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
          {Object.entries(QUOTATION_STATUS).map(([k, v]) => <option key={k} value={k}>{tl(v.label)}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No quotations found."><Link href={`${c.path}/purchase-requisitions`}>{tl("Requisitions")}</Link></Empty> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Supplier")}</th><th>{tl("Requisition")}</th><th>{tl("Valid until")}</th><th>{tl("Status")}</th><th className="num">{tl("Total")}</th></tr></thead>
            <tbody>{data.items.map((q) => (
              <tr key={q.id} className="clickable" onClick={() => router.push(`${c.path}/supplier-quotations/${q.id}`)}>
                <td>{date(q.quotationDate)}</td>
                <td className="mono"><Link href={`${c.path}/supplier-quotations/${q.id}`} onClick={(e) => e.stopPropagation()}>{q.number}</Link></td>
                <td>{q.supplierName}</td>
                <td className="mono"><Link href={`${c.path}/supplier-quotations/compare/${q.requisitionId}`} onClick={(e) => e.stopPropagation()}>{q.requisitionNumber}</Link></td>
                <td>{date(q.validUntil)}{q.isExpired && q.status === "Received" && <> <Badge tone="warn">{tl("Expired")}</Badge></>}</td>
                <td><Badge tone={QUOTATION_STATUS[q.status].tone}>{QUOTATION_STATUS[q.status].label}</Badge></td><td className="num">{money(q.totalAmount)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
