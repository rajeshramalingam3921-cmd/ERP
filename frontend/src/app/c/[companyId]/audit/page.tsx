"use client";
import { Suspense, useState } from "react";
import { useSearchParams } from "next/navigation";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { AuditLog, CompanyUser, Paged } from "@/lib/types";
import { Alert, Empty, Field, Loading, PageHeader, Pagination } from "@/components/ui";

function Audit() {
  const c = useCompany();
  const sp = useSearchParams();
  const [entityType, setEntityType] = useState(sp.get("entityType") ?? "");
  const entityId = sp.get("entityId") ?? "";
  const [page, setPage] = useState(1);
  const { data, error, loading } = useApi<Paged<AuditLog>>(`${c.base}/audit-logs${qs({ entityType, entityId, page, pageSize: 50 })}`);
  const users = useApi<CompanyUser[]>(c.has("users.view") ? `${c.base}/users` : null);
  const who = (id: string | null) => users.data?.find((u) => u.id === id)?.fullName ?? (id ? id.slice(0, 8) : "system");
  return (
    <>
      <PageHeader title="Audit log" subtitle="Append-only record of sensitive actions. Entries cannot be edited or deleted." />
      <div className="filters">
        <Field label="Record type">
          <select value={entityType} onChange={(e) => { setEntityType(e.target.value); setPage(1); }}>
            <option value="">All</option>{["Journal", "Account", "Company", "Branch", "FinancialYear", "AccountingPeriod", "User", "Role", "CostCentre", "Department"].map((t) => <option key={t}>{t}</option>)}
          </select>
        </Field>
        {entityId && <span className="muted">Filtered to one record</span>}
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.items.length ? <Empty title="No audit entries." /> : (
          <>
            <div className="table-wrap"><table>
              <thead><tr><th>When</th><th>User</th><th>Action</th><th>Record</th><th>Details</th></tr></thead>
              <tbody>{data.items.map((a) => (
                <tr key={a.id}><td className="small">{dateTime(a.timestamp)}</td><td>{who(a.userId)}</td><td className="mono">{a.action}</td>
                  <td className="small">{a.entityType}</td><td className="mono small" style={{ maxWidth: 420, overflowWrap: "anywhere" }}>{a.data}</td></tr>
              ))}</tbody>
            </table></div>
            <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
          </>
        )}
      </div>
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Audit /></Suspense>; }
