"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, Requisition } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

const STATUSES = ["Draft", "PendingApproval", "Approved", "Rejected", "Closed", "Cancelled"];

export default function RequisitionList() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status]);
  const { data, error, loading } = useApi<Paged<Requisition>>(`${c.base}/purchase-requisitions${qs({ status, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Purchase requisitions" subtitle="Internal requests for goods and services."
        actions={c.has("purchase.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/purchase-requisitions/new`)}>{tl("New requisition")}</Button>} />
      <div className="filters">
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>{STATUSES.map((s) => <option key={s} value={s}>{tl(s.replace("PendingApproval", "Pending approval"))}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No requisitions found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Items")}</th><th>{tl("Required by")}</th><th>{tl("Status")}</th><th className="num">{tl("Est. value")}</th></tr></thead>
            <tbody>{data.items.map((r) => (
              <tr key={r.id} className="clickable" onClick={() => router.push(`${c.path}/purchase-requisitions/${r.id}`)}>
                <td>{date(r.requisitionDate)}</td>
                <td className="mono"><Link href={`${c.path}/purchase-requisitions/${r.id}`} onClick={(e) => e.stopPropagation()}>{r.number}</Link></td>
                <td>{r.lines.map((l) => l.description).join(", ")}</td>
                <td>{date(r.requiredBy)}</td>
                <td><StatusBadge status={r.status} /></td>
                <td className="num">{money(r.estimatedTotal)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
