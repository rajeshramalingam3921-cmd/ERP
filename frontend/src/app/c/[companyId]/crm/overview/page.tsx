"use client";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, dateTime, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { CrmOverview } from "@/lib/phase3Types";
import { Alert, Badge, Empty, Loading, PageHeader } from "@/components/ui";
import { KpiRow, MonthPicker, Panel, ShareBars, thisMonth } from "@/components/Overview";

export default function CrmOverviewPage() {
  const c = useCompany();
  const [month, setMonth] = useState(thisMonth());
  const { data, error, loading } = useApi<CrmOverview>(`${c.base}/crm/overview?month=${month}`);
  const p = c.path;
  return (
    <div className="stack">
      <PageHeader title="CRM Dashboard" subtitle="Leads, pipeline, win rate and follow-ups due, from CRM leads and their activities." />
      <MonthPicker month={month} setMonth={setMonth} period={data?.period} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <KpiRow kpis={data.kpis} months={data.period.months} links={{ leads: `${p}/crm` }} />
        <p className="small muted">Leads have no closing date, so won and lost are counted by the month the lead was created.</p>
        <div className="grid grid-2">
          <Panel title="Pipeline by stage (now)" link={`${p}/crm/pipeline`} linkLabel="Pipeline board">
            <div className="table-wrap"><table>
              <thead><tr><th>Stage</th><th className="num">Leads</th><th className="num">Expected value</th></tr></thead>
              <tbody>{data.funnel.map((s) => <tr key={s.stage}><td>{s.stage}</td><td className="num">{s.count}</td><td className="num">{money(s.value)}</td></tr>)}</tbody>
              <tfoot>
                <tr><td colSpan={2}>Open pipeline</td><td className="num">{money(data.openPipeline)}</td></tr>
                <tr><td colSpan={2}>Weighted by probability</td><td className="num">{money(data.weightedPipeline)}</td></tr>
                <tr><td colSpan={2}>Win rate, all closed leads</td><td className="num">{data.winRate === null ? "—" : `${data.winRate.toFixed(1)}%`}</td></tr>
              </tfoot>
            </table></div>
          </Panel>
          <Panel title="Lead sources">
            <div className="card-body">{data.sources.length === 0 ? <Empty title="No leads yet." /> : <ShareBars rows={data.sources.map((s) => ({ name: s.name, amount: s.count }))} format={(n) => n.toLocaleString("en-IN")} />}</div>
          </Panel>
        </div>
        <div className="grid grid-2">
          <Panel title="Follow-ups due (overdue and next 7 days)" link={`${p}/crm`}>
            {data.followUps.length === 0 ? <Empty title="No follow-ups due." /> : <div className="table-wrap"><table>
              <thead><tr><th>Lead</th><th>Stage</th><th>Due</th><th>Last activity</th></tr></thead>
              <tbody>{data.followUps.map((f) => <tr key={f.leadId}><td>{f.leadCode} {f.leadName}</td><td>{f.stage}</td>
                <td>{date(f.due)}{f.overdue && <> <Badge tone="bad">Overdue</Badge></>}</td><td>{f.lastActivity}</td></tr>)}</tbody>
            </table></div>}
          </Panel>
          <Panel title="Recent activities" link={`${p}/crm`}>
            {data.recentActivities.length === 0 ? <Empty title="No activities logged yet." /> : <div className="table-wrap"><table>
              <thead><tr><th>When</th><th>Lead</th><th>Kind</th><th>Summary</th></tr></thead>
              <tbody>{data.recentActivities.map((a, i) => <tr key={i}><td>{dateTime(a.at)}</td><td>{a.leadCode}</td><td>{a.kind}</td><td>{a.summary}</td></tr>)}</tbody>
            </table></div>}
          </Panel>
        </div>
      </>}
    </div>
  );
}
