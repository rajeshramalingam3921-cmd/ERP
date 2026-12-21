// HRMS, CRM and project dashboards (API: /overview/hr, /crm/overview, /projects/overview).
import type { Kpi, OverviewPeriod } from "@/lib/overviewTypes";

export type NamedCount = { name: string; count: number };
export type HrOverview = {
  period: OverviewPeriod; kpis: Kpi[];
  today: { date: string; present: number; onLeave: number; absent: number; notMarked: number };
  departments: NamedCount[]; employmentTypes: NamedCount[];
  movements: { id: string; code: string; name: string; department: string | null; date: string; kind: "Joined" | "Exited" }[];
  openRequisitions: number; candidates: NamedCount[]; showsPayroll: boolean;
};
export type CrmOverview = {
  period: OverviewPeriod; kpis: Kpi[];
  funnel: { stage: string; count: number; value: number }[]; sources: NamedCount[];
  followUps: { leadId: string; leadCode: string; leadName: string; stage: string; due: string; lastActivity: string; overdue: boolean }[];
  recentActivities: { leadId: string; leadCode: string; leadName: string; at: string; kind: string; summary: string; nextFollowUp: string | null }[];
  openPipeline: number; weightedPipeline: number; winRate: number | null;
};
export type ProjectTimelineRow = {
  id: string; code: string; name: string; status: string; start: string; targetEnd: string | null; actualEnd: string | null;
  percentComplete: number | null; late: boolean; openTasks: number; overdueTasks: number; openIssues: number;
  milestones: { title: string; dueDate: string; isCompleted: boolean }[];
};
export type ProjectOverview = {
  asOf: string; statuses: NamedCount[]; atRisk: number; overdueTasks: number; openRisks: number; openIssues: number; milestonesDue30: number;
  timeline: ProjectTimelineRow[];
};
