"use client";
import Link from "next/link";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";

type EnvironmentalCategory = "Waste" | "Emissions" | "Water" | "HazardousMaterial" | "SafetyPermit";
type PermitStatus = "Active" | "RenewalPending" | "Expired" | "Closed";

type EnvironmentalPermit = {
  id: string;
  branchId: string;
  branchCode: string;
  branchName: string;
  permitNumber: string;
  name: string;
  authority: string;
  category: EnvironmentalCategory;
  issueDate: string;
  expiryDate: string;
  measurementSummary: string | null;
  status: PermitStatus;
  expiryAlert: "Valid" | "ExpiringSoon" | "Expired" | "Closed";
  daysUntilExpiry: number;
  notes: string | null;
  createdAt: string;
};

type PermitForm = {
  id: string | null;
  branchId: string;
  permitNumber: string;
  name: string;
  authority: string;
  category: EnvironmentalCategory;
  issueDate: string;
  expiryDate: string;
  measurementSummary: string;
  status: PermitStatus;
  notes: string;
};

const CATEGORY_LABEL: Record<EnvironmentalCategory, string> = {
  Waste: "Waste",
  Emissions: "Emissions",
  Water: "Water",
  HazardousMaterial: "Hazardous material",
  SafetyPermit: "Safety permit",
};

const STATUS_LABEL: Record<PermitStatus, string> = {
  Active: "Active",
  RenewalPending: "Renewal pending",
  Expired: "Expired",
  Closed: "Closed",
};

function expiryBadge(p: EnvironmentalPermit) {
  if (p.expiryAlert === "Closed") return <Badge tone="neutral">Closed</Badge>;
  if (p.expiryAlert === "Expired") {
    const ago = Math.abs(p.daysUntilExpiry);
    return <Badge tone="bad">{p.daysUntilExpiry < 0 ? `Expired (${ago}d ago)` : "Expired"}</Badge>;
  }
  if (p.expiryAlert === "ExpiringSoon") {
    return <Badge tone="warn">Expires in {p.daysUntilExpiry}d</Badge>;
  }
  return <Badge tone="good">Valid ({p.daysUntilExpiry}d left)</Badge>;
}

