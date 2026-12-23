"use client";
import { useState } from "react";
import Link from "@/components/Link";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Lead, LeadStage, PipelineSummary } from "@/lib/phase11Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

const STAGES: LeadStage[] = ["New", "Contacted", "Qualified", "Proposal", "Won", "Lost"];
const TONE: Record<LeadStage, "neutral" | "info" | "warn" | "good" | "bad"> = {
  New: "neutral", Contacted: "info", Qualified: "info", Proposal: "warn", Won: "good", Lost: "bad",
};

export default function CrmLeadsPage() {
  const tl = useT();
  const c = useCompany();
  const [stageFilter, setStageFilter] = useState("");
  const { data: leads, loading, error, reload } = useApi<Lead[]>(`${c.base}/crm/leads${stageFilter ? `?stage=${stageFilter}` : ""}`);
  const { data: pipeline, reload: reloadPipe } = useApi<PipelineSummary>(`${c.base}/crm/pipeline`);
  const act = useAction();

  const [editing, setEditing] = useState<Lead | "new" | null>(null);
  const [name, setName] = useState("");
  const [companyName, setCompanyName] = useState("");
  const [contactName, setContactName] = useState("");
  const [email, setEmail] = useState("");
  const [phone, setPhone] = useState("");
  const [stateCode, setStateCode] = useState("");
  const [gstin, setGstin] = useState("");
  const [source, setSource] = useState("Inbound");
  const [stage, setStage] = useState<LeadStage>("New");
  const [expectedValue, setExpectedValue] = useState("50000");
  const [probability, setProbability] = useState("25");
  const [expectedClose, setExpectedClose] = useState("");
  const [lostReason, setLostReason] = useState("");
  const [notes, setNotes] = useState("");

  const [activityLead, setActivityLead] = useState<Lead | null>(null);
  const [actKind, setActKind] = useState("Call");
  const [actSummary, setActSummary] = useState("");
  const [actFollowUp, setActFollowUp] = useState("");

  const openNew = () => {
    setEditing("new"); setName(""); setCompanyName(""); setContactName(""); setEmail(""); setPhone(""); setStateCode(""); setGstin("");
    setSource("Inbound"); setStage("New"); setExpectedValue("50000"); setProbability("25"); setExpectedClose(""); setLostReason(""); setNotes("");
  };
  const openEdit = (l: Lead) => {
    setEditing(l); setName(l.name); setCompanyName(l.companyName ?? ""); setContactName(l.contactName ?? "");
    setEmail(l.email ?? ""); setPhone(l.phone ?? ""); setStateCode(l.stateCode ?? ""); setGstin(l.gstin ?? "");
    setSource(l.source ?? ""); setStage(l.stage); setExpectedValue(String(l.expectedValue)); setProbability(String(l.probabilityPercent));
    setExpectedClose(l.expectedCloseDate ?? ""); setLostReason(l.lostReason ?? ""); setNotes(l.notes ?? "");
  };

  const save = async () => {
    const body = {
      name, companyName: companyName || null, contactName: contactName || null, email: email || null, phone: phone || null,
      stateCode: stateCode || null, gstin: gstin || null, source: source || null, stage,
      expectedValue: Number(expectedValue) || 0, probabilityPercent: Number(probability) || 0,
      expectedCloseDate: expectedClose || null, lostReason: lostReason || null, notes: notes || null,
    };
    const path = editing === "new" ? `${c.base}/crm/leads` : `${c.base}/crm/leads/${(editing as Lead).id}`;
    const res = await act.run(() => api<Lead>(path, { method: editing === "new" ? "POST" : "PUT", body: body }), tl("Lead saved."));
    if (res) { setEditing(null); reload(); reloadPipe(); }
  };

  const convert = async (l: Lead) => {
    const res = await act.run(() => api(`${c.base}/crm/leads/${l.id}/convert`, { method: "POST", body: {} }), tl("Converted {code} to Customer.", { code: l.code }));
    if (res) { reload(); reloadPipe(); }
  };

  const addActivity = async () => {
    if (!activityLead || !actSummary.trim()) return;
    const res = await act.run(() => api(`${c.base}/crm/leads/${activityLead.id}/activities`, {
      method: "POST", body: { kind: actKind, summary: actSummary, nextFollowUp: actFollowUp || null },
    }), tl("Activity logged."));
    if (res) { setActivityLead(null); setActSummary(""); setActFollowUp(""); reload(); }
  };

  return (
    <div className="stack">
      <PageHeader title="CRM — Leads & Sales Pipeline" subtitle="Opportunity tracking with weighted forecast and one-click customer conversion"
        actions={c.has("sales.create") && <Button variant="primary" onClick={openNew}>{tl("New lead")}</Button>} />
      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert kind="success">{act.notice}</Alert>}

      {pipeline && (
        <div className="grid grid-4">
          <div className="stat card"><div className="stat-label">{tl("Open leads")}</div><div className="stat-value">{pipeline.openLeads}</div></div>
          <div className="stat card"><div className="stat-label">{tl("Open pipeline value")}</div><div className="stat-value">{money(pipeline.totalOpenValue)}</div></div>
          <div className="stat card"><div className="stat-label">{tl("Weighted forecast")}</div><div className="stat-value">{money(pipeline.weightedOpenValue)}</div></div>
          <div className="stat card"><div className="stat-label">{tl("Won deals")}</div><div className="stat-value">{pipeline.wonLeads} / {pipeline.totalLeads}</div></div>
        </div>
      )}

      <div className="row wrap gap-sm">
        <Button variant={stageFilter === "" ? "primary" : "secondary"} onClick={() => setStageFilter("")}>{tl("All")}</Button>
        {STAGES.map((st) => <Button key={st} variant={stageFilter === st ? "primary" : "secondary"} onClick={() => setStageFilter(st)}>{st}</Button>)}
      </div>

      {loading ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Code")}</th><th>{tl("Lead / Opportunity")}</th><th>{tl("Contact")}</th><th>{tl("Stage")}</th><th className="num">{tl("Value")}</th><th className="num">{tl("Prob %")}</th><th className="num">{tl("Weighted")}</th><th>{tl("Close date")}</th><th /></tr></thead>
          <tbody>
            {(leads ?? []).length === 0 ? <tr><td colSpan={9} className="muted">{tl("No leads found.")}</td></tr> : (leads ?? []).map((l) => (
              <tr key={l.id}>
                <td className="mono">{l.code}</td>
                <td><strong>{l.name}</strong>{l.companyName && <div className="small muted">{l.companyName}</div>}</td>
                <td className="small">{l.contactName || "—"}{l.phone && <div className="muted">{l.phone}</div>}</td>
                <td><Badge tone={TONE[l.stage]}>{l.stage}</Badge></td>
                <td className="num">{money(l.expectedValue)}</td>
                <td className="num">{l.probabilityPercent}%</td>
                <td className="num">{money(l.weightedValue)}</td>
                <td>{l.expectedCloseDate ? date(l.expectedCloseDate) : "—"}</td>
                <td className="num">
                  <div className="row gap-sm" style={{ justifyContent: "flex-end" }}>
                    <Button variant="ghost" onClick={() => setActivityLead(l)}>{tl("Log ({count})", { count: l.activities.length })}</Button>
                    {c.has("sales.create") && <Button variant="ghost" onClick={() => openEdit(l)}>{tl("Edit")}</Button>}
                    {!l.convertedCustomerId && c.has("customers.manage") && l.stage !== "Lost" && (
                      <Button variant="secondary" busy={act.busy} onClick={() => void convert(l)}>{tl("Convert")}</Button>
                    )}
                    {l.convertedCustomerId && <Link href={`${c.path}/customers`} className="small">{tl("Customer ✓")}</Link>}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table></div></div>
      )}

      <Modal title={editing === "new" ? tl("New lead") : tl("Edit lead")} open={editing !== null} onClose={() => setEditing(null)}
        footer={<><Button onClick={() => setEditing(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button></>}>
        <div className="grid grid-2">
          <Field label="Opportunity name" required><input value={name} onChange={(e) => setName(e.target.value)} placeholder={tl("Annual Steel Supply")} /></Field>
          <Field label="Company name"><input value={companyName} onChange={(e) => setCompanyName(e.target.value)} /></Field>
          <Field label="Contact person"><input value={contactName} onChange={(e) => setContactName(e.target.value)} /></Field>
          <Field label="Phone"><input value={phone} onChange={(e) => setPhone(e.target.value)} /></Field>
          <Field label="Email"><input value={email} onChange={(e) => setEmail(e.target.value)} /></Field>
          <Field label="GSTIN"><input value={gstin} onChange={(e) => setGstin(e.target.value)} /></Field>
          <Field label="State code (2 digits)"><input value={stateCode} onChange={(e) => setStateCode(e.target.value)} placeholder="33" /></Field>
          <Field label="Source"><input value={source} onChange={(e) => setSource(e.target.value)} placeholder={tl("Referral / Website / IndiaMART")} /></Field>
          <Field label="Stage"><select value={stage} onChange={(e) => setStage(e.target.value as LeadStage)}>{STAGES.map((s) => <option key={s} value={s}>{tl(s)}</option>)}</select></Field>
          <Field label="Expected value (₹)"><input type="number" value={expectedValue} onChange={(e) => setExpectedValue(e.target.value)} /></Field>
          <Field label="Probability %"><input type="number" min="0" max="100" value={probability} onChange={(e) => setProbability(e.target.value)} /></Field>
          <Field label="Expected close date"><input type="date" value={expectedClose} onChange={(e) => setExpectedClose(e.target.value)} /></Field>
          {stage === "Lost" && <Field label="Lost reason" required wide><input value={lostReason} onChange={(e) => setLostReason(e.target.value)} /></Field>}
          <Field label="Notes" wide><textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
        </div>
      </Modal>

      <Modal title={activityLead ? tl("Activities — {name}", { name: activityLead.name }) : ""} open={activityLead !== null} onClose={() => setActivityLead(null)}
        footer={<><Button onClick={() => setActivityLead(null)}>{tl("Close")}</Button><Button variant="primary" busy={act.busy} onClick={() => void addActivity()}>{tl("Add activity")}</Button></>}>
        <div className="stack">
          <div className="grid grid-2">
            <Field label="Kind"><select value={actKind} onChange={(e) => setActKind(e.target.value)}><option value="Call">{tl("Call")}</option><option value="Meeting">{tl("Meeting")}</option><option value="Email">{tl("Email")}</option><option value="Demo">{tl("Demo")}</option><option value="Note">{tl("Note")}</option></select></Field>
            <Field label="Next follow-up"><input type="date" value={actFollowUp} onChange={(e) => setActFollowUp(e.target.value)} /></Field>
          </div>
          <Field label="Summary" required><textarea rows={2} value={actSummary} onChange={(e) => setActSummary(e.target.value)} placeholder={tl("Discussed pricing and delivery schedule…")} /></Field>
          {(activityLead?.activities ?? []).length > 0 && (
            <div className="stack">
              <h3>{tl("History")}</h3>
              {activityLead!.activities.map((a) => (
                <div key={a.id} className="small" style={{ borderLeft: "2px solid var(--border-strong)", paddingLeft: 10 }}>
                  <strong>{tl(a.kind)}</strong> · {a.summary}
                  {a.nextFollowUp && <div className="muted">{tl("Follow-up: {nextFollowUp}", { nextFollowUp: date(a.nextFollowUp) })}</div>}
                </div>
              ))}
            </div>
          )}
        </div>
      </Modal>
    </div>
  );
}
