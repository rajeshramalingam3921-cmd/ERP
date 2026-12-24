"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { CANDIDATE_STAGE_LABEL, type CandidateStage } from "@/lib/hrTypes";
import type { HrOverview } from "@/lib/phase3Types";
import { Alert, Badge, Empty, Loading, PageHeader } from "@/components/ui";
import { KpiRow, MonthPicker, Panel, ShareBars, thisMonth } from "@/components/Overview";
import { useT } from "@/lib/i18n";

export default function HrOverviewPage() {
  const tl = useT();
  const c = useCompany();
  const [month, setMonth] = useState(thisMonth());
  const { data, error, loading } = useApi<HrOverview>(`${c.base}/overview/hr?month=${month}`, { written: true });
  const p = c.path;
  const fmt = (n: number) => n.toLocaleString("en-IN");
  return (
    <div className="stack">
      <PageHeader title="HRMS Dashboard" subtitle="Headcount, joiners and exits, today's attendance, departments and hiring, from employee, attendance and leave records." />
      <MonthPicker month={month} setMonth={setMonth} period={data?.period} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <KpiRow kpis={data.kpis} months={data.period.months} links={{ headcount: `${p}/employees`, "payroll-gross": `${p}/payroll` }} />
        <div className="grid grid-2">
          <Panel title={tl("Today ({date})", { date: date(data.today.date) })} link={`${p}/attendance`} linkLabel={tl("Attendance")}>
            <div className="kpi-row" aria-label={tl("Today")}>
              <div className="card stat"><div className="stat-label">{tl("Present / on duty")}</div><div className="stat-value">{data.today.present}</div></div>
              <div className="card stat"><div className="stat-label">{tl("On leave")}</div><div className="stat-value">{data.today.onLeave}</div></div>
              <div className="card stat"><div className="stat-label">{tl("Absent")}</div><div className="stat-value">{data.today.absent}</div></div>
              <div className="card stat"><div className="stat-label">{tl("Not marked yet")}</div><div className="stat-value">{data.today.notMarked}</div></div>
            </div>
            <p className="card-body small muted">{tl("Only marked attendance and approved leave are counted; an unmarked employee is not assumed present.")}</p>
          </Panel>
          <Panel title={tl("Employees by department (month end)")} link={`${p}/employees`}>
            <div className="card-body">{data.departments.length === 0 ? <Empty title="No employees on the rolls." /> : <ShareBars rows={data.departments.map((d) => ({ name: d.name === "No department" ? tl(d.name) : d.name, amount: d.count }))} format={fmt} />}</div>
          </Panel>
        </div>
        <div className="grid grid-2">
          <Panel title={tl("Joiners and exits in the month")} link={`${p}/employees`}>
            {data.movements.length === 0 ? <Empty title="No joiners or exits in this month." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("Employee")}</th><th>{tl("Department")}</th><th>{tl("Date")}</th><th /></tr></thead>
              <tbody>{data.movements.map((m) => <tr key={`${m.id}-${m.kind}`}><td><Link href={`${p}/employees/${m.id}`}>{m.code}</Link> {m.name}</td><td>{m.department ?? "—"}</td>
                <td>{date(m.date)}</td><td><Badge tone={m.kind === "Joined" ? "good" : "warn"}>{m.kind}</Badge></td></tr>)}</tbody>
            </table></div>}
          </Panel>
          <Panel title={tl("Hiring")} link={`${p}/recruitment`}>
            <table><tbody>
              <tr><td>{tl("Open job requisitions")}</td><td className="num">{data.openRequisitions}</td></tr>
              {data.candidates.map((s) => <tr key={s.name}><td>{tl("Candidates: {name}", { name: tl(CANDIDATE_STAGE_LABEL[s.name as CandidateStage]) })}</td><td className="num">{s.count}</td></tr>)}
            </tbody></table>
            <div className="card-body">
              <h3 className="small">{tl("Employment type (month end)")}</h3>
              {data.employmentTypes.length === 0 ? <p className="muted small">{tl("None.")}</p> : <ShareBars rows={data.employmentTypes.map((d) => ({ name: tl(d.name), amount: d.count }))} format={fmt} />}
            </div>
          </Panel>
        </div>
        {!data.showsPayroll && <p className="small muted">{tl("Payroll figures are shown only to people with payroll access.")}</p>}
      </>}
    </div>
  );
}
