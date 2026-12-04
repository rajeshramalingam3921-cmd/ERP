"use client";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, TdsChallan, TdsPendingRow } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { previousMonth } from "@/components/TdsChallanForm";

export default function TdsChallanList() {
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState("");
  const [page, setPage] = useState(1);
  const [month, setMonth] = useState(previousMonth());
  useEffect(() => setPage(1), [status]);
  const { data, error, loading } = useApi<Paged<TdsChallan>>(`${c.base}/tds-challans${qs({ status, page, pageSize: 25 })}`);
  const { data: pending, error: pErr } = useApi<TdsPendingRow[]>(month ? `${c.base}/tds-challans/pending/${month}-01` : null);
  const totalPending = (pending ?? []).reduce((a, r) => a + Math.round(r.pending * 100), 0) / 100;
  return (
    <>
      <PageHeader title="TDS challans" subtitle="Deposits of tax deducted from suppliers. Posting clears TDS payable against the bank."
        actions={c.has("tds.deposit") && <Button variant="primary" onClick={() => router.push(`${c.path}/tds-challans/new`)}>Record challan</Button>} />
      <div className="card">
        <div className="card-head"><h2>Pending deposit</h2>
          <Field label="Deducted up to the end of"><input type="month" value={month} onChange={(e) => setMonth(e.target.value)} /></Field></div>
        <Alert>{pErr}</Alert>
        {!pending ? <Loading /> : pending.length === 0 ? <div className="card-body muted">No TDS deducted up to this month.</div> : (
          <div className="table-wrap"><table>
            <thead><tr><th>Section</th><th>Name</th><th className="num">Deducted</th><th className="num">Deposited / awaiting approval</th><th className="num">Pending</th></tr></thead>
            <tbody>{pending.map((r) => (
              <tr key={r.tdsSectionId}><td className="mono">{r.code}</td><td>{r.name}</td><td className="num">{money(r.deducted)}</td><td className="num">{money(r.deposited)}</td>
                <td className="num">{r.pending < 0 ? <span title="More deposited than is now deducted, e.g. a bill was cancelled after its TDS was paid.">{money(r.pending)} ⚠</span> : money(r.pending)}</td></tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={4}>Total pending</td><td className="num"><strong>{money(totalPending)}</strong></td></tr></tfoot>
          </table></div>
        )}
      </div>
      <div className="filters">
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All</option><option value="Draft">Draft</option><option value="PendingApproval">Pending approval</option><option value="Posted">Posted</option><option value="Cancelled">Cancelled</option></select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No challans recorded." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>Date</th><th>Number</th><th>For month</th><th>BSR / serial</th><th>Sections</th><th>Status</th><th className="num">Amount</th></tr></thead>
            <tbody>{data.items.map((x) => (
              <tr key={x.id} className="clickable" onClick={() => router.push(`${c.path}/tds-challans/${x.id}`)}>
                <td>{date(x.challanDate)}</td>
                <td className="mono"><Link href={`${c.path}/tds-challans/${x.id}`} onClick={(e) => e.stopPropagation()}>{x.number}</Link></td>
                <td>{x.periodMonth.slice(0, 7)}</td><td className="mono">{[x.bsrCode, x.challanSerial].filter(Boolean).join(" / ")}</td>
                <td className="mono">{x.lines.map((l) => l.sectionCode).join(", ")}</td>
                <td><StatusBadge status={x.status} /></td><td className="num">{money(x.amount)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
