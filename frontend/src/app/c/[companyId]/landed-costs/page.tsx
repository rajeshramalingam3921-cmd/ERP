"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { LandedCost, Paged } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";

export default function LandedCostsPage() {
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status]);
  const { data, error, loading } = useApi<Paged<LandedCost>>(`${c.base}/landed-costs${qs({ status, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Landed cost" subtitle="Apportion freight, duty and insurance over goods receipts: the share still in stock is added to its cost, the share already issued goes to cost of goods sold."
        actions={c.has("inventory.adjust") && <Button variant="primary" onClick={() => router.push(`${c.path}/landed-costs/new`)}>New voucher</Button>} />
      <div className="filters">
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All</option>
          {["Draft", "Posted", "Cancelled"].map((s) => <option key={s} value={s}>{s}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No landed cost vouchers." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>Date</th><th>Number</th><th>Basis</th><th>Receipts</th><th className="num">Charges</th><th className="num">Capitalised</th><th className="num">Expensed</th><th>Status</th></tr></thead>
            <tbody>{data.items.map((v) => (
              <tr key={v.id} className="clickable" onClick={() => router.push(`${c.path}/landed-costs/${v.id}`)}>
                <td>{date(v.voucherDate)}</td>
                <td className="mono"><Link href={`${c.path}/landed-costs/${v.id}`} onClick={(e) => e.stopPropagation()}>{v.number}</Link></td>
                <td>{v.basis}</td><td className="mono small">{v.receipts.map((r) => r.number).join(", ")}</td><td className="num">{money(v.totalAmount)}</td>
                <td className="num">{v.status === "Draft" ? "" : money(v.capitalisedAmount)}</td><td className="num">{v.status === "Draft" ? "" : money(v.expensedAmount)}</td>
                <td><StatusBadge status={v.status} /></td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
