"use client";
import { useState } from "react";
import Link from "@/components/Link";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Lead } from "@/lib/phase11Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type CampaignStatus = "Planned" | "Active" | "Completed" | "Cancelled";

type CrmCampaign = {
  id: string;
  code: string;
  name: string;
  channel: string;
  audienceSegment: string | null;
  startDate: string;
  endDate: string | null;
  budget: number;
  actualSpend: number;
  status: CampaignStatus;
  notes: string | null;
  leadsCount: number;
  openLeadsCount: number;
  wonCount: number;
  lostCount: number;
  pipelineValue: number;
  weightedPipelineValue: number;
  wonValue: number;
  conversionRatePercent: number;
  roiPercent: number | null;
  costPerLead: number | null;
  createdAt: string;
};

type CampaignForm = {
  id: string | null;
  code: string;
  name: string;
  channel: string;
  audienceSegment: string;
  startDate: string;
  endDate: string;
  budget: string;
  actualSpend: string;
  status: CampaignStatus;
  notes: string;
};

const STATUSES: CampaignStatus[] = ["Planned", "Active", "Completed", "Cancelled"];
const CHANNELS = ["Direct", "Trade Show", "Digital Ads", "Email", "LinkedIn", "Referral", "Webinar", "Partner", "Cold Outreach"];
const STATUS_TONE: Record<CampaignStatus, "neutral" | "good" | "info" | "bad"> = {
  Planned: "info",
  Active: "good",
  Completed: "neutral",
  Cancelled: "bad",
};

const blankForm = (): CampaignForm => ({
  id: null,
  code: "",
  name: "",
  channel: "Direct",
  audienceSegment: "",
  startDate: todayIso(),
  endDate: "",
  budget: "0",
  actualSpend: "0",
  status: "Planned",
  notes: "",
});

