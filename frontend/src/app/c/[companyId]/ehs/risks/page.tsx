"use client";
import Link from "next/link";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";

type HazardStatus = "Open" | "Controlled" | "Closed";

type HazardRisk = {
  id: string;
  branchId: string;
  branchCode: string;
  branchName: string;
  code: string;
  area: string;
  hazard: string;
  likelihood: number;
  severity: number;
  inherentScore: number;
  inherentLevel: string;
  controls: string | null;
  residualLikelihood: number;
  residualSeverity: number;
  residualScore: number;
  residualLevel: string;
  reviewDueDate: string | null;
  reviewOverdue: boolean;
  status: HazardStatus;
  createdAt: string;
};

type HazardForm = {
  id: string | null;
  branchId: string;
  code: string;
  area: string;
  hazard: string;
  likelihood: number;
  severity: number;
  controls: string;
  residualLikelihood: number;
  residualSeverity: number;
  reviewDueDate: string;
  status: HazardStatus;
};

const LIKELIHOOD_LABELS: Record<number, string> = {
  1: "1 · Rare",
  2: "2 · Unlikely",
  3: "3 · Possible",
  4: "4 · Likely",
  5: "5 · Almost certain",
};

const SEVERITY_LABELS: Record<number, string> = {
  1: "1 · Negligible",
  2: "2 · Minor",
  3: "3 · Moderate",
  4: "4 · Major",
  5: "5 · Catastrophic",
};

function scoreLevel(score: number): string {
  if (score >= 15) return "Critical";
  if (score >= 12) return "High";
  if (score >= 6) return "Medium";
  return "Low";
}

function levelTone(level: string): "good" | "warn" | "bad" | "neutral" {
  if (level === "Critical" || level === "High") return "bad";
  if (level === "Medium") return "warn";
  return "good";
}

function cellColors(score: number): { bg: string; fg: string } {
  if (score >= 15) return { bg: "var(--bad-soft)", fg: "var(--bad)" };
  if (score >= 12) return { bg: "color-mix(in srgb, var(--bad) 18%, var(--warn-soft))", fg: "var(--bad)" };
  if (score >= 6) return { bg: "var(--warn-soft)", fg: "var(--warn)" };
  return { bg: "var(--good-soft)", fg: "var(--good)" };
}

