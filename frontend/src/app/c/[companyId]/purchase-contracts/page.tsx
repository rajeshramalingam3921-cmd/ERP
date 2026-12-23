"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import { CONTRACT_STATUS, type PurchaseContract } from "@/lib/enterpriseP3Types";
import { Alert, Badge, Empty, Field, Loading, PageHeader, Pagination } from "@/components/ui";
import { SupplierSelect, useSuppliers } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

export default function PurchaseContractsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { suppliers } = useSuppliers(true);
  const [status, setStatus] = useState("");
  const [supplierId, setSupplierId] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, supplierId]);
  const { data, error, loading } = useApi<Paged<PurchaseContract>>(`${c.base}/purchase-contracts${qs({ status, supplierId, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Purchase contracts" subtitle="Agreed quantities and rates with a supplier for a period. Purchase orders release quantity against an active contract."
        actions={c.has("purchase.create") && <Link className="btn btn-primary" href={`${c.path}/purchase-contracts/new`}>{tl("New contract")}</Link>} />
      <div className="filters">
        <SupplierSelect value={supplierId} onChange={setSupplierId} suppliers={suppliers} />
        <Field label="Status"><select aria-label={tl("Status")} value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
          {Object.entries(CONTRACT_STATUS).map(([k, v]) => <option key={k} value={k}>{tl(v.label)}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No purchase contracts found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Supplier")}</th><th>{tl("Valid")}</th><th>{tl("Status")}</th><th className="num">{tl("Value")}</th><th className="num">{tl("Released")}</th></tr></thead>
            <tbody>{data.items.map((p) => (
              <tr key={p.id} className="clickable" onClick={() => router.push(`${c.path}/purchase-contracts/${p.id}`)}>
                <td>{date(p.contractDate)}</td>
                <td className="mono"><Link href={`${c.path}/purchase-contracts/${p.id}`} onClick={(e) => e.stopPropagation()}>{p.number}</Link></td>
                <td>{p.supplierName}</td><td>{date(p.validFrom)} – {date(p.validTo)}</td>
                <td><Badge tone={CONTRACT_STATUS[p.status].tone}>{CONTRACT_STATUS[p.status].label}</Badge></td>
                <td className="num">{money(p.totalValue)}</td><td className="num">{money(p.releasedValue)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
