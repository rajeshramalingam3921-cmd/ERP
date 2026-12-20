"use client";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, MODE_LABEL, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, PaymentProposal } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";

export default function ProposalList() {
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status]);
  const { data, error, loading } = useApi<Paged<PaymentProposal>>(`${c.base}/payment-proposals${qs({ status, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Payment proposals" subtitle="Pick due bills, approve the batch once, then pay every supplier in one step."
        actions={c.has("payments.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/payment-proposals/new`)}>New proposal</Button>} />
      <div className="filters">
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All</option>
          {["Draft", "PendingApproval", "Approved", "Executed", "Cancelled"].map((s) => <option key={s} value={s}>{s === "PendingApproval" ? "Pending approval" : s}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No payment proposals yet." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>Number</th><th>Proposal date</th><th>Pay on</th><th>Due by</th><th>Paid from</th><th>Mode</th><th>Status</th><th className="num">Bills</th><th className="num">Total</th></tr></thead>
            <tbody>{data.items.map((p) => (
              <tr key={p.id} className="clickable" onClick={() => router.push(`${c.path}/payment-proposals/${p.id}`)}>
                <td className="mono"><Link href={`${c.path}/payment-proposals/${p.id}`} onClick={(e) => e.stopPropagation()}>{p.number}</Link></td>
                <td>{date(p.proposalDate)}</td><td>{date(p.paymentDate)}</td><td>{date(p.dueOnOrBefore)}</td><td>{p.paidFromName}</td><td>{MODE_LABEL[p.mode]}</td>
                <td><StatusBadge status={p.status} /></td><td className="num">{p.bills}</td><td className="num">{money(p.total)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
