"use client";
import { useState } from "react";
import Link from "@/components/Link";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { LeadStage } from "@/lib/phase11Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";

type PipelineLeadCard = {
  id: string;
  code: string;
  name: string;
  companyName: string | null;
  contactName: string | null;
  email: string | null;
  phone: string | null;
  source: string | null;
  stage: LeadStage;
  expectedValue: number;
  probabilityPercent: number;
  weightedValue: number;
  expectedCloseDate: string | null;
  salespersonId: string | null;
  salespersonName: string | null;
  campaignId: string | null;
  campaignCode: string | null;
  campaignName: string | null;
  convertedCustomerId: string | null;
  lostReason: string | null;
  notes: string | null;
  createdAt: string;
};

type PipelineStageColumn = {
  stage: LeadStage;
  count: number;
  totalValue: number;
  weightedForecast: number;
  leads: PipelineLeadCard[];
};

type LostReasonStat = {
  reason: string;
  count: number;
  totalValue: number;
};

type CrmPipelineBoard = {
  totalLeads: number;
  openLeads: number;
  wonLeads: number;
  lostLeads: number;
  totalPipelineValue: number;
  weightedForecast: number;
  wonValue: number;
  lostValue: number;
  conversionRate: number;
  winRatePercent: number;
  stages: PipelineStageColumn[];
  lostReasons: LostReasonStat[];
};

type CampaignRef = { id: string; code: string; name: string };

const STAGES: LeadStage[] = ["New", "Contacted", "Qualified", "Proposal", "Won", "Lost"];
const STAGE_TONE: Record<LeadStage, "neutral" | "info" | "warn" | "good" | "bad"> = {
  New: "neutral",
  Contacted: "info",
  Qualified: "info",
  Proposal: "warn",
  Won: "good",
  Lost: "bad",
};
const DEFAULT_PROB: Record<LeadStage, number> = {
  New: 15,
  Contacted: 25,
  Qualified: 50,
  Proposal: 75,
  Won: 100,
  Lost: 0,
};

