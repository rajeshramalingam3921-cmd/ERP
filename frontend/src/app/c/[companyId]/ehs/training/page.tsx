"use client";
import Link from "@/components/Link";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { SafetyTraining } from "@/lib/phase3bTypes";
import { Alert, Badge, Empty, Loading, PageHeader } from "@/components/ui";

const STATE: Record<string, { label: string; tone: "bad" | "warn" | "info" }> = {
  Expired: { label: "Expired", tone: "bad" }, NotTrained: { label: "Not trained", tone: "warn" }, Expiring: { label: "Expiring in 30 days", tone: "info" },
};

/** 16 Safety-training compliance: every active employee against every active safety course. */
export default function SafetyTrainingPage() {
  const c = useCompany();
  const { data, error, loading } = useApi<SafetyTraining>(`${c.base}/ehs/training`);
  return (
    <>
      <PageHeader title="Safety training" subtitle="Who holds valid safety training, who is expiring and who is missing it" />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : !data ? null : data.courses.length === 0 ? (
        <Empty title="No safety courses yet.">Mark a course as a safety course on the {c.has("hr.view")
          ? <Link href={`${c.path}/training`}>Training</Link> : "Training"} page to track it here.</Empty>
      ) : (
        <>
          <div className="card"><div className="table-wrap"><table data-testid="safety-courses">
            <thead><tr><th>Course</th><th>Valid for</th><th className="num">Valid</th><th className="num">Expiring</th><th className="num">Expired</th><th className="num">Not trained</th><th className="num">Compliance</th></tr></thead>
            <tbody>{data.courses.map((x) => (
              <tr key={x.courseId}><td><span className="mono">{x.code}</span> {x.name}</td><td>{x.validityMonths ? `${x.validityMonths} months` : "No expiry"}</td>
                <td className="num">{x.valid}</td><td className="num">{x.expiring}</td><td className="num">{x.expired}</td><td className="num">{x.notTrained}</td>
                <td className="num">{x.compliancePercent === null ? "" : <Badge tone={x.compliancePercent >= 100 ? "good" : x.compliancePercent >= 80 ? "warn" : "bad"}>{x.compliancePercent}%</Badge>}</td></tr>))}</tbody>
          </table></div></div>
          <div className="card"><div className="card-head"><h2>Gaps ({data.gaps.length})</h2></div>
            {data.gaps.length === 0 ? <p className="muted card-body">Everyone is trained.</p> : (
              <div className="table-wrap"><table data-testid="safety-gaps">
                <thead><tr><th>Employee</th><th>Course</th><th>State</th><th>Expires</th></tr></thead>
                <tbody>{data.gaps.map((g) => (
                  <tr key={`${g.employeeId}-${g.courseId}`}><td>{g.employeeCode} · {g.employeeName}</td><td className="mono">{g.courseCode}</td>
                    <td><Badge tone={STATE[g.state].tone}>{STATE[g.state].label}</Badge></td><td>{date(g.expiresOn)}</td></tr>))}</tbody>
              </table></div>
            )}
          </div>
          <p className="muted small">{data.explanation} Active employees counted: {data.employees}. As of {date(data.asOf)}.</p>
        </>
      )}
    </>
  );
}
