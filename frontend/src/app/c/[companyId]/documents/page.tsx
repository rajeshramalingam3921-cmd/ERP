"use client";
import { Suspense, useMemo, useRef, useState } from "react";
import { api, download, qs } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";

type DocumentCategory = "Finance" | "Procurement" | "Manufacturing" | "Engineering" | "Quality" | "Hr" | "Ehs" | "Legal" | "Partner";
type DocumentAccessScope = "Company" | "RoleRestricted" | "Confidential";
type ControlledDocumentStatus = "Draft" | "InReview" | "Published" | "Archived";
type DocumentVersionStatus = "Draft" | "InReview" | "Published" | "Superseded" | "Rejected";
type ExpiryAlert = "Valid" | "ExpiringSoon" | "Expired";

type DocumentVersion = {
  id: string;
  versionNo: number;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  sha256: string;
  revisionNotes: string | null;
  status: DocumentVersionStatus;
  uploadedBy: string;
  uploadedByName: string | null;
  uploadedAt: string;
};

type DocumentAuditEvent = {
  id: string;
  versionNo: number | null;
  action: string;
  actorUserId: string;
  actorUserName: string | null;
  detail: string | null;
  occurredAt: string;
};

type ControlledDocumentSummary = {
  id: string;
  docNumber: string;
  title: string;
  category: DocumentCategory;
  tags: string | null;
  description: string | null;
  linkedEntityType: string | null;
  linkedEntityId: string | null;
  accessScope: DocumentAccessScope;
  requiredPermission: string | null;
  currentVersionNo: number;
  status: ControlledDocumentStatus;
  expiryDate: string | null;
  expiryAlert: ExpiryAlert;
  daysUntilExpiry: number | null;
  renewalOwnerUserId: string | null;
  renewalOwnerName: string | null;
  checkedOutBy: string | null;
  checkedOutByName: string | null;
  checkedOutAt: string | null;
  approvedBy: string | null;
  approvedByName: string | null;
  approvedAt: string | null;
  rejectionNotes: string | null;
  createdBy: string | null;
  createdByName: string | null;
  createdAt: string;
  updatedAt: string | null;
  currentFileName: string | null;
  currentContentType: string | null;
  currentSizeBytes: number;
  currentSha256: string | null;
  currentUploadedBy: string | null;
  currentUploadedByName: string | null;
  currentUploadedAt: string | null;
  versionCount: number;
};

type ControlledDocumentDetail = Omit<
  ControlledDocumentSummary,
  "currentFileName" | "currentContentType" | "currentSizeBytes" | "currentSha256" | "currentUploadedBy" | "currentUploadedByName" | "currentUploadedAt" | "versionCount"
> & {
  versions: DocumentVersion[];
  auditEvents: DocumentAuditEvent[];
};

const CATEGORIES: { id: DocumentCategory; label: string }[] = [
  { id: "Finance", label: "Finance" },
  { id: "Procurement", label: "Procurement" },
  { id: "Manufacturing", label: "Manufacturing" },
  { id: "Engineering", label: "Engineering" },
  { id: "Quality", label: "Quality" },
  { id: "Hr", label: "HR" },
  { id: "Ehs", label: "EHS" },
  { id: "Legal", label: "Legal" },
  { id: "Partner", label: "Partner" },
];

const STATUS_META: Record<ControlledDocumentStatus, { label: string; tone: "neutral" | "warn" | "good" | "bad" | "info" }> = {
  Draft: { label: "Draft", tone: "neutral" },
  InReview: { label: "In review", tone: "warn" },
  Published: { label: "Published", tone: "good" },
  Archived: { label: "Archived", tone: "neutral" },
};

const VERSION_STATUS_META: Record<DocumentVersionStatus, { label: string; tone: "neutral" | "warn" | "good" | "bad" | "info" }> = {
  Draft: { label: "Draft", tone: "neutral" },
  InReview: { label: "In review", tone: "warn" },
  Published: { label: "Published", tone: "good" },
  Superseded: { label: "Superseded", tone: "info" },
  Rejected: { label: "Rejected", tone: "bad" },
};

const SCOPE_META: Record<DocumentAccessScope, { label: string; tone: "neutral" | "warn" | "bad" | "info" }> = {
  Company: { label: "Company", tone: "neutral" },
  RoleRestricted: { label: "Role restricted", tone: "info" },
  Confidential: { label: "Confidential", tone: "bad" },
};

