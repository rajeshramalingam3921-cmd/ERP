"use client";
import Link from "@/components/Link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, STATUS_LABEL } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { JournalStatus, JournalSummary, Paged } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

const STATUSES: JournalStatus[] = ["Draft", "PendingApproval", "Posted", "Reversed", "Cancelled"];

function JournalList() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const [status, setStatus] = useState(sp.get("status") ?? "");
  const [branchId, setBranchId] = useState("");
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [search, setSearch] = useState("");
  const [debounced, setDebounced] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => { const t = setTimeout(() => setDebounced(search), 300); return () => clearTimeout(t); }, [search]);
  useEffect(() => setPage(1), [status, branchId, from, to, debounced]);

  const { data, error, loading } = useApi<Paged<JournalSummary>>(`${c.base}/journals${qs({ status, branchId, from, to, search: debounced, page, pageSize: 25 })}`);
  const branchCode = (id: string) => c.branches.find((b) => b.id === id)?.code ?? "";

  return (
    <>
      <PageHeader title="Journals" subtitle="Manual journal vouchers, opening balances and reversals."
        actions={c.has("journal.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/journals/new`)}>{tl("New journal")}</Button>} />
      <div className="filters">
        <Field label="Search"><input type="search" placeholder={tl("Number, narration, reference")} value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
        <Field label="Status">
          <select value={status} onChange={(e) => setStatus(e.target.value)}>
            <option value="">{tl("All statuses")}</option>{STATUSES.map((s) => <option key={s} value={s}>{tl(STATUS_LABEL[s])}</option>)}
          </select>
        </Field>
        <Field label="Branch">
          <select value={branchId} onChange={(e) => setBranchId(e.target.value)}>
            <option value="">{tl("All")}</option>{c.branches.map((b) => <option key={b.id} value={b.id}>{b.code}</option>)}
          </select>
        </Field>
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? (
          <Empty title="No journals found.">{c.has("journal.create") && <Link href={`${c.path}/journals/new`}>{tl("Create a journal")}</Link>}</Empty>
        ) : (
          <>
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Branch")}</th><th>{tl("Narration")}</th><th>{tl("Type")}</th><th>{tl("Status")}</th><th className="num">{tl("Amount")}</th></tr></thead>
              <tbody>
                {data.items.map((j) => (
                  <tr key={j.id} className="clickable" onClick={() => router.push(`${c.path}/journals/${j.id}`)}>
                    <td>{date(j.journalDate)}</td>
                    <td className="mono"><Link href={`${c.path}/journals/${j.id}`} onClick={(e) => e.stopPropagation()}>{j.number ?? tl("(draft)")}</Link></td>
                    <td>{branchCode(j.branchId)}</td>
                    <td>{j.narration}{j.reference && <span className="muted"> · {j.reference}</span>}</td>
                    <td className="muted">{tl(j.type)}</td>
                    <td><StatusBadge status={j.status} /></td>
                    <td className="num">{money(j.totalDebit)}</td>
                  </tr>
                ))}
              </tbody>
            </table></div>
            <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
          </>
        )}
      </div>
    </>
  );
}

export default function JournalsPage() {
  return <Suspense fallback={<Loading />}><JournalList /></Suspense>;
}
