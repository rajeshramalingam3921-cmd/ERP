"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, TdsChallan, TdsPendingRow } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { previousMonth } from "@/components/TdsChallanForm";
import { useT } from "@/lib/i18n";

export default function TdsChallanList() {
  const tl = useT();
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
        actions={c.has("tds.deposit") && <Button variant="primary" onClick={() => router.push(`${c.path}/tds-challans/new`)}>{tl("Record challan")}</Button>} />
      <div className="card">
        <div className="card-head"><h2>{tl("Pending deposit")}</h2>
          <Field label="Deducted up to the end of"><input type="month" value={month} onChange={(e) => setMonth(e.target.value)} /></Field></div>
        <Alert>{pErr}</Alert>
        {!pending ? <Loading /> : pending.length === 0 ? <div className="card-body muted">{tl("No TDS deducted up to this month.")}</div> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Section")}</th><th>{tl("Name")}</th><th className="num">{tl("Deducted")}</th><th className="num">{tl("Deposited / awaiting approval")}</th><th className="num">{tl("Pending")}</th></tr></thead>
            <tbody>{pending.map((r) => (
              <tr key={r.tdsSectionId}><td className="mono">{r.code}</td><td>{r.name}</td><td className="num">{money(r.deducted)}</td><td className="num">{money(r.deposited)}</td>
                <td className="num">{r.pending < 0 ? <span title={tl("More deposited than is now deducted, e.g. a bill was cancelled after its TDS was paid.")}>{money(r.pending)} ⚠</span> : money(r.pending)}</td></tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={4}>{tl("Total pending")}</td><td className="num"><strong>{money(totalPending)}</strong></td></tr></tfoot>
          </table></div>
        )}
      </div>
      <div className="filters">
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option><option value="Draft">{tl("Draft")}</option><option value="PendingApproval">{tl("Pending approval")}</option><option value="Posted">{tl("Posted")}</option><option value="Cancelled">{tl("Cancelled")}</option></select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No challans recorded." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("For month")}</th><th>{tl("BSR / serial")}</th><th>{tl("Sections")}</th><th>{tl("Status")}</th><th className="num">{tl("Amount")}</th></tr></thead>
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