const EXPIRY_META: Record<ExpiryAlert, { label: string; tone: "good" | "warn" | "bad" }> = {
  Valid: { label: "Valid", tone: "good" },
  ExpiringSoon: { label: "Expiring soon", tone: "warn" },
  Expired: { label: "Expired", tone: "bad" },
};

const ACCEPTED_EXTENSIONS = ".pdf,.png,.jpg,.jpeg,.webp,.doc,.docx,.xls,.xlsx,.csv,.txt,.dxf,.dwg,.step,.stp,.iges,.zip";

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

function readFileAsBase64(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      const result = typeof reader.result === "string" ? reader.result : "";
      const idx = result.indexOf(",");
      resolve(idx >= 0 ? result.slice(idx + 1) : result);
    };
    reader.onerror = () => reject(new Error("Could not read the selected file."));
    reader.readAsDataURL(file);
  });
}

type UploadDraft = {
  title: string;
  docNumber: string;
  category: DocumentCategory;
  accessScope: DocumentAccessScope;
  requiredPermission: string;
  expiryDate: string;
  linkedEntityType: string;
  linkedEntityId: string;
  tags: string;
  description: string;
  revisionNotes: string;
  fileName: string;
  contentType: string;
  contentBase64: string;
  fileSize: number;
};

const emptyDraft = (category: DocumentCategory = "Engineering"): UploadDraft => ({
  title: "",
  docNumber: "",
  category,
  accessScope: "Company",
  requiredPermission: "",
  expiryDate: "",
  linkedEntityType: "",
  linkedEntityId: "",
  tags: "",
  description: "",
  revisionNotes: "",
  fileName: "",
  contentType: "",
  contentBase64: "",
  fileSize: 0,
});

type MainTab = "library" | "pending" | "expiring" | "archived";
type DetailTab = "versions" | "audit";