export default function CrmPipelinePage() {
  const tl = useT();
  const c = useCompany();
  const canEdit = c.has("sales.create");
  const [tab, setTab] = useState<"board" | "analytics">("board");
  const [campaignFilter, setCampaignFilter] = useState("");
  const [lostModal, setLostModal] = useState<{ lead: PipelineLeadCard; reason: string } | null>(null);

  const { data: board, loading, error, reload } = useApi<CrmPipelineBoard>(
    `${c.base}/crm/pipeline/board${qs({ campaignId: campaignFilter || undefined })}`
  );
  const { data: campaigns } = useApi<CampaignRef[]>(`${c.base}/crm/campaigns`);
  const act = useAction();

  const updateStage = async (lead: PipelineLeadCard, nextStage: LeadStage, lostReason?: string) => {
    if (nextStage === "Lost" && !lostReason) {
      setLostModal({ lead, reason: lead.lostReason ?? "" });
      return;
    }
    const res = await act.run(
      () => api(`${c.base}/crm/leads/${lead.id}`, {
        method: "PUT",
        body: {
          code: lead.code,
          name: lead.name,
          companyName: lead.companyName,
          contactName: lead.contactName,
          email: lead.email,
          phone: lead.phone,
          source: lead.source,
          stage: nextStage,
          expectedValue: lead.expectedValue,
          probabilityPercent: DEFAULT_PROB[nextStage],
          expectedCloseDate: lead.expectedCloseDate,
          salespersonId: lead.salespersonId,
          lostReason: nextStage === "Lost" ? lostReason ?? null : null,
          notes: lead.notes,
        },
      }),
      tl("Moved {code} to {nextStage}.", { code: lead.code, nextStage: tl(nextStage) })
    );
    if (res) {
      setLostModal(null);
      await reload();
    }
  };

  const maxStageValue = Math.max(1, ...(board?.stages.map((s) => s.totalValue) ?? [1]));

  return (
    <div className="stack">
      <PageHeader
        title="Sales Pipeline & Forecast"
        subtitle="Stage-wise Kanban board, probability-weighted revenue forecast, conversion funnel, and lost-deal analysis"
        actions={
          <>
            <Link className="btn btn-ghost" href={`${c.path}/crm`}>{tl("CRM Leads")}</Link>
            <Link className="btn btn-ghost" href={`${c.path}/crm/campaigns`}>{tl("Campaigns & ROI")}</Link>
          </>
        }
      />

      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert kind="success">{act.notice}</Alert>}

      <div className="filters">
        <Field label="Filter by Campaign">
          <select value={campaignFilter} onChange={(e) => setCampaignFilter(e.target.value)}>
            <option value="">{tl("All Campaigns")}</option>
            {(campaigns ?? []).map((cmp) => (
              <option key={cmp.id} value={cmp.id}>{cmp.code} · {cmp.name}</option>
            ))}
          </select>
        </Field>
      </div>

      {loading && !board ? (
        <Loading />
      ) : !board ? (
        <Empty title="Pipeline data unavailable." />
      ) : (
        <>
          <div className="grid grid-4">
            <div className="stat card">
              <div className="stat-label">{tl("Open Pipeline")}</div>
              <div className="stat-value">₹{money(board.totalPipelineValue)}</div>
              <div className="stat-sub">{tl("{openLeads} open of {totalLeads} total leads", { openLeads: board.openLeads, totalLeads: board.totalLeads })}</div>
            </div>
            <div className="stat card">
              <div className="stat-label">{tl("Weighted Forecast")}</div>
              <div className="stat-value">₹{money(board.weightedForecast)}</div>
              <div className="stat-sub">{tl("Expected Value × Win Probability")}</div>
            </div>
            <div className="stat card">
              <div className="stat-label">{tl("Won Revenue")}</div>
              <div className="stat-value pos">₹{money(board.wonValue)}</div>
              <div className="stat-sub">{tl("{wonLeads} deals won", { wonLeads: board.wonLeads })}{" "}· {tl("₹{lostValue} lost", { lostValue: money(board.lostValue) })}</div>
            </div>
            <div className="stat card">
              <div className="stat-label">{tl("Win Rate / Conversion")}</div>
              <div className="stat-value">{board.winRatePercent.toFixed(1)}%</div>
              <div className="stat-sub">{tl("Overall conversion: {conversionRate}% ({lostLeads} lost)", { conversionRate: board.conversionRate.toFixed(1), lostLeads: board.lostLeads })}</div>
            </div>
          </div>

          <Tabs
            tabs={[
              { id: "board", label: "Pipeline Board" },
              { id: "analytics", label: "Conversion Funnel & Lost Reasons" },
            ]}
            value={tab}
            onChange={setTab}
          />

          {tab === "board" ? (
            <div
              style={{
                display: "grid",
                gridTemplateColumns: "repeat(auto-fit, minmax(230px, 1fr))",
                gap: 12,
                alignItems: "start",
              }}
            >
              {board.stages.map((col) => (
                <div key={col.stage} className="card" style={{ background: "var(--surface-2)" }}>
                  <div className="card-head" style={{ background: "var(--surface)", borderRadius: "var(--radius) var(--radius) 0 0" }}>
                    <div>
                      <div className="row gap-sm">
                        <Badge tone={STAGE_TONE[col.stage]}>{col.stage}</Badge>
                        <strong className="small">{col.count}</strong>
                      </div>
                      <div className="small muted" style={{ marginTop: 4 }}>
                        ₹{money(col.totalValue)}
                        {col.stage !== "Won" && col.stage !== "Lost" && tl(" · Wtd ₹{weightedForecast}", { weightedForecast: money(col.weightedForecast) })}
                      </div>
                    </div>
                  </div>
                  <div className="card-body" style={{ padding: 10, display: "flex", flexDirection: "column", gap: 10 }}>
                    {col.leads.length === 0 ? (
                      <div className="small muted" style={{ padding: "8px 4px", textAlign: "center" }}>{tl("No opportunities")}</div>
                    ) : (
                      col.leads.map((lead) => (
                        <div
                          key={lead.id}
                          className="card"
                          style={{ padding: 10, boxShadow: "none", display: "flex", flexDirection: "column", gap: 6 }}
                        >
                          <div className="row" style={{ justifyContent: "space-between", gap: 6 }}>
                            <span className="mono small muted">{lead.code}</span>
                            <span className="small muted">{lead.probabilityPercent}%</span>
                          </div>
                          <div>
                            <strong style={{ fontSize: 13 }}>{lead.name}</strong>
                            {lead.companyName && <div className="small muted">{lead.companyName}</div>}
                          </div>
                          <div className="row" style={{ justifyContent: "space-between", fontSize: 12.5 }}>
                            <strong>₹{money(lead.expectedValue)}</strong>
                            <span className="muted">{tl("Wtd ₹{weightedValue}", { weightedValue: money(lead.weightedValue) })}</span>
                          </div>
                          {(lead.campaignCode || lead.expectedCloseDate || lead.salespersonName) && (
                            <div className="row wrap gap-sm small muted">
                              {lead.campaignCode && <Badge tone="info">{lead.campaignCode}</Badge>}
                              {lead.expectedCloseDate && <span>{tl("Close: {expectedCloseDate}", { expectedCloseDate: date(lead.expectedCloseDate) })}</span>}
                              {lead.salespersonName && <span>{lead.salespersonName}</span>}
                            </div>
                          )}
                          {lead.lostReason && (
                            <div className="small neg">{tl("Lost: {lostReason}", { lostReason: lead.lostReason })}</div>
                          )}
                          <div className="row gap-sm" style={{ justifyContent: "space-between", marginTop: 2 }}>
                            {lead.convertedCustomerId ? (
                              <Link className="small" href={`${c.path}/customers/${lead.convertedCustomerId}`}>
                                {tl("Customer 360 →")}
                              </Link>
                            ) : (
                              <span />
                            )}
                            {canEdit && (
                              <select
                                aria-label={tl("Move {code} stage", { code: lead.code })}
                                value={lead.stage}
                                disabled={act.busy}
                                style={{ width: "auto", minHeight: 28, padding: "2px 6px", fontSize: 12 }}
                                onChange={(e) => void updateStage(lead, e.target.value as LeadStage)}
                              >
                                {STAGES.map((st) => <option key={st} value={st}>{tl(st)}</option>)}
                              </select>
                            )}
                          </div>
                        </div>
                      ))
                    )}
                  </div>
                </div>
              ))}
            </div>
          ) : (
            <div className="grid grid-2">
              <div className="card">
                <div className="card-head"><h2>{tl("Conversion Funnel by Stage")}</h2></div>
                <div className="card-body stack">
                  {board.stages.map((col) => {
                    const pct = Math.min(100, Math.round((col.totalValue / maxStageValue) * 100));
                    return (
                      <div key={col.stage}>
                        <div className="row" style={{ justifyContent: "space-between", marginBottom: 4 }}>
                          <div className="row gap-sm">
                            <Badge tone={STAGE_TONE[col.stage]}>{col.stage}</Badge>
                            <span className="small muted">{tl("{count} deal(s)", { count: col.count })}</span>
                          </div>
                          <div className="small num">
                            <strong>₹{money(col.totalValue)}</strong>{" "}
                            <span className="muted">{tl("(Wtd ₹{weightedForecast})", { weightedForecast: money(col.weightedForecast) })}</span>
                          </div>
                        </div>
                        <div style={{ height: 8, background: "var(--surface-2)", borderRadius: 999, overflow: "hidden" }}>
                          <div
                            style={{
                              height: "100%",
                              width: `${pct}%`,
                              background: col.stage === "Won" ? "var(--good)" : col.stage === "Lost" ? "var(--bad)" : "var(--accent)",
                              borderRadius: 999,
                            }}
                          />
                        </div>
                      </div>
                    );
                  })}
                </div>
              </div>

              <div className="card">
                <div className="card-head"><h2>{tl("Lost Reasons Breakdown")}</h2></div>
                {board.lostReasons.length === 0 ? (
                  <Empty title="No lost opportunities recorded." />
                ) : (
                  <div className="table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>{tl("Lost Reason")}</th>
                          <th className="num">{tl("Deals")}</th>
                          <th className="num">{tl("Lost Value (₹)")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {board.lostReasons.map((r) => (
                          <tr key={r.reason}>
                            <td>{r.reason}</td>
                            <td className="num">{r.count}</td>
                            <td className="num">{money(r.totalValue)}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </div>
            </div>
          )}
        </>
      )}

      <Modal
        title={lostModal ? tl("Mark {code} as Lost", { code: lostModal.lead.code }) : ""}
        open={lostModal !== null}
        onClose={() => setLostModal(null)}
        footer={
          <>
            <Button onClick={() => setLostModal(null)}>{tl("Cancel")}</Button>
            <Button
              variant="danger"
              busy={act.busy}
              disabled={!lostModal?.reason.trim()}
              onClick={() => lostModal && void updateStage(lostModal.lead, "Lost", lostModal.reason.trim())}
            >
              {tl("Confirm Lost")}
            </Button>
          </>
        }
      >
        {lostModal && (
          <Field label="Lost Reason" required>
            <input
              value={lostModal.reason}
              placeholder={tl("Price too high, competitor selected, budget deferred…")}
              onChange={(e) => setLostModal({ ...lostModal, reason: e.target.value })}
            />
          </Field>
        )}
      </Modal>
    </div>
  );
}
