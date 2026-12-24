"use client";
import Link from "@/components/Link";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { SafetyTraining } from "@/lib/phase3bTypes";
import { Alert, Badge, Empty, Loading, PageHeader } from "@/components/ui";
import { rich, useT } from "@/lib/i18n";

const STATE: Record<string, { label: string; tone: "bad" | "warn" | "info" }> = {
  Expired: { label: "Expired", tone: "bad" }, NotTrained: { label: "Not trained", tone: "warn" }, Expiring: { label: "Expiring in 30 days", tone: "info" },
};

/** 16 Safety-training compliance: every active employee against every active safety course. */
export default function SafetyTrainingPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading } = useApi<SafetyTraining>(`${c.base}/ehs/training`);
  return (
    <>
      <PageHeader title="Safety training" subtitle="Who holds valid safety training, who is expiring and who is missing it" />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : !data ? null : data.courses.length === 0 ? (
        <Empty title="No safety courses yet.">{rich(tl("Mark a course as a safety course on the {link} page to track it here."), { link: c.has("hr.view") ? <Link href={`${c.path}/training`}>{tl("Training")}</Link> : tl("Training") })}</Empty>
      ) : (
        <>
          <div className="card"><div className="table-wrap"><table data-testid="safety-courses">
            <thead><tr><th>{tl("Course")}</th><th>{tl("Valid for")}</th><th className="num">{tl("Valid")}</th><th className="num">{tl("Expiring")}</th><th className="num">{tl("Expired")}</th><th className="num">{tl("Not trained")}</th><th className="num">{tl("Compliance")}</th></tr></thead>
            <tbody>{data.courses.map((x) => (
              <tr key={x.courseId}><td><span className="mono">{x.code}</span> {x.name}</td><td>{x.validityMonths ? tl("{validityMonths} months", { validityMonths: x.validityMonths }) : tl("No expiry")}</td>
                <td className="num">{x.valid}</td><td className="num">{x.expiring}</td><td className="num">{x.expired}</td><td className="num">{x.notTrained}</td>
                <td className="num">{x.compliancePercent === null ? "" : <Badge tone={x.compliancePercent >= 100 ? "good" : x.compliancePercent >= 80 ? "warn" : "bad"}>{x.compliancePercent}%</Badge>}</td></tr>))}</tbody>
          </table></div></div>
          <div className="card"><div className="card-head"><h2>{tl("Gaps ({count})", { count: data.gaps.length })}</h2></div>
            {data.gaps.length === 0 ? <p className="muted card-body">{tl("Everyone is trained.")}</p> : (
              <div className="table-wrap"><table data-testid="safety-gaps">
                <thead><tr><th>{tl("Employee")}</th><th>{tl("Course")}</th><th>{tl("Status")}</th><th>{tl("Expires")}</th></tr></thead>
                <tbody>{data.gaps.map((g) => (
                  <tr key={`${g.employeeId}-${g.courseId}`}><td>{g.employeeCode} · {g.employeeName}</td><td className="mono">{g.courseCode}</td>
                    <td><Badge tone={STATE[g.state].tone}>{STATE[g.state].label}</Badge></td><td>{date(g.expiresOn)}</td></tr>))}</tbody>
              </table></div>
            )}
          </div>
          <p className="muted small">{tl(data.explanation)}{" "}{tl("Active employees counted: {employees}. As of {asOf}.", { employees: data.employees, asOf: date(data.asOf) })}</p>
        </>
      )}
    </>
  );
}