export default function EhsEnvironmentPage() {
  const c = useCompany();
  const canManage = c.has("ehs.manage");

  const [branchFilter, setBranchFilter] = useState("");
  const [categoryFilter, setCategoryFilter] = useState("");
  const [statusFilter, setStatusFilter] = useState("");
  const [alertFilter, setAlertFilter] = useState("");

  const url = `${c.base}/ehs/permits${qs({
    branchId: branchFilter,
    category: categoryFilter,
    status: statusFilter,
    expiryAlert: alertFilter,
  })}`;
  const permits = useApi<EnvironmentalPermit[]>(url);
  const act = useAction();

  const [form, setForm] = useState<PermitForm | null>(null);

  const openNew = () => {
    act.setError(null);
    const today = todayIso();
    const nextYearDate = new Date(Date.now() + 365 * 86_400_000);
    const nextYear = `${nextYearDate.getFullYear()}-${String(nextYearDate.getMonth() + 1).padStart(2, "0")}-${String(nextYearDate.getDate()).padStart(2, "0")}`;
    setForm({
      id: null,
      branchId: branchFilter || c.branches[0]?.id || "",
      permitNumber: "",
      name: "",
      authority: "",
      category: "SafetyPermit",
      issueDate: today,
      expiryDate: nextYear,
      measurementSummary: "",
      status: "Active",
      notes: "",
    });
  };

  const openEdit = (p: EnvironmentalPermit) => {
    act.setError(null);
    setForm({
      id: p.id,
      branchId: p.branchId,
      permitNumber: p.permitNumber,
      name: p.name,
      authority: p.authority,
      category: p.category,
      issueDate: p.issueDate,
      expiryDate: p.expiryDate,
      measurementSummary: p.measurementSummary ?? "",
      status: p.status,
      notes: p.notes ?? "",
    });
  };

  const save = () =>
    act.run(async () => {
      if (!form) return;
      const body = {
        branchId: form.branchId || null,
        permitNumber: form.permitNumber.trim() || null,
        name: form.name,
        authority: form.authority,
        category: form.category,
        issueDate: form.issueDate,
        expiryDate: form.expiryDate,
        measurementSummary: form.measurementSummary.trim() || null,
        status: form.status,
        notes: form.notes.trim() || null,
      };
      if (form.id) {
        await api<EnvironmentalPermit>(`${c.base}/ehs/permits/${form.id}`, { method: "PUT", body });
      } else {
        await api<EnvironmentalPermit>(`${c.base}/ehs/permits`, { method: "POST", body });
      }
      setForm(null);
      await permits.reload();
    }, form?.id ? "Permit updated." : "Environmental permit added.");

  const list = permits.data ?? [];
  const activeCount = list.filter((p) => p.status !== "Closed").length;
  const soonCount = list.filter((p) => p.expiryAlert === "ExpiringSoon").length;
  const expiredCount = list.filter((p) => p.expiryAlert === "Expired").length;
  const closedCount = list.filter((p) => p.status === "Closed").length;

  return (
    <div className="stack">
      <PageHeader
        title="Environmental Permits & Compliance"
        subtitle="Track statutory consents, waste & emissions authorizations, compliance measurements and renewal expiry alerts."
        actions={
          <>
            <Link className="btn btn-secondary" href={`${c.path}/ehs`}>← EHS Overview</Link>
            {canManage && <Button variant="primary" onClick={openNew}>Add permit</Button>}
          </>
        }
      />

      <Alert>{permits.error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      <div className="grid grid-4">
        <div className="stat card">
          <div className="stat-label">Active permits</div>
          <div className="stat-value">{activeCount}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Expiring ≤ 30 days</div>
          <div className="stat-value" style={{ color: soonCount > 0 ? "var(--warn)" : undefined }}>{soonCount}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Expired</div>
          <div className="stat-value neg">{expiredCount}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Closed</div>
          <div className="stat-value">{closedCount}</div>
        </div>
      </div>

      <div className="card">
        <div className="card-head">
          <h2>Permits &amp; monitoring register</h2>
          <div className="row wrap gap-sm">
            <select aria-label="Branch" value={branchFilter} onChange={(e) => setBranchFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All branches</option>
              {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
            </select>
            <select aria-label="Category" value={categoryFilter} onChange={(e) => setCategoryFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All categories</option>
              <option value="Waste">Waste</option>
              <option value="Emissions">Emissions</option>
              <option value="Water">Water</option>
              <option value="HazardousMaterial">Hazardous material</option>
              <option value="SafetyPermit">Safety permit</option>
            </select>
            <select aria-label="Status" value={statusFilter} onChange={(e) => setStatusFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All statuses</option>
              <option value="Active">Active</option>
              <option value="RenewalPending">Renewal pending</option>
              <option value="Expired">Expired</option>
              <option value="Closed">Closed</option>
            </select>
            <select aria-label="Expiry alert" value={alertFilter} onChange={(e) => setAlertFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All expiry states</option>
              <option value="Expired">Expired</option>
              <option value="ExpiringSoon">Expiring soon (≤ 30d)</option>
              <option value="Valid">Valid</option>
            </select>
          </div>
        </div>

        {permits.loading && !permits.data ? (
          <Loading />
        ) : list.length === 0 ? (
          <Empty title="No environmental permits recorded.">Add pollution control consents, hazardous waste authorizations or safety permits.</Empty>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Permit No.</th>
                  <th>Permit &amp; Authority</th>
                  <th>Category</th>
                  <th>Validity</th>
                  <th>Expiry countdown</th>
                  <th>Compliance measurements</th>
                  <th>Status</th>
                  <th className="num">Actions</th>
                </tr>
              </thead>
              <tbody>
                {list.map((p) => (
                  <tr key={p.id}>
                    <td className="mono">
                      {p.permitNumber}
                      <div className="small muted">{p.branchCode}</div>
                    </td>
                    <td>
                      <strong>{p.name}</strong>
                      <div className="small muted">{p.authority}</div>
                    </td>
                    <td><Badge tone="info">{CATEGORY_LABEL[p.category]}</Badge></td>
                    <td className="small">
                      <div>Issued: {date(p.issueDate)}</div>
                      <div>Expires: {date(p.expiryDate)}</div>
                    </td>
                    <td>{expiryBadge(p)}</td>
                    <td>
                      <div>{p.measurementSummary ?? "—"}</div>
                      {p.notes && <div className="small muted">{p.notes}</div>}
                    </td>
                    <td><Badge tone={p.status === "Active" ? "good" : p.status === "Expired" ? "bad" : p.status === "RenewalPending" ? "warn" : "neutral"}>{STATUS_LABEL[p.status]}</Badge></td>
                    <td className="num">
                      {canManage && <Button variant="ghost" onClick={() => openEdit(p)}>Edit</Button>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Add / Edit Permit Modal */}
      <Modal
        title={form?.id ? `Edit permit ${form.permitNumber}` : "Add environmental permit"}
        open={form !== null}
        onClose={() => setForm(null)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setForm(null)}>Cancel</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void save()}>
              {form?.id ? "Save changes" : "Create permit"}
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
            <Field label="Permit number" hint="Leave blank to auto-generate (ENV-0001)">
              <input maxLength={60} value={form.permitNumber} placeholder="e.g. TNPCB-CTO-2026" onChange={(e) => setForm({ ...form, permitNumber: e.target.value })} />
            </Field>
            <Field label="Permit name" required wide>
              <input maxLength={200} value={form.name} placeholder="e.g. Consent to Operate (Air & Water)" onChange={(e) => setForm({ ...form, name: e.target.value })} />
            </Field>
            <Field label="Issuing authority" required>
              <input maxLength={160} value={form.authority} placeholder="e.g. State Pollution Control Board" onChange={(e) => setForm({ ...form, authority: e.target.value })} />
            </Field>
            <Field label="Category" required>
              <select value={form.category} onChange={(e) => setForm({ ...form, category: e.target.value as EnvironmentalCategory })}>
                <option value="Waste">Waste</option>
                <option value="Emissions">Emissions</option>
                <option value="Water">Water</option>
                <option value="HazardousMaterial">Hazardous material</option>
                <option value="SafetyPermit">Safety permit</option>
              </select>
            </Field>
            <Field label="Issue date" required>
              <input type="date" value={form.issueDate} onChange={(e) => setForm({ ...form, issueDate: e.target.value })} />
            </Field>
            <Field label="Expiry date" required>
              <input type="date" value={form.expiryDate} onChange={(e) => setForm({ ...form, expiryDate: e.target.value })} />
            </Field>
            <Field label="Status">
              <select value={form.status} onChange={(e) => setForm({ ...form, status: e.target.value as PermitStatus })}>
                <option value="Active">Active</option>
                <option value="RenewalPending">Renewal pending</option>
                <option value="Expired">Expired</option>
                <option value="Closed">Closed</option>
              </select>
            </Field>
            <Field label="Compliance measurements summary" wide>
              <textarea
                maxLength={1000}
                value={form.measurementSummary}
                placeholder="Latest stack emissions, effluent BOD/COD, hazardous waste manifest totals"
                onChange={(e) => setForm({ ...form, measurementSummary: e.target.value })}
              />
            </Field>
            <Field label="Notes" wide>
              <textarea
                maxLength={1000}
                value={form.notes}
                placeholder="Renewal filing references, inspection conditions"
                onChange={(e) => setForm({ ...form, notes: e.target.value })}
              />
            </Field>
          </div>
        )}
      </Modal>
    </div>
  );
}