export default function EhsRisksPage() {
  const c = useCompany();
  const canManage = c.has("ehs.manage");

  const [branchFilter, setBranchFilter] = useState("");
  const [statusFilter, setStatusFilter] = useState("");
  const [highRiskOnly, setHighRiskOnly] = useState(false);
  const [overdueOnly, setOverdueOnly] = useState(false);
  const [matrixMode, setMatrixMode] = useState<"residual" | "inherent">("residual");
  const [cellFilter, setCellFilter] = useState<{ l: number; s: number } | null>(null);

  const url = `${c.base}/ehs/hazards${qs({
    branchId: branchFilter,
    status: statusFilter,
    highRiskOnly: highRiskOnly || undefined,
    overdueOnly: overdueOnly || undefined,
  })}`;
  const hazards = useApi<HazardRisk[]>(url);
  const act = useAction();

  const [form, setForm] = useState<HazardForm | null>(null);

  const openNew = () => {
    act.setError(null);
    setForm({
      id: null,
      branchId: branchFilter || c.branches[0]?.id || "",
      code: "",
      area: "",
      hazard: "",
      likelihood: 3,
      severity: 3,
      controls: "",
      residualLikelihood: 2,
      residualSeverity: 2,
      reviewDueDate: todayIso(),
      status: "Open",
    });
  };

  const openEdit = (h: HazardRisk) => {
    act.setError(null);
    setForm({
      id: h.id,
      branchId: h.branchId,
      code: h.code,
      area: h.area,
      hazard: h.hazard,
      likelihood: h.likelihood,
      severity: h.severity,
      controls: h.controls ?? "",
      residualLikelihood: h.residualLikelihood,
      residualSeverity: h.residualSeverity,
      reviewDueDate: h.reviewDueDate ?? "",
      status: h.status,
    });
  };

  const save = () =>
    act.run(async () => {
      if (!form) return;
      const body = {
        branchId: form.branchId || null,
        code: form.code.trim() || null,
        area: form.area,
        hazard: form.hazard,
        likelihood: Number(form.likelihood),
        severity: Number(form.severity),
        controls: form.controls.trim() || null,
        residualLikelihood: Number(form.residualLikelihood),
        residualSeverity: Number(form.residualSeverity),
        reviewDueDate: form.reviewDueDate || null,
        status: form.status,
      };
      if (form.id) {
        await api<HazardRisk>(`${c.base}/ehs/hazards/${form.id}`, { method: "PUT", body });
      } else {
        await api<HazardRisk>(`${c.base}/ehs/hazards`, { method: "POST", body });
      }
      setForm(null);
      await hazards.reload();
    }, form?.id ? "Hazard updated." : "Hazard added.");

  const all = hazards.data ?? [];
  const activeForMatrix = all.filter((h) => h.status !== "Closed");
  const visible = cellFilter
    ? all.filter((h) =>
        matrixMode === "residual"
          ? h.residualLikelihood === cellFilter.l && h.residualSeverity === cellFilter.s
          : h.likelihood === cellFilter.l && h.severity === cellFilter.s,
      )
    : all;

  const highRiskCount = all.filter((h) => h.status !== "Closed" && h.residualScore >= 12).length;
  const overdueCount = all.filter((h) => h.reviewOverdue).length;
  const controlledCount = all.filter((h) => h.status === "Controlled" || h.status === "Closed").length;

  return (
    <div className="stack">
      <PageHeader
        title="Hazard & 5×5 Risk Matrix"
        subtitle="Identify workplace hazards, evaluate inherent and residual risk scores (Likelihood × Severity), and track control reviews."
        actions={
          <>
            <Link className="btn btn-secondary" href={`${c.path}/ehs`}>← EHS Overview</Link>
            {canManage && <Button variant="primary" onClick={openNew}>Add hazard</Button>}
          </>
        }
      />

      <Alert>{hazards.error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      <div className="grid grid-4">
        <div className="stat card">
          <div className="stat-label">Registered hazards</div>
          <div className="stat-value">{all.length}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">High / Critical residual (≥ 12)</div>
          <div className="stat-value neg">{highRiskCount}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Overdue reviews</div>
          <div className="stat-value">{overdueCount}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Controlled / Closed</div>
          <div className="stat-value pos">{controlledCount}</div>
        </div>
      </div>

      {/* 5x5 Risk Matrix Heatmap */}
      <div className="card">
        <div className="card-head">
          <div>
            <h2>5×5 Risk Matrix ({matrixMode === "residual" ? "Residual risk after controls" : "Inherent risk before controls"})</h2>
            <div className="small muted">Click any cell to filter the hazard register below. Closed hazards are excluded from cell counts.</div>
          </div>
          <div className="row gap-sm">
            {cellFilter && (
              <Button variant="ghost" onClick={() => setCellFilter(null)}>
                Clear cell ({cellFilter.l}×{cellFilter.s})
              </Button>
            )}
            <Button variant={matrixMode === "residual" ? "primary" : "secondary"} onClick={() => { setMatrixMode("residual"); setCellFilter(null); }}>
              Residual
            </Button>
            <Button variant={matrixMode === "inherent" ? "primary" : "secondary"} onClick={() => { setMatrixMode("inherent"); setCellFilter(null); }}>
              Inherent
            </Button>
          </div>
        </div>
        <div className="card-body table-wrap">
          <table style={{ tableLayout: "fixed" }}>
            <thead>
              <tr>
                <th style={{ width: 150 }}>Likelihood ↓ / Severity →</th>
                {[1, 2, 3, 4, 5].map((s) => (
                  <th key={s} style={{ textAlign: "center" }}>{SEVERITY_LABELS[s]}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {[5, 4, 3, 2, 1].map((l) => (
                <tr key={l}>
                  <td style={{ fontWeight: 600 }}>{LIKELIHOOD_LABELS[l]}</td>
                  {[1, 2, 3, 4, 5].map((s) => {
                    const score = l * s;
                    const count = activeForMatrix.filter((h) =>
                      matrixMode === "residual"
                        ? h.residualLikelihood === l && h.residualSeverity === s
                        : h.likelihood === l && h.severity === s,
                    ).length;
                    const colors = cellColors(score);
                    const active = cellFilter?.l === l && cellFilter?.s === s;
                    return (
                      <td key={s} style={{ padding: 4 }}>
                        <button
                          type="button"
                          onClick={() => setCellFilter(active ? null : { l, s })}
                          style={{
                            width: "100%",
                            padding: "10px 6px",
                            borderRadius: 6,
                            border: active ? "2px solid var(--accent)" : "1px solid var(--border)",
                            background: colors.bg,
                            color: colors.fg,
                            cursor: "pointer",
                            display: "flex",
                            flexDirection: "column",
                            alignItems: "center",
                            gap: 2,
                          }}
                        >
                          <span style={{ fontWeight: 700, fontSize: 15 }}>{count}</span>
                          <span style={{ fontSize: 11, opacity: 0.85 }}>score {score}</span>
                        </button>
                      </td>
                    );
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {/* Hazard Register */}
      <div className="card">
        <div className="card-head">
          <h2>Hazard register</h2>
          <div className="row wrap gap-sm">
            <select aria-label="Branch" value={branchFilter} onChange={(e) => setBranchFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All branches</option>
              {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
            </select>
            <select aria-label="Status" value={statusFilter} onChange={(e) => setStatusFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All statuses</option>
              <option value="Open">Open</option>
              <option value="Controlled">Controlled</option>
              <option value="Closed">Closed</option>
            </select>
            <label className="check small">
              <input type="checkbox" checked={highRiskOnly} onChange={(e) => setHighRiskOnly(e.target.checked)} />
              High-risk only (≥ 12)
            </label>
            <label className="check small">
              <input type="checkbox" checked={overdueOnly} onChange={(e) => setOverdueOnly(e.target.checked)} />
              Overdue reviews
            </label>
          </div>
        </div>

        {hazards.loading && !hazards.data ? (
          <Loading />
        ) : visible.length === 0 ? (
          <Empty title="No hazards match the selected filters." />
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Code</th>
                  <th>Branch &amp; Area</th>
                  <th>Hazard &amp; Controls</th>
                  <th>Inherent</th>
                  <th>Residual</th>
                  <th>Review due</th>
                  <th>Status</th>
                  <th className="num">Actions</th>
                </tr>
              </thead>
              <tbody>
                {visible.map((h) => (
                  <tr key={h.id}>
                    <td className="mono">{h.code}</td>
                    <td>
                      <strong>{h.area}</strong>
                      <div className="small muted">{h.branchCode}</div>
                    </td>
                    <td>
                      <div>{h.hazard}</div>
                      {h.controls && <div className="small muted">Controls: {h.controls}</div>}
                    </td>
                    <td>
                      <Badge tone={levelTone(h.inherentLevel)}>
                        {h.inherentScore} · {h.inherentLevel} ({h.likelihood}×{h.severity})
                      </Badge>
                    </td>
                    <td>
                      <Badge tone={levelTone(h.residualLevel)}>
                        {h.residualScore} · {h.residualLevel} ({h.residualLikelihood}×{h.residualSeverity})
                      </Badge>
                    </td>
                    <td>
                      {h.reviewDueDate ? date(h.reviewDueDate) : "—"}
                      {h.reviewOverdue && <> <Badge tone="bad">Overdue</Badge></>}
                    </td>
                    <td>
                      <Badge tone={h.status === "Closed" ? "neutral" : h.status === "Controlled" ? "good" : "warn"}>
                        {h.status}
                      </Badge>
                    </td>
                    <td className="num">
                      {canManage && <Button variant="ghost" onClick={() => openEdit(h)}>Edit</Button>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Add / Edit Hazard Modal */}
      <Modal
        title={form?.id ? `Edit hazard ${form.code}` : "Register workplace hazard"}
        open={form !== null}
        onClose={() => setForm(null)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setForm(null)}>Cancel</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void save()}>
              {form?.id ? "Save changes" : "Create hazard"}
            </Button>
          </>
        }
      >
        {form && (
          <div className="form-grid">
            <Field label="Branch" required>
              <select value={form.branchId} onChange={(e) => setForm({ ...form, branchId: e.target.value })}>
                {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
              </select>
            </Field>
            <Field label="Code" hint="Leave blank to auto-generate (HAZ-0001)">
              <input maxLength={40} value={form.code} placeholder="Auto" onChange={(e) => setForm({ ...form, code: e.target.value })} />
            </Field>
            <Field label="Area / Department" required>
              <input maxLength={140} value={form.area} placeholder="e.g. Chemical Store" onChange={(e) => setForm({ ...form, area: e.target.value })} />
            </Field>
            <Field label="Status">
              <select value={form.status} onChange={(e) => setForm({ ...form, status: e.target.value as HazardStatus })}>
                <option value="Open">Open</option>
                <option value="Controlled">Controlled</option>
                <option value="Closed">Closed</option>
              </select>
            </Field>
            <Field label="Hazard description" required wide>
              <input maxLength={300} value={form.hazard} placeholder="Describe the hazard and exposure mechanism" onChange={(e) => setForm({ ...form, hazard: e.target.value })} />
            </Field>
            <Field label="Inherent likelihood (1–5)">
              <select value={form.likelihood} onChange={(e) => setForm({ ...form, likelihood: Number(e.target.value) })}>
                {[1, 2, 3, 4, 5].map((n) => <option key={n} value={n}>{LIKELIHOOD_LABELS[n]}</option>)}
              </select>
            </Field>
            <Field label="Inherent severity (1–5)">
              <select value={form.severity} onChange={(e) => setForm({ ...form, severity: Number(e.target.value) })}>
                {[1, 2, 3, 4, 5].map((n) => <option key={n} value={n}>{SEVERITY_LABELS[n]}</option>)}
              </select>
            </Field>
            <Field label="Inherent risk score">
              <div style={{ paddingTop: 6 }}>
                <Badge tone={levelTone(scoreLevel(form.likelihood * form.severity))}>
                  {form.likelihood * form.severity} · {scoreLevel(form.likelihood * form.severity)}
                </Badge>
              </div>
            </Field>
            <Field label="Controls & mitigation measures" wide>
              <textarea maxLength={1500} value={form.controls} placeholder="Engineering controls, administrative SOPs, PPE" onChange={(e) => setForm({ ...form, controls: e.target.value })} />
            </Field>
            <Field label="Residual likelihood (1–5)">
              <select value={form.residualLikelihood} onChange={(e) => setForm({ ...form, residualLikelihood: Number(e.target.value) })}>
                {[1, 2, 3, 4, 5].map((n) => <option key={n} value={n}>{LIKELIHOOD_LABELS[n]}</option>)}
              </select>
            </Field>
            <Field label="Residual severity (1–5)">
              <select value={form.residualSeverity} onChange={(e) => setForm({ ...form, residualSeverity: Number(e.target.value) })}>
                {[1, 2, 3, 4, 5].map((n) => <option key={n} value={n}>{SEVERITY_LABELS[n]}</option>)}
              </select>
            </Field>
            <Field label="Residual risk score">
              <div style={{ paddingTop: 6 }}>
                <Badge tone={levelTone(scoreLevel(form.residualLikelihood * form.residualSeverity))}>
                  {form.residualLikelihood * form.residualSeverity} · {scoreLevel(form.residualLikelihood * form.residualSeverity)}
                </Badge>
              </div>
            </Field>
            <Field label="Next review due date">
              <input type="date" value={form.reviewDueDate} onChange={(e) => setForm({ ...form, reviewDueDate: e.target.value })} />
            </Field>
          </div>
        )}
      </Modal>
    </div>
  );
}
