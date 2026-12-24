"use client";
import Link from "@/components/Link";
import { useCompany } from "@/lib/company";
import { date, words } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { ProjectOverview, ProjectTimelineRow } from "@/lib/phase3Types";
import { Alert, Badge, Empty, Loading, PageHeader } from "@/components/ui";
import { Panel } from "@/components/Overview";
import { useT } from "@/lib/i18n";

const DAY = 86400000;
const t = (iso: string) => new Date(iso + "T00:00:00Z").getTime();

/** Project bars on one shared date axis, with milestones as diamonds and a line for today. */
function Timeline({ rows, asOf, path }: { rows: ProjectTimelineRow[]; asOf: string; path: string }) {
  const tl = useT();
  const ends = rows.map((r) => t(r.actualEnd ?? r.targetEnd ?? r.start));
  const lo = Math.min(...rows.map((r) => t(r.start)), t(asOf));
  const hi = Math.max(...ends, ...rows.flatMap((r) => r.milestones.map((m) => t(m.dueDate))), t(asOf)) + DAY;
  const pos = (ms: number) => `${((ms - lo) / (hi - lo)) * 100}%`;
  return (
    <div className="gantt" role="list" aria-label={tl("Project timeline")}>
      <div className="gantt-axis small muted"><span>{date(new Date(lo).toISOString().slice(0, 10))}</span><span>{date(new Date(hi - DAY).toISOString().slice(0, 10))}</span></div>
      {rows.map((r) => {
        const s = t(r.start), e = t(r.actualEnd ?? r.targetEnd ?? r.start) + DAY;
        const label = [`${r.code} ${r.name}: ${date(r.start)} – ${r.targetEnd ? date(r.targetEnd) : tl("no end date")}`, r.percentComplete !== null ? tl("{percentComplete}% complete", { percentComplete: r.percentComplete }) : "", r.late ? tl("past its end date") : ""].filter(Boolean).join(", ");
        return (
          <div key={r.id} className="gantt-row" role="listitem">
            <div className="gantt-label"><Link href={`${path}/projects/${r.id}`}>{r.code}</Link> <span className="muted small">{r.name}</span></div>
            <div className="gantt-track">
              <div className="gantt-today" style={{ left: pos(t(asOf)) }} aria-hidden />
              <div className={`gantt-bar ${r.late ? "late" : ""}`} style={{ left: pos(s), width: `calc(${pos(e)} - ${pos(s)})` }} title={label} aria-label={label}>
                {r.percentComplete !== null && <div className="gantt-fill" style={{ width: `${r.percentComplete}%` }} />}
              </div>
              {r.milestones.map((m) => <span key={m.title + m.dueDate} className={`gantt-ms ${m.isCompleted ? "done" : ""}`} style={{ left: pos(t(m.dueDate) + DAY / 2) }}
                title={`${m.title}: ${date(m.dueDate)}${m.isCompleted ? ` (${tl("done")})` : ""}`} aria-label={tl("Milestone {title} {dueDate}", { title: m.title, dueDate: date(m.dueDate) })}>◆</span>)}
            </div>
          </div>
        );
      })}
    </div>
  );
}

export default function ProjectOverviewPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading } = useApi<ProjectOverview>(`${c.base}/projects/overview`);
  const p = c.path;
  return (
    <div className="stack">
      <PageHeader title="Project Dashboard" subtitle="Planned, active and on-hold projects on one timeline, with progress from their tasks, overdue work, risks and milestones." />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <div className="kpi-row" aria-label={tl("Project figures")}>
          <div className="card stat"><div className="stat-label">{tl("Active projects")}</div><div className="stat-value">{data.statuses.find((s) => s.name === "Active")?.count ?? 0}</div></div>
          <div className="card stat"><div className="stat-label">{tl("At risk")}</div><div className="stat-value">{data.atRisk}</div><div className="stat-sub muted small">{tl("Past end date, overdue task or escalated risk")}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Overdue tasks")}</div><div className="stat-value">{data.overdueTasks}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Open risks / issues")}</div><div className="stat-value">{data.openRisks} / {data.openIssues}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Milestones due in 30 days")}</div><div className="stat-value">{data.milestonesDue30}</div></div>
        </div>
        <Panel title={tl("Timeline")} link={`${p}/projects`} linkLabel={tl("All projects")}>
          <div className="card-body">{data.timeline.length === 0 ? <Empty title="No planned, active or on-hold projects." /> : <Timeline rows={data.timeline} asOf={data.asOf} path={p} />}
            <p className="small muted">{tl("Bar fill is progress from tasks (weighted by planned hours). A red bar is past its target end date. The vertical line is today.")}</p></div>
        </Panel>
        <Panel title={tl("Projects")}>
          {data.timeline.length === 0 ? <Empty title="No projects to show." /> : <div className="table-wrap"><table>
            <thead><tr><th>{tl("Project")}</th><th>{tl("Status")}</th><th>{tl("Start")}</th><th>{tl("Target end")}</th><th className="num">{tl("Progress")}</th><th className="num">{tl("Open tasks")}</th><th className="num">{tl("Overdue")}</th><th className="num">{tl("Issues")}</th></tr></thead>
            <tbody>{data.timeline.map((r) => <tr key={r.id}><td><Link href={`${p}/projects/${r.id}`}>{r.code}</Link> {r.name}</td>
              <td>{tl(words(r.status))}{r.late && <> <Badge tone="bad">{tl("Late")}</Badge></>}</td><td>{date(r.start)}</td><td>{r.targetEnd ? date(r.targetEnd) : "—"}</td>
              <td className="num">{r.percentComplete === null ? "—" : `${r.percentComplete}%`}</td><td className="num">{r.openTasks}</td><td className="num">{r.overdueTasks}</td><td className="num">{r.openIssues}</td></tr>)}</tbody>
          </table></div>}
        </Panel>
      </>}
    </div>
  );
}
