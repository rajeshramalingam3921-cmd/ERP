"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { SettlementListItem, SettlementStatus } from "@/lib/hrTypes";
import { SettlementForm } from "@/components/settlements";
import { Alert, Button, Empty, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

const STATUSES: SettlementStatus[] = ["Draft", "PendingApproval", "Approved", "Paid", "Cancelled"];

export default function FinalSettlementsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState("");
  const [creating, setCreating] = useState(false);
  const { data, error } = useApi<SettlementListItem[]>(`${c.base}/final-settlements${qs({ status: status || null })}`);
  return (
    <>
      <PageHeader title="Full & final settlements"
        subtitle="Last salary, leave encashment, gratuity, advance recovery and other items for an employee who has left. One settlement per exit."
        actions={c.has("payroll.manage") && !creating && <Button variant="primary" onClick={() => setCreating(true)}>{tl("New settlement")}</Button>} />
      <Alert kind="warning"><strong>{tl("Needs professional review.")}</strong>{" "}{tl("Gratuity and leave encashment follow the company's own provision rules; no statutory rate or ceiling is built in. Have each settlement checked before approval.")}</Alert>
      {creating && <SettlementForm onCancel={() => setCreating(false)} onSaved={(s) => router.push(`${c.path}/final-settlements/${s.id}`)} />}
      <div className="filters">
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">{tl("All")}</option>{STATUSES.map((s) => <option key={s} value={s}>{s === "PendingApproval" ? tl("Pending approval") : tl(s)}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {!data ? <Loading /> : data.length === 0 ? <Empty title="No settlements.">{tl("Record the employee's exit first, then prepare the settlement.")}</Empty> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Employee")}</th><th>{tl("Exit date")}</th><th>{tl("Settlement date")}</th><th>{tl("Status")}</th><th className="num">{tl("Net payable")}</th></tr></thead>
            <tbody>{data.map((s) => (
              <tr key={s.id}><td><Link href={`${c.path}/final-settlements/${s.id}`}>{s.employeeCode} · {s.employeeName}</Link></td><td>{date(s.exitDate)}</td>
                <td>{date(s.settlementDate)}</td><td><StatusBadge status={s.status} /></td><td className="num">{money(s.net)}</td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
    </>
  );
}