export default function CrmCampaignsPage() {
  const tl = useT();
  const c = useCompany();
  const [statusFilter, setStatusFilter] = useState<string>("");
  const [search, setSearch] = useState("");
  const canEdit = c.has("sales.create");

  const { data: campaigns, loading, error, reload } = useApi<CrmCampaign[]>(
    `${c.base}/crm/campaigns${qs({ status: statusFilter || undefined, search: search.trim() || undefined })}`
  );
  const { data: leads, reload: reloadLeads } = useApi<Lead[]>(`${c.base}/crm/leads`);
  const act = useAction();

  const [form, setForm] = useState<CampaignForm | null>(null);
  const [assignOpen, setAssignOpen] = useState(false);
  const [selectedLeadId, setSelectedLeadId] = useState("");
  const [selectedCampaignId, setSelectedCampaignId] = useState("");

  const openEdit = (cmp: CrmCampaign) => {
    setForm({
      id: cmp.id,
      code: cmp.code,
      name: cmp.name,
      channel: cmp.channel,
      audienceSegment: cmp.audienceSegment ?? "",
      startDate: cmp.startDate,
      endDate: cmp.endDate ?? "",
      budget: String(cmp.budget),
      actualSpend: String(cmp.actualSpend),
      status: cmp.status,
      notes: cmp.notes ?? "",
    });
  };

  const saveCampaign = async () => {
    if (!form) return;
    if (!form.name.trim()) {
      act.setError(tl("Campaign name is required."));
      return;
    }
    const body = {
      code: form.code.trim() || null,
      name: form.name.trim(),
      channel: form.channel.trim() || "Direct",
      audienceSegment: form.audienceSegment.trim() || null,
      startDate: form.startDate,
      endDate: form.endDate || null,
      budget: Number(form.budget) || 0,
      actualSpend: Number(form.actualSpend) || 0,
      status: form.status,
      notes: form.notes.trim() || null,
    };
    const path = form.id ? `${c.base}/crm/campaigns/${form.id}` : `${c.base}/crm/campaigns`;
    const res = await act.run(
      () => api<CrmCampaign>(path, { method: form.id ? "PUT" : "POST", body }),
      form.id ? tl("Campaign updated.") : tl("Campaign created.")
    );
    if (res) {
      setForm(null);
      await reload();
    }
  };

  const assignLead = async () => {
    if (!selectedLeadId) {
      act.setError(tl("Select a lead to assign."));
      return;
    }
    const res = await act.run(
      () => api(`${c.base}/crm/leads/${selectedLeadId}/campaign`, {
        method: "POST",
        body: { campaignId: selectedCampaignId || null },
      }),
      selectedCampaignId ? tl("Lead linked to campaign.") : tl("Lead unlinked from campaign.")
    );
    if (res) {
      setAssignOpen(false);
      setSelectedLeadId("");
      setSelectedCampaignId("");
      await Promise.all([reload(), reloadLeads()]);
    }
  };

  const list = campaigns ?? [];
  const totalBudget = list.reduce((acc, x) => acc + x.budget, 0);
  const totalSpend = list.reduce((acc, x) => acc + x.actualSpend, 0);
  const totalPipeline = list.reduce((acc, x) => acc + x.pipelineValue, 0);
  const totalWeighted = list.reduce((acc, x) => acc + x.weightedPipelineValue, 0);
  const totalWon = list.reduce((acc, x) => acc + x.wonValue, 0);
  const totalLeads = list.reduce((acc, x) => acc + x.leadsCount, 0);
  const blendedRoi = totalSpend > 0 ? ((totalWon - totalSpend) / totalSpend) * 100 : null;

  return (
    <div className="stack">
      <PageHeader
        title="CRM Campaigns & ROI"
        subtitle="Track outreach budgets, actual spend, linked leads, pipeline value, and won-deal ROI"
        actions={
          <>
            <Link className="btn btn-ghost" href={`${c.path}/crm`}>{tl("CRM Leads")}</Link>
            <Link className="btn btn-ghost" href={`${c.path}/crm/pipeline`}>{tl("Sales Pipeline")}</Link>
            {canEdit && (
              <>
                <Button variant="secondary" onClick={() => setAssignOpen(true)}>{tl("Link Lead")}</Button>
                <Button variant="primary" onClick={() => setForm(blankForm())}>{tl("New Campaign")}</Button>
              </>
            )}
          </>
        }
      />

      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert kind="success">{act.notice}</Alert>}

      <div className="grid grid-4">
        <div className="stat card">
          <div className="stat-label">{tl("Campaigns")}</div>
          <div className="stat-value">{list.length}</div>
          <div className="stat-sub">{tl("{count} active", { count: list.filter((x) => x.status === "Active").length })}{" "}· {tl("{totalLeads} linked leads", { totalLeads })}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">{tl("Actual Spend")}</div>
          <div className="stat-value">₹{money(totalSpend)}</div>
          <div className="stat-sub">{tl("Budget: ₹{totalBudget}", { totalBudget: money(totalBudget) })}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">{tl("Open Pipeline")}</div>
          <div className="stat-value">₹{money(totalPipeline)}</div>
          <div className="stat-sub">{tl("Weighted: ₹{totalWeighted}", { totalWeighted: money(totalWeighted) })}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">{tl("Won Revenue & ROI")}</div>
          <div className="stat-value">₹{money(totalWon)}</div>
          <div className="stat-sub">
            {blendedRoi === null ? tl("No spend recorded") : (
              <span className={blendedRoi >= 0 ? "pos" : "neg"}>{tl("Blended ROI: {blendedRoi}%", { blendedRoi: blendedRoi.toFixed(1) })}</span>
            )}
          </div>
        </div>
      </div>

      <div className="filters">
        <Field label="Search" wide={false}>
          <input
            type="search"
            placeholder={tl("Code, name, channel or audience")}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
        </Field>
        <div className="row wrap gap-sm">
          <Button variant={statusFilter === "" ? "primary" : "secondary"} onClick={() => setStatusFilter("")}>{tl("All")}</Button>
          {STATUSES.map((st) => (
            <Button key={st} variant={statusFilter === st ? "primary" : "secondary"} onClick={() => setStatusFilter(st)}>
              {st}
            </Button>
          ))}
        </div>
      </div>

      <div className="card">
        {loading && !campaigns ? (
          <Loading />
        ) : list.length === 0 ? (
          <Empty title="No CRM campaigns yet.">
            {tl("Create a campaign to attribute leads and track marketing ROI.")}
          </Empty>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>{tl("Code")}</th>
                  <th>{tl("Campaign")}</th>
                  <th>{tl("Channel")}</th>
                  <th>{tl("Period")}</th>
                  <th className="num">{tl("Budget")}</th>
                  <th className="num">{tl("Actual Spend")}</th>
                  <th className="num">{tl("Leads (Won)")}</th>
                  <th className="num">{tl("Pipeline")}</th>
                  <th className="num">{tl("Won Value")}</th>
                  <th className="num">{tl("ROI %")}</th>
                  <th>{tl("Status")}</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {list.map((cmp) => (
                  <tr key={cmp.id}>
                    <td className="mono">{cmp.code}</td>
                    <td>
                      <strong>{cmp.name}</strong>
                      {cmp.audienceSegment && <div className="small muted">{cmp.audienceSegment}</div>}
                    </td>
                    <td>{tl(cmp.channel)}</td>
                    <td className="small">
                      {date(cmp.startDate)}
                      {cmp.endDate ? ` – ${date(cmp.endDate)}` : ""}
                    </td>
                    <td className="num">{money(cmp.budget)}</td>
                    <td className="num">
                      {money(cmp.actualSpend)}
                      {cmp.costPerLead !== null && <div className="small muted">{tl("₹{costPerLead}/lead", { costPerLead: money(cmp.costPerLead) })}</div>}
                    </td>
                    <td className="num">
                      <strong>{cmp.leadsCount}</strong>{" "}
                      <span className="small muted">{tl("({wonCount} won)", { wonCount: cmp.wonCount })}</span>
                    </td>
                    <td className="num">
                      {money(cmp.pipelineValue)}
                      {cmp.weightedPipelineValue > 0 && (
                        <div className="small muted">{tl("Wtd ₹{weightedPipelineValue}", { weightedPipelineValue: money(cmp.weightedPipelineValue) })}</div>
                      )}
                    </td>
                    <td className="num"><strong>{money(cmp.wonValue)}</strong></td>
                    <td className="num">
                      {cmp.roiPercent === null ? (
                        <span className="muted">—</span>
                      ) : (
                        <Badge tone={cmp.roiPercent >= 0 ? "good" : "bad"}>{cmp.roiPercent.toFixed(1)}%</Badge>
                      )}
                    </td>
                    <td><Badge tone={STATUS_TONE[cmp.status]}>{cmp.status}</Badge></td>
                    <td className="num">
                      {canEdit && <Button variant="ghost" onClick={() => openEdit(cmp)}>{tl("Edit")}</Button>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      <Modal
        title={form?.id ? tl("Edit Campaign · {code}", { code: form.code }) : tl("New CRM Campaign")}
        open={form !== null}
        onClose={() => setForm(null)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setForm(null)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void saveCampaign()}>{tl("Save Campaign")}</Button>
          </>
        }
      >
        {form && (
          <div className="grid grid-2">
            <Field label="Campaign Code">
              <input value={form.code} maxLength={40} placeholder={tl("Auto-generated if blank")} onChange={(e) => setForm({ ...form, code: e.target.value })} />
            </Field>
            <Field label="Campaign Name" required>
              <input value={form.name} maxLength={160} placeholder={tl("Q2 Industrial Expo Outreach")} onChange={(e) => setForm({ ...form, name: e.target.value })} />
            </Field>
            <Field label="Channel">
              <select value={form.channel} onChange={(e) => setForm({ ...form, channel: e.target.value })}>
                {CHANNELS.map((ch) => <option key={ch} value={ch}>{tl(ch)}</option>)}
              </select>
            </Field>
            <Field label="Audience Segment">
              <input value={form.audienceSegment} maxLength={200} placeholder={tl("OEM Manufacturers, Tier-1 Auto")} onChange={(e) => setForm({ ...form, audienceSegment: e.target.value })} />
            </Field>
            <Field label="Start Date" required>
              <input type="date" value={form.startDate} onChange={(e) => setForm({ ...form, startDate: e.target.value })} />
            </Field>
            <Field label="End Date">
              <input type="date" value={form.endDate} onChange={(e) => setForm({ ...form, endDate: e.target.value })} />
            </Field>
            <Field label="Budget (₹)">
              <input type="number" min="0" step="0.01" value={form.budget} onChange={(e) => setForm({ ...form, budget: e.target.value })} />
            </Field>
            <Field label="Actual Spend (₹)">
              <input type="number" min="0" step="0.01" value={form.actualSpend} onChange={(e) => setForm({ ...form, actualSpend: e.target.value })} />
            </Field>
            <Field label="Status">
              <select value={form.status} onChange={(e) => setForm({ ...form, status: e.target.value as CampaignStatus })}>
                {STATUSES.map((st) => <option key={st} value={st}>{tl(st)}</option>)}
              </select>
            </Field>
            <Field label="Notes" wide>
              <textarea rows={2} value={form.notes} maxLength={1000} onChange={(e) => setForm({ ...form, notes: e.target.value })} />
            </Field>
          </div>
        )}
      </Modal>

      <Modal
        title="Link Lead to Campaign"
        open={assignOpen}
        onClose={() => setAssignOpen(false)}
        footer={
          <>
            <Button onClick={() => setAssignOpen(false)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void assignLead()}>{tl("Save Link")}</Button>
          </>
        }
      >
        <div className="stack">
          <Field label="Lead / Opportunity" required>
            <select value={selectedLeadId} onChange={(e) => setSelectedLeadId(e.target.value)}>
              <option value="">{tl("Select lead…")}</option>
              {(leads ?? []).map((l) => (
                <option key={l.id} value={l.id}>
                  {l.code} · {l.name} ({tl(l.stage)} · ₹{money(l.expectedValue)})
                </option>
              ))}
            </select>
          </Field>
          <Field label="Campaign (leave blank to unlink)">
            <select value={selectedCampaignId} onChange={(e) => setSelectedCampaignId(e.target.value)}>
              <option value="">{tl("None (unlink campaign)")}</option>
              {list.map((cmp) => (
                <option key={cmp.id} value={cmp.id}>{cmp.code} · {cmp.name}</option>
              ))}
            </select>
          </Field>
        </div>
      </Modal>
    </div>
  );
}