function DocumentsView() {
  const c = useCompany();
  const { me } = useAuth();
  const currentUserId = me?.user.id ?? null;

  const [tab, setTab] = useState<MainTab>("library");
  const [category, setCategory] = useState<DocumentCategory | "">("");
  const [statusFilter, setStatusFilter] = useState<ControlledDocumentStatus | "">("");
  const [search, setSearch] = useState("");
  const [expiringDays, setExpiringDays] = useState(30);

  const listPath = useMemo(() => {
    if (tab === "expiring") return `${c.base}/documents/expiring${qs({ days: expiringDays })}`;
    const resolvedStatus: ControlledDocumentStatus | undefined =
      tab === "pending" ? "InReview" : tab === "archived" ? "Archived" : statusFilter || undefined;
    return `${c.base}/documents${qs({
      category: category || undefined,
      status: resolvedStatus,
      search: search.trim() || undefined,
    })}`;
  }, [c.base, tab, category, statusFilter, search, expiringDays]);

  const { data: docs, error, loading, reload } = useApi<ControlledDocumentSummary[]>(listPath);
  const { data: allDocs, reload: reloadAll } = useApi<ControlledDocumentSummary[]>(`${c.base}/documents`);

  const [selectedId, setSelectedId] = useState<string | null>(null);
  const { data: detail, error: detailError, loading: detailLoading, reload: reloadDetail } = useApi<ControlledDocumentDetail>(
    selectedId ? `${c.base}/documents/${selectedId}` : null
  );
  const [detailTab, setDetailTab] = useState<DetailTab>("versions");

  const [uploadDraft, setUploadDraft] = useState<UploadDraft | null>(null);
  const [dragActive, setDragActive] = useState(false);
  const fileInputRef = useRef<HTMLInputElement>(null);

  const [newVerOpen, setNewVerOpen] = useState(false);
  const [newVerFile, setNewVerFile] = useState<{ fileName: string; contentType: string; contentBase64: string; size: number } | null>(null);
  const [newVerNotes, setNewVerNotes] = useState("");
  const [newVerExpiry, setNewVerExpiry] = useState("");

  const [rejectOpen, setRejectOpen] = useState(false);
  const [rejectNotes, setRejectNotes] = useState("");
  const [approveNotes, setApproveNotes] = useState("");

  const act = useAction();
  const canManage = c.has("documents.manage");
  const canApprove = c.has("documents.approve");

  const stats = useMemo(() => {
    const list = allDocs ?? [];
    return {
      total: list.length,
      published: list.filter((d) => d.status === "Published").length,
      inReview: list.filter((d) => d.status === "InReview").length,
      expiring: list.filter((d) => d.status !== "Archived" && (d.expiryAlert === "Expired" || d.expiryAlert === "ExpiringSoon")).length,
    };
  }, [allDocs]);

  const refreshEverything = async () => {
    await Promise.all([reload(), reloadAll(), selectedId ? reloadDetail() : Promise.resolve()]);
  };

  const handleSelectFile = async (file: File | null | undefined, target: "create" | "version") => {
    if (!file) return;
    try {
      const b64 = await readFileAsBase64(file);
      if (target === "create") {
        setUploadDraft((prev) =>
          prev
            ? {
                ...prev,
                fileName: file.name,
                contentType: file.type || "application/octet-stream",
                contentBase64: b64,
                fileSize: file.size,
                title: prev.title || file.name.replace(/\.[^.]+$/, ""),
              }
            : prev
        );
      } else {
        setNewVerFile({ fileName: file.name, contentType: file.type || "application/octet-stream", contentBase64: b64, size: file.size });
      }
    } catch {
      act.setError("Could not read the selected file.");
    }
  };

  const createDocument = () =>
    act.run(async () => {
      if (!uploadDraft) return;
      if (!uploadDraft.title.trim()) {
        act.setError("Document title is required.");
        return;
      }
      if (!uploadDraft.contentBase64 || !uploadDraft.fileName) {
        act.setError("Select a file to upload.");
        return;
      }
      const created = await api<ControlledDocumentDetail>(`${c.base}/documents`, {
        method: "POST",
        body: {
          docNumber: uploadDraft.docNumber.trim() || null,
          title: uploadDraft.title.trim(),
          category: uploadDraft.category,
          accessScope: uploadDraft.accessScope,
          requiredPermission: uploadDraft.accessScope === "RoleRestricted" ? uploadDraft.requiredPermission.trim() : null,
          expiryDate: uploadDraft.expiryDate || null,
          linkedEntityType: uploadDraft.linkedEntityType.trim() || null,
          linkedEntityId: uploadDraft.linkedEntityId.trim() || null,
          tags: uploadDraft.tags.trim() || null,
          description: uploadDraft.description.trim() || null,
          revisionNotes: uploadDraft.revisionNotes.trim() || null,
          fileName: uploadDraft.fileName,
          contentType: uploadDraft.contentType,
          contentBase64: uploadDraft.contentBase64,
        },
      });
      setUploadDraft(null);
      setSelectedId(created.id);
      setDetailTab("versions");
      await refreshEverything();
    }, "Controlled document uploaded.");

  const uploadNewVersion = () =>
    act.run(async () => {
      if (!detail || !newVerFile) {
        act.setError("Select a file for the new version.");
        return;
      }
      await api<ControlledDocumentDetail>(`${c.base}/documents/${detail.id}/versions`, {
        method: "POST",
        body: {
          fileName: newVerFile.fileName,
          contentType: newVerFile.contentType,
          contentBase64: newVerFile.contentBase64,
          revisionNotes: newVerNotes.trim() || null,
          expiryDate: newVerExpiry || null,
        },
      });
      setNewVerOpen(false);
      setNewVerFile(null);
      setNewVerNotes("");
      setNewVerExpiry("");
      await refreshEverything();
    }, "New version uploaded.");

  const runDocPost = (path: string, body: unknown, msg: string) =>
    act.run(async () => {
      await api<ControlledDocumentDetail>(path, { method: "POST", body });
      await refreshEverything();
    }, msg);

  const handleDownload = (docId: string, versionNo: number, fileName: string) =>
    act.run(async () => {
      await download(`${c.base}/documents/${docId}/versions/${versionNo}/download`, fileName);
      if (selectedId === docId) await reloadDetail();
    });

  const currentVersion = detail?.versions.find((v) => v.versionNo === detail.currentVersionNo) ?? null;
  const isCheckedOutByMe = !!detail?.checkedOutBy && detail.checkedOutBy === currentUserId;
  const isCheckedOutByOther = !!detail?.checkedOutBy && detail.checkedOutBy !== currentUserId;
  const isSelfUploader = !!currentVersion && currentVersion.uploadedBy === currentUserId;

  const filteredDocs = useMemo(() => {
    const list = docs ?? [];
    if (tab !== "expiring") return list;
    return list.filter((d) => {
      if (category && d.category !== category) return false;
      if (search.trim()) {
        const q = search.trim().toLowerCase();
        return d.docNumber.toLowerCase().includes(q) || d.title.toLowerCase().includes(q) || (d.tags ?? "").toLowerCase().includes(q);
      }
      return true;
    });
  }, [docs, tab, category, search]);

  return (
    <div className="stack">
      <PageHeader
        title="Controlled Document Management"
        subtitle="Versioned policies, SOPs, certificates, contracts and specifications with server-side RBAC, checkout locks, maker-checker approval, expiry tracking and immutable audit logs."
        actions={
          canManage && (
            <Button variant="primary" onClick={() => { act.setError(null); setUploadDraft(emptyDraft(category || "Engineering")); }}>
              + Upload document
            </Button>
          )
        }
      />

      <Alert kind="success">{act.notice}</Alert>
      <Alert>{error ?? (!uploadDraft && !selectedId ? act.error : null)}</Alert>

      <div className="grid grid-4">
        <div className="card stat">
          <div className="stat-label">Accessible documents</div>
          <div className="stat-value">{stats.total}</div>
          <div className="stat-sub">Filtered by your access scope</div>
        </div>
        <div className="card stat">
          <div className="stat-label">Published &amp; active</div>
          <div className="stat-value pos">{stats.published}</div>
          <div className="stat-sub">Approved controlled copies</div>
        </div>
        <div className="card stat">
          <div className="stat-label">Pending review</div>
          <div className="stat-value">{stats.inReview}</div>
          <div className="stat-sub">Awaiting approver sign-off</div>
        </div>
        <div className="card stat">
          <div className="stat-label">Expiring / expired</div>
          <div className={`stat-value ${stats.expiring > 0 ? "neg" : ""}`}>{stats.expiring}</div>
          <div className="stat-sub">Within 30 days or past due</div>
        </div>
      </div>

      <Tabs<MainTab>
        value={tab}
        onChange={setTab}
        tabs={[
          { id: "library", label: "Document Library" },
          { id: "pending", label: `Pending Review (${stats.inReview})` },
          { id: "expiring", label: `Expiring Soon (${stats.expiring})` },
          { id: "archived", label: "Archived" },
        ]}
      />

      <div className="filters">
        <Field label="Category">
          <select value={category} onChange={(e) => setCategory(e.target.value as DocumentCategory | "")}>
            <option value="">All categories</option>
            {CATEGORIES.map((cat) => (
              <option key={cat.id} value={cat.id}>{cat.label}</option>
            ))}
          </select>
        </Field>
        {tab === "library" && (
          <Field label="Status">
            <select value={statusFilter} onChange={(e) => setStatusFilter(e.target.value as ControlledDocumentStatus | "")}>
              <option value="">All statuses</option>
              <option value="Draft">Draft</option>
              <option value="InReview">In review</option>
              <option value="Published">Published</option>
              <option value="Archived">Archived</option>
            </select>
          </Field>
        )}
        {tab === "expiring" && (
          <Field label="Window">
            <select value={expiringDays} onChange={(e) => setExpiringDays(Number(e.target.value))}>
              <option value={15}>Next 15 days</option>
              <option value={30}>Next 30 days</option>
              <option value={60}>Next 60 days</option>
              <option value={90}>Next 90 days</option>
            </select>
          </Field>
        )}
        <Field label="Search" wide={false}>
          <input placeholder="Doc #, title, or tags…" value={search} onChange={(e) => setSearch(e.target.value)} />
        </Field>
      </div>

      {loading && !docs ? (
        <Loading />
      ) : filteredDocs.length === 0 ? (
        <Empty title="No matching documents found.">
          {canManage ? "Upload a controlled document to start tracking versions and approvals." : "Adjust your filters or check with a document owner."}
        </Empty>
      ) : (
        <div className="card">
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Doc #</th>
                  <th>Title</th>
                  <th>Category</th>
                  <th>Ver</th>
                  <th>Status</th>
                  <th>Access</th>
                  <th>Expiry</th>
                  <th>Lock</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody>
                {filteredDocs.map((d) => (
                  <tr key={d.id} className="clickable" onClick={() => { act.setError(null); setSelectedId(d.id); setDetailTab("versions"); }}>
                    <td className="mono">{d.docNumber}</td>
                    <td>
                      <div><strong>{d.title}</strong></div>
                      <div className="small muted">
                        {d.currentFileName ?? "—"} {d.currentSizeBytes > 0 && `· ${formatBytes(d.currentSizeBytes)}`}
                        {d.tags && ` · ${d.tags}`}
                      </div>
                    </td>
                    <td><Badge tone="neutral">{d.category}</Badge></td>
                    <td className="mono">v{d.currentVersionNo}</td>
                    <td><Badge tone={STATUS_META[d.status].tone}>{STATUS_META[d.status].label}</Badge></td>
                    <td><Badge tone={SCOPE_META[d.accessScope].tone}>{SCOPE_META[d.accessScope].label}</Badge></td>
                    <td>
                      {d.expiryDate ? (
                        <div className="row gap-sm">
                          <span>{date(d.expiryDate)}</span>
                          <Badge tone={EXPIRY_META[d.expiryAlert].tone}>{EXPIRY_META[d.expiryAlert].label}</Badge>
                        </div>
                      ) : (
                        <span className="muted">—</span>
                      )}
                    </td>
                    <td>
                      {d.checkedOutBy ? (
                        <Badge tone="warn">Locked: {d.checkedOutByName ?? "User"}</Badge>
                      ) : (
                        <span className="small muted">Unlocked</span>
                      )}
                    </td>
                    <td onClick={(e) => e.stopPropagation()}>
                      <div className="row gap-sm">
                        <Button variant="ghost" onClick={() => { act.setError(null); setSelectedId(d.id); setDetailTab("versions"); }}>Inspect</Button>
                        {d.currentFileName && (
                          <Button variant="secondary" onClick={() => void handleDownload(d.id, d.currentVersionNo, d.currentFileName ?? `${d.docNumber}.bin`)}>
                            Download
                          </Button>
                        )}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* Upload Document Modal */}
      <Modal
        size="lg"
        title="Upload controlled document"
        open={uploadDraft !== null}
        onClose={() => setUploadDraft(null)}
        footer={
          <>
            <Button onClick={() => setUploadDraft(null)}>Cancel</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void createDocument()}>Upload v1</Button>
          </>
        }
      >
        {uploadDraft && (
          <div className="stack">
            <Alert>{act.error}</Alert>
            <div
              onDragOver={(e) => { e.preventDefault(); setDragActive(true); }}
              onDragLeave={() => setDragActive(false)}
              onDrop={(e) => {
                e.preventDefault();
                setDragActive(false);
                void handleSelectFile(e.dataTransfer.files?.[0], "create");
              }}
              style={{
                border: `2px dashed ${dragActive ? "var(--accent)" : "var(--border-strong)"}`,
                borderRadius: "var(--radius)",
                padding: "18px",
                textAlign: "center",
                background: dragActive ? "var(--accent-soft)" : "var(--surface-2)",
              }}
            >
              <input
                ref={fileInputRef}
                type="file"
                accept={ACCEPTED_EXTENSIONS}
                style={{ display: "none" }}
                onChange={(e) => void handleSelectFile(e.target.files?.[0], "create")}
              />
              {uploadDraft.fileName ? (
                <div className="stack">
                  <div><strong>{uploadDraft.fileName}</strong> <span className="muted">({formatBytes(uploadDraft.fileSize)})</span></div>
                  <div><Button onClick={() => fileInputRef.current?.click()}>Choose different file</Button></div>
                </div>
              ) : (
                <div className="stack">
                  <div className="muted">Drag and drop a file here, or click below to select one (max 10 MB).</div>
                  <div className="small muted">Allowed: PDF, PNG, JPG, WebP, Office (DOC/DOCX/XLS/XLSX), CSV, TXT, CAD (DXF/DWG/STEP/STP/IGES), ZIP</div>
                  <div><Button onClick={() => fileInputRef.current?.click()}>Choose file</Button></div>
                </div>
              )}
            </div>

            <div className="form-grid">
              <Field label="Title" required>
                <input value={uploadDraft.title} maxLength={200} onChange={(e) => setUploadDraft({ ...uploadDraft, title: e.target.value })} />
              </Field>
              <Field label="Document Number" hint="Leave blank to auto-number (DOC-xxxx / DRW-xxxx)">
                <input value={uploadDraft.docNumber} maxLength={50} placeholder="Auto-generated" onChange={(e) => setUploadDraft({ ...uploadDraft, docNumber: e.target.value })} />
              </Field>
              <Field label="Category" required>
                <select value={uploadDraft.category} onChange={(e) => setUploadDraft({ ...uploadDraft, category: e.target.value as DocumentCategory })}>
                  {CATEGORIES.map((cat) => <option key={cat.id} value={cat.id}>{cat.label}</option>)}
                </select>
              </Field>
              <Field label="Access Scope" required>
                <select value={uploadDraft.accessScope} onChange={(e) => setUploadDraft({ ...uploadDraft, accessScope: e.target.value as DocumentAccessScope })}>
                  <option value="Company">Company (all documents.view holders)</option>
                  <option value="RoleRestricted">Role restricted (specific permissions)</option>
                  <option value="Confidential">Confidential (creator &amp; approvers only)</option>
                </select>
              </Field>
              {uploadDraft.accessScope === "RoleRestricted" && (
                <Field label="Required Permissions" required hint="Comma-separated permission codes, e.g. hr.personal,payroll.view">
                  <input value={uploadDraft.requiredPermission} maxLength={200} onChange={(e) => setUploadDraft({ ...uploadDraft, requiredPermission: e.target.value })} />
                </Field>
              )}
              <Field label="Expiry / Review Date">
                <input type="date" value={uploadDraft.expiryDate} onChange={(e) => setUploadDraft({ ...uploadDraft, expiryDate: e.target.value })} />
              </Field>
              <Field label="Tags" hint="Comma-separated keywords">
                <input value={uploadDraft.tags} maxLength={400} placeholder="iso9001, sop, safety" onChange={(e) => setUploadDraft({ ...uploadDraft, tags: e.target.value })} />
              </Field>
              <Field label="Linked Entity Type" hint="Optional (item, bom, project, employee, customer, supplier)">
                <input value={uploadDraft.linkedEntityType} maxLength={60} placeholder="e.g. item" onChange={(e) => setUploadDraft({ ...uploadDraft, linkedEntityType: e.target.value })} />
              </Field>
              <Field label="Linked Entity ID" hint="Optional UUID of linked record">
                <input value={uploadDraft.linkedEntityId} placeholder="UUID" onChange={(e) => setUploadDraft({ ...uploadDraft, linkedEntityId: e.target.value })} />
              </Field>
            </div>
            <Field label="Description">
              <textarea rows={2} maxLength={2000} value={uploadDraft.description} onChange={(e) => setUploadDraft({ ...uploadDraft, description: e.target.value })} />
            </Field>
            <Field label="Initial Revision Notes">
              <input value={uploadDraft.revisionNotes} maxLength={1000} placeholder="e.g. Initial draft for review" onChange={(e) => setUploadDraft({ ...uploadDraft, revisionNotes: e.target.value })} />
            </Field>
          </div>
        )}
      </Modal>

      {/* Document Detail Drawer / Modal */}
      <Modal
        size="lg"
        title={detail ? `${detail.docNumber} · ${detail.title}` : "Document details"}
        open={selectedId !== null}
        onClose={() => { setSelectedId(null); setNewVerOpen(false); setRejectOpen(false); }}
        footer={<Button onClick={() => setSelectedId(null)}>Close</Button>}
      >
        {detailLoading && !detail ? (
          <Loading />
        ) : detailError ? (
          <Alert>{detailError}</Alert>
        ) : detail ? (
          <div className="stack">
            <Alert>{act.error}</Alert>
            {detail.rejectionNotes && (
              <Alert kind="warning">
                <strong>Returned from review:</strong> {detail.rejectionNotes}
              </Alert>
            )}
            {detail.checkedOutBy && (
              <Alert kind="info">
                Checked out by <strong>{detail.checkedOutByName ?? "another user"}</strong> on {dateTime(detail.checkedOutAt)}.
              </Alert>
            )}

            <div className="row wrap gap-sm">
              <Badge tone={STATUS_META[detail.status].tone}>{STATUS_META[detail.status].label}</Badge>
              <Badge tone="neutral">{detail.category}</Badge>
              <Badge tone={SCOPE_META[detail.accessScope].tone}>{SCOPE_META[detail.accessScope].label}</Badge>
              <Badge tone="info">Current: v{detail.currentVersionNo}</Badge>
              {detail.expiryDate && (
                <Badge tone={EXPIRY_META[detail.expiryAlert].tone}>
                  Expires {date(detail.expiryDate)} ({EXPIRY_META[detail.expiryAlert].label})
                </Badge>
              )}
            </div>

            {detail.description && <p className="muted" style={{ margin: 0 }}>{detail.description}</p>}

            <dl className="meta-list small">
              <dt>Owner / Creator</dt><dd>{detail.createdByName ?? "—"} · {dateTime(detail.createdAt)}</dd>
              {detail.approvedBy && (<><dt>Last Approved</dt><dd>{detail.approvedByName ?? "—"} · {dateTime(detail.approvedAt)}</dd></>)}
              {detail.tags && (<><dt>Tags</dt><dd>{detail.tags}</dd></>)}
              {detail.requiredPermission && (<><dt>Required Permissions</dt><dd className="mono">{detail.requiredPermission}</dd></>)}
              {detail.linkedEntityType && (<><dt>Linked Record</dt><dd className="mono">{detail.linkedEntityType}{detail.linkedEntityId ? ` · ${detail.linkedEntityId}` : ""}</dd></>)}
            </dl>

            {/* Lifecycle Action Bar */}
            <div className="row wrap gap-sm">
              {currentVersion && (
                <Button variant="primary" busy={act.busy} onClick={() => void handleDownload(detail.id, currentVersion.versionNo, currentVersion.fileName)}>
                  Download v{currentVersion.versionNo}
                </Button>
              )}
              {canManage && detail.status !== "Archived" && !detail.checkedOutBy && (
                <Button busy={act.busy} onClick={() => void runDocPost(`${c.base}/documents/${detail.id}/checkout`, {}, "Document checked out.")}>
                  Check out
                </Button>
              )}
              {canManage && detail.checkedOutBy && (isCheckedOutByMe || canApprove) && (
                <Button busy={act.busy} onClick={() => void runDocPost(`${c.base}/documents/${detail.id}/cancel-checkout`, {}, "Checkout cancelled.")}>
                  Cancel checkout
                </Button>
              )}
              {canManage && detail.status !== "Archived" && !isCheckedOutByOther && (
                <Button onClick={() => { setNewVerOpen((v) => !v); setRejectOpen(false); }}>
                  {newVerOpen ? "Hide version upload" : "Upload new version"}
                </Button>
              )}
              {canManage && detail.status === "Draft" && !isCheckedOutByOther && (
                <Button variant="primary" busy={act.busy} onClick={() => void runDocPost(`${c.base}/documents/${detail.id}/submit`, {}, "Submitted for approval.")}>
                  Submit for review
                </Button>
              )}
              {canApprove && detail.status === "InReview" && (
                <>
                  <Button
                    variant="primary"
                    busy={act.busy}
                    disabled={isSelfUploader && c.company.requireJournalApproval}
                    title={isSelfUploader && c.company.requireJournalApproval ? "Maker-checker: uploader cannot approve own version" : undefined}
                    onClick={() => void runDocPost(`${c.base}/documents/${detail.id}/approve`, { notes: approveNotes.trim() || null }, "Document approved and published.")}
                  >
                    Approve &amp; publish
                  </Button>
                  <Button variant="danger" onClick={() => { setRejectOpen((v) => !v); setNewVerOpen(false); }}>
                    Reject
                  </Button>
                </>
              )}
              {canApprove && detail.status !== "Archived" && (
                <Button variant="danger" busy={act.busy} onClick={() => void runDocPost(`${c.base}/documents/${detail.id}/archive`, { notes: "Archived via DMS" }, "Document archived.")}>
                  Archive
                </Button>
              )}
            </div>

            {canApprove && detail.status === "InReview" && (
              <Field label="Approval notes (optional)">
                <input value={approveNotes} maxLength={1000} placeholder="Verification or sign-off notes" onChange={(e) => setApproveNotes(e.target.value)} />
              </Field>
            )}

            {rejectOpen && canApprove && detail.status === "InReview" && (
              <div className="card card-body stack">
                <Field label="Rejection notes" required>
                  <textarea rows={2} value={rejectNotes} maxLength={1000} placeholder="Explain what must be corrected…" onChange={(e) => setRejectNotes(e.target.value)} />
                </Field>
                <div className="row gap-sm">
                  <Button variant="danger" busy={act.busy} onClick={() => {
                    void runDocPost(`${c.base}/documents/${detail.id}/reject`, { notes: rejectNotes }, "Document returned to Draft.");
                    setRejectOpen(false);
                    setRejectNotes("");
                  }}>Confirm rejection</Button>
                  <Button onClick={() => setRejectOpen(false)}>Cancel</Button>
                </div>
              </div>
            )}

            {newVerOpen && canManage && (
              <div className="card card-body stack">
                <h3>Upload v{detail.currentVersionNo + 1}</h3>
                <div className="form-grid">
                  <Field label="New version file" required>
                    <input type="file" accept={ACCEPTED_EXTENSIONS} onChange={(e) => void handleSelectFile(e.target.files?.[0], "version")} />
                  </Field>
                  <Field label="Update expiry date (optional)">
                    <input type="date" value={newVerExpiry} onChange={(e) => setNewVerExpiry(e.target.value)} />
                  </Field>
                </div>
                <Field label="Revision notes">
                  <input value={newVerNotes} maxLength={1000} placeholder="Describe what changed in this revision" onChange={(e) => setNewVerNotes(e.target.value)} />
                </Field>
                <div className="row gap-sm">
                  <Button variant="primary" busy={act.busy} onClick={() => void uploadNewVersion()}>Check in v{detail.currentVersionNo + 1}</Button>
                  <Button onClick={() => setNewVerOpen(false)}>Cancel</Button>
                </div>
              </div>
            )}

            <Tabs<DetailTab>
              value={detailTab}
              onChange={setDetailTab}
              tabs={[
                { id: "versions", label: `Version History (${detail.versions.length})` },
                { id: "audit", label: `Immutable Audit Log (${detail.auditEvents.length})` },
              ]}
            />

            {detailTab === "versions" ? (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>Ver</th>
                      <th>File</th>
                      <th>Size</th>
                      <th>SHA-256</th>
                      <th>Status</th>
                      <th>Uploaded</th>
                      <th>Notes</th>
                      <th>Actions</th>
                    </tr>
                  </thead>
                  <tbody>
                    {detail.versions.map((v) => (
                      <tr key={v.id}>
                        <td className="mono">v{v.versionNo}</td>
                        <td>{v.fileName}</td>
                        <td className="small">{formatBytes(v.sizeBytes)}</td>
                        <td className="mono small" title={v.sha256}>{v.sha256.slice(0, 12)}…</td>
                        <td><Badge tone={VERSION_STATUS_META[v.status].tone}>{VERSION_STATUS_META[v.status].label}</Badge></td>
                        <td className="small">{v.uploadedByName ?? "—"}<br /><span className="muted">{dateTime(v.uploadedAt)}</span></td>
                        <td className="small">{v.revisionNotes ?? <span className="muted">—</span>}</td>
                        <td>
                          <div className="row gap-sm">
                            <Button variant="ghost" onClick={() => void handleDownload(detail.id, v.versionNo, v.fileName)}>Download</Button>
                            {canApprove && detail.status !== "Archived" && v.versionNo !== detail.currentVersionNo && (
                              <Button
                                variant="secondary"
                                busy={act.busy}
                                onClick={() => void runDocPost(`${c.base}/documents/${detail.id}/versions/${v.versionNo}/restore`, { notes: `Restored v${v.versionNo}` }, `Restored v${v.versionNo} as new published version.`)}
                              >
                                Restore
                              </Button>
                            )}
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>Timestamp</th>
                      <th>Action</th>
                      <th>Ver</th>
                      <th>Actor</th>
                      <th>Detail</th>
                    </tr>
                  </thead>
                  <tbody>
                    {detail.auditEvents.map((ev) => (
                      <tr key={ev.id}>
                        <td className="small">{dateTime(ev.occurredAt)}</td>
                        <td><Badge tone="neutral">{ev.action}</Badge></td>
                        <td className="mono small">{ev.versionNo !== null ? `v${ev.versionNo}` : "—"}</td>
                        <td className="small">{ev.actorUserName ?? ev.actorUserId}</td>
                        <td className="small">{ev.detail ?? "—"}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        ) : null}
      </Modal>
    </div>
  );
}

export default function DocumentsPage() {
  return (
    <Suspense fallback={<Loading />}>
      <DocumentsView />
    </Suspense>
  );
}
