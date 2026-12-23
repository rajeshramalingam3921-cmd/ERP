"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import { CONTRACT_STATUS, type SalesContract } from "@/lib/enterpriseP3Types";
import { Alert, Badge, Empty, Field, Loading, PageHeader, Pagination } from "@/components/ui";
import { CustomerSelect, useCustomers } from "@/components/sales";
import { useT } from "@/lib/i18n";

export default function SalesContractsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { customers } = useCustomers(true);
  const [status, setStatus] = useState("");
  const [customerId, setCustomerId] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, customerId]);
  const { data, error, loading } = useApi<Paged<SalesContract>>(`${c.base}/sales-contracts${qs({ status, customerId, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Sales contracts" subtitle="Agreed quantities and prices for a customer over a period. Sales orders release quantity against an active contract."
        actions={c.has("sales.create") && <Link className="btn btn-primary" href={`${c.path}/sales-contracts/new`}>{tl("New contract")}</Link>} />
      <div className="filters">
        <CustomerSelect value={customerId} onChange={setCustomerId} customers={customers} allowAll />
        <Field label="Status"><select aria-label={tl("Status")} value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
          {Object.entries(CONTRACT_STATUS).map(([k, v]) => <option key={k} value={k}>{tl(v.label)}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No sales contracts found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Customer")}</th><th>{tl("Valid")}</th><th>{tl("Status")}</th><th className="num">{tl("Taxable value")}</th><th className="num">{tl("Released")}</th></tr></thead>
            <tbody>{data.items.map((p) => (
              <tr key={p.id} className="clickable" onClick={() => router.push(`${c.path}/sales-contracts/${p.id}`)}>
                <td>{date(p.contractDate)}</td>
                <td className="mono"><Link href={`${c.path}/sales-contracts/${p.id}`} onClick={(e) => e.stopPropagation()}>{p.number}</Link></td>
                <td>{p.customerName}</td><td>{date(p.validFrom)} – {date(p.validTo)}</td>
                <td><Badge tone={CONTRACT_STATUS[p.status].tone}>{CONTRACT_STATUS[p.status].label}</Badge></td>
                <td className="num">{money(p.taxableAmount)}</td><td className="num">{money(p.releasedValue)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
