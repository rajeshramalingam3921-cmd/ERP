"use client";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import { CONTRA_KIND_LABEL, type ContraVoucher } from "@/lib/p9AccountingTypes";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";

function List() {
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const [status, setStatus] = useState(sp.get("status") ?? "");
  const [kind, setKind] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, kind]);
  const { data, error, loading } = useApi<Paged<ContraVoucher>>(`${c.base}/contra-vouchers${qs({ status, kind, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Contra vouchers" subtitle="Cash deposited into the bank, cash withdrawn, and transfers between bank accounts."
        actions={c.has("payments.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/contra-vouchers/new`)}>New contra voucher</Button>} />
      <div className="filters">
        <Field label="Type"><select aria-label="Type" value={kind} onChange={(e) => setKind(e.target.value)}><option value="">All</option>
          {Object.entries(CONTRA_KIND_LABEL).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></Field>
        <Field label="Status"><select aria-label="Status" value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All</option><option value="Draft">Draft</option><option value="PendingApproval">Pending approval</option><option value="Posted">Posted</option><option value="Cancelled">Cancelled</option></select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No contra vouchers found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>Date</th><th>Number</th><th>Type</th><th>From</th><th>To</th><th>Reference</th><th>Status</th><th className="num">Amount</th></tr></thead>
            <tbody>{data.items.map((v) => (
              <tr key={v.id} className="clickable" onClick={() => router.push(`${c.path}/contra-vouchers/${v.id}`)}>
                <td>{date(v.voucherDate)}</td>
                <td className="mono"><Link href={`${c.path}/contra-vouchers/${v.id}`} onClick={(e) => e.stopPropagation()}>{v.number}</Link></td>
                <td>{CONTRA_KIND_LABEL[v.kind]}</td><td>{v.fromAccountName}</td><td>{v.toAccountName}</td><td>{v.reference}</td>
                <td><StatusBadge status={v.status} /></td><td className="num">{money(v.amount)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}

export default function ContraVouchersPage() { return <Suspense fallback={<Loading />}><List /></Suspense>; }
