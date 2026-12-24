"use client";
import Link from "@/components/Link";
import { Suspense, useMemo, useRef, useState } from "react";
import { api, download, qs } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import type { Eco } from "@/lib/enterpriseP5Types";
import { date, dateTime, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Bom } from "@/lib/phase10Types";
import type { Item, Paged } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";
import { useT, rich } from "@/lib/i18n";
import { say } from "@/lib/language";

type DocumentAccessScope = "Company" | "RoleRestricted" | "Confidential";
type ControlledDocumentStatus = "Draft" | "InReview" | "Published" | "Archived";
type DocumentVersionStatus = "Draft" | "InReview" | "Published" | "Superseded" | "Rejected";
type ExpiryAlert = "Valid" | "ExpiringSoon" | "Expired";
type PlmLinkType = "item" | "bom" | "engineering-change";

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
  category: string;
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
  versionCount: number;
};

type ControlledDocumentDetail = Omit<
  ControlledDocumentSummary,
  "currentFileName" | "currentContentType" | "currentSizeBytes" | "currentSha256" | "versionCount"
> & {
  versions: DocumentVersion[];
  auditEvents: DocumentAuditEvent[];
};

const STATUS_META: Record<ControlledDocumentStatus, { label: string; tone: "neutral" | "warn" | "good" | "bad" | "info" }> = {
  Draft: { label: "Draft", tone: "neutral" },
  InReview: { label: "In review", tone: "warn" },
  Published: { label: "Released", tone: "good" },
  Archived: { label: "Obsolete", tone: "neutral" },
};

const VERSION_META: Record<DocumentVersionStatus, { label: string; tone: "neutral" | "warn" | "good" | "bad" | "info" }> = {
  Draft: { label: "Draft", tone: "neutral" },
  InReview: { label: "In review", tone: "warn" },
  Published: { label: "Released", tone: "good" },
  Superseded: { label: "Superseded", tone: "info" },
  Rejected: { label: "Rejected", tone: "bad" },
};

const CAD_ACCEPTED = ".dxf,.dwg,.step,.stp,.iges,.pdf,.png,.jpg,.jpeg,.webp,.zip,.xlsx,.docx,.csv,.txt";

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

function fileExtensionBadge(fileName: string | null): string {
  if (!fileName) return "FILE";
  const parts = fileName.split(".");
  return parts.length > 1 ? parts[parts.length - 1].toUpperCase() : "FILE";
}

function readFileAsBase64(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      const result = typeof reader.result === "string" ? reader.result : "";
      const idx = result.indexOf(",");
      resolve(idx >= 0 ? result.slice(idx + 1) : result);
    };
    reader.onerror = () => reject(new Error(say("Could not read selected file.")));
    reader.readAsDataURL(file);
  });
}

type DrawingDraft = {
  title: string;
  docNumber: string;
  linkType: PlmLinkType | "";
  linkedEntityId: string;
  accessScope: DocumentAccessScope;
  expiryDate: string;
  tags: string;
  description: string;
  revisionNotes: string;
  fileName: string;
  contentType: string;
  contentBase64: string;
  fileSize: number;
};

const blankDrawingDraft = (): DrawingDraft => ({
  title: "",
  docNumber: "",
  linkType: "item",
  linkedEntityId: "",
  accessScope: "Company",
  expiryDate: "",
  tags: "cad",
  description: "",
  revisionNotes: "Rev 1 initial engineering release",
  fileName: "",
  contentType: "",
  contentBase64: "",
  fileSize: 0,
});

function EngineeringDrawingsView() {
  const tl = useT();
  const c = useCompany();
  const { me } = useAuth();
  const currentUserId = me?.user.id ?? null;

  const [linkFilter, setLinkFilter] = useState<PlmLinkType | "">("");
  const [linkedIdFilter, setLinkedIdFilter] = useState("");
  const [statusFilter, setStatusFilter] = useState<ControlledDocumentStatus | "">("");
  const [search, setSearch] = useState("");

  const listPath = useMemo(
    () =>
      `${c.base}/documents${qs({
        category: "Engineering",
        status: statusFilter || undefined,
        linkedEntityType: linkFilter || undefined,
        linkedEntityId: linkedIdFilter || undefined,
        search: search.trim() || undefined,
      })}`,
    [c.base, statusFilter, linkFilter, linkedIdFilter, search]
  );

  const { data: drawings, error, loading, reload } = useApi<ControlledDocumentSummary[]>(listPath);
  const { data: allDrawings, reload: reloadAll } = useApi<ControlledDocumentSummary[]>(`${c.base}/documents?category=Engineering`);
  const { data: itemsResp } = useApi<Paged<Item>>(c.has("inventory.view") ? `${c.base}/items?pageSize=200` : null);
  const { data: boms } = useApi<Bom[]>(c.has("inventory.view") ? `${c.base}/manufacturing/boms` : null);
  const { data: ecos } = useApi<Eco[]>(c.has("inventory.view") ? `${c.base}/engineering-changes` : null);

  const [selectedId, setSelectedId] = useState<string | null>(null);
  const { data: detail, error: detailError, loading: detailLoading, reload: reloadDetail } = useApi<ControlledDocumentDetail>(
    selectedId ? `${c.base}/documents/${selectedId}` : null,
    { written: true }
  );
  const [detailTab, setDetailTab] = useState<"versions" | "audit">("versions");

  const [draft, setDraft] = useState<DrawingDraft | null>(null);
  const fileInputRef = useRef<HTMLInputElement>(null);

  const [newRevOpen, setNewRevOpen] = useState(false);
  const [newRevFile, setNewRevFile] = useState<{ fileName: string; contentType: string; contentBase64: string; size: number } | null>(null);
  const [newRevNotes, setNewRevNotes] = useState("");
  const [rejectOpen, setRejectOpen] = useState(false);
  const [rejectNotes, setRejectNotes] = useState("");

  const act = useAction();
  const canManage = c.has("documents.manage");
  const canApprove = c.has("documents.approve");

  const items = itemsResp?.items ?? [];
  const itemMap = useMemo(() => new Map(items.map((i) => [i.id, `${i.code} · ${i.name}`])), [items]);
  const bomMap = useMemo(() => new Map((boms ?? []).map((b) => [b.id, tl("{code} (rev {revision})", { code: b.code, revision: b.revision })])), [boms, tl]);
  const ecoMap = useMemo(() => new Map((ecos ?? []).map((e) => [e.id, `${e.number ?? "Draft"} · ${e.title}`])), [ecos]);

  const stats = useMemo(() => {
    const list = allDrawings ?? [];
    return {
      total: list.length,
      released: list.filter((d) => d.status === "Published").length,
      inReview: list.filter((d) => d.status === "InReview").length,
      checkedOut: list.filter((d) => d.checkedOutBy !== null).length,
    };
  }, [allDrawings]);

  const refresh = async () => {
    await Promise.all([reload(), reloadAll(), selectedId ? reloadDetail() : Promise.resolve()]);
  };

  const renderLinkedBadge = (type: string | null, id: string | null) => {
    if (!type) return <span className="muted">{tl("Unlinked")}</span>;
    if (type === "item") return <Badge tone="info">{tl("Item:")}{" "}{(id && itemMap.get(id)) || id?.slice(0, 8) || "—"}</Badge>;
    if (type === "bom") return <Badge tone="info">{tl("BOM:")}{" "}{(id && bomMap.get(id)) || id?.slice(0, 8) || "—"}</Badge>;
    if (type === "engineering-change") {
      const label = (id && ecoMap.get(id)) || id?.slice(0, 8) || "—";
      return id ? (
        <Link href={`${c.path}/engineering-changes/${id}`} onClick={(e) => e.stopPropagation()}>
          <Badge tone="warn">{tl("ECO: {label}", { label })}</Badge>
        </Link>
      ) : (
        <Badge tone="warn">{tl("ECO")}</Badge>
      );
    }
    return <Badge tone="neutral">{type}</Badge>;
  };

  const handleFilePick = async (file: File | null | undefined, mode: "create" | "revision") => {
    if (!file) return;
    try {
      const b64 = await readFileAsBase64(file);
      if (mode === "create") {
        setDraft((prev) =>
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
        setNewRevFile({ fileName: file.name, contentType: file.type || "application/octet-stream", contentBase64: b64, size: file.size });
      }
    } catch {
      act.setError(tl("Could not read the selected CAD/drawing file."));
    }
  };

  const createDrawing = () =>
    act.run(async () => {
      if (!draft) return;
      if (!draft.title.trim()) {
        act.setError(tl("Drawing title is required."));
        return;
      }
      if (!draft.contentBase64 || !draft.fileName) {
        act.setError(tl("Select a CAD or drawing file to upload."));
        return;
      }
      const created = await api<ControlledDocumentDetail>(`${c.base}/documents`, {
        method: "POST",
        body: {
          docNumber: draft.docNumber.trim() || null,
          title: draft.title.trim(),
          category: "Engineering",
          accessScope: draft.accessScope,
          expiryDate: draft.expiryDate || null,
          linkedEntityType: draft.linkType || null,
          linkedEntityId: draft.linkType && draft.linkedEntityId ? draft.linkedEntityId : null,
          tags: draft.tags.trim() || null,
          description: draft.description.trim() || null,
          revisionNotes: draft.revisionNotes.trim() || null,
          fileName: draft.fileName,
          contentType: draft.contentType,
          contentBase64: draft.contentBase64,
        },
      });
      setDraft(null);
      setSelectedId(created.id);
      setDetailTab("versions");
      await refresh();
    }, tl("Engineering drawing registered."));

  const uploadRevision = () =>
    act.run(async () => {
      if (!detail || !newRevFile) {
        act.setError(tl("Select a CAD or drawing file for the new revision."));
        return;
      }
      await api<ControlledDocumentDetail>(`${c.base}/documents/${detail.id}/versions`, {
        method: "POST",
        body: {
          fileName: newRevFile.fileName,
          contentType: newRevFile.contentType,
          contentBase64: newRevFile.contentBase64,
          revisionNotes: newRevNotes.trim() || null,
        },
      });
      setNewRevOpen(false);
      setNewRevFile(null);
      setNewRevNotes("");
      await refresh();
    }, tl("New drawing revision checked in."));

  const runAction = (path: string, body: unknown, msg: string) =>
    act.run(async () => {
      await api<ControlledDocumentDetail>(path, { method: "POST", body });
      await refresh();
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

  return (
    <div className="stack">
      <PageHeader
        title="Engineering Drawings & CAD Specifications"
        subtitle="PLM controlled drawing register (DXF, DWG, STEP, IGES, PDF) linked to Items, BOMs and Engineering Change Orders with revision locking and release approval."
        actions={
          <div className="row gap-sm">
            <Link href={`${c.path}/engineering-changes`} className="btn btn-secondary">{tl("Engineering changes")}</Link>
            <Link href={`${c.path}/documents`} className="btn btn-secondary">{tl("All DMS documents")}</Link>
            {canManage && (
              <Button variant="primary" onClick={() => { act.setError(null); setDraft(blankDrawingDraft()); }}>
                {tl("+ Register drawing")}
              </Button>
            )}
          </div>
        }
      />

      <Alert kind="success">{act.notice}</Alert>
      <Alert>{error ?? (!draft && !selectedId ? act.error : null)}</Alert>

      <div className="grid grid-4">
        <div className="card stat">
          <div className="stat-label">{tl("Engineering drawings")}</div>
          <div className="stat-value">{stats.total}</div>
          <div className="stat-sub">{tl("Controlled CAD & spec files")}</div>
        </div>
        <div className="card stat">
          <div className="stat-label">{tl("Released revisions")}</div>
          <div className="stat-value pos">{stats.released}</div>
          <div className="stat-sub">{tl("Approved for shop floor")}</div>
        </div>
        <div className="card stat">
          <div className="stat-label">{tl("In engineering review")}</div>
          <div className="stat-value">{stats.inReview}</div>
          <div className="stat-sub">{tl("Pending PLM sign-off")}</div>
        </div>
        <div className="card stat">
          <div className="stat-label">{tl("Checked out")}</div>
          <div className="stat-value">{stats.checkedOut}</div>
          <div className="stat-sub">{tl("Locked for active CAD edits")}</div>
        </div>
      </div>

      <div className="filters">
        <Field label="Linked To">
          <select value={linkFilter} onChange={(e) => { setLinkFilter(e.target.value as PlmLinkType | ""); setLinkedIdFilter(""); }}>
            <option value="">{tl("All PLM objects")}</option>
            <option value="item">{tl("Items")}</option>
            <option value="bom">{tl("BOMs")}</option>
            <option value="engineering-change">{tl("Engineering Changes (ECO)")}</option>
          </select>
        </Field>
        {linkFilter === "item" && (
          <Field label="Item">
            <select value={linkedIdFilter} onChange={(e) => setLinkedIdFilter(e.target.value)}>
              <option value="">{tl("All items")}</option>
              {items.map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}
            </select>
          </Field>
        )}
        {linkFilter === "bom" && (
          <Field label="BOM">
            <select value={linkedIdFilter} onChange={(e) => setLinkedIdFilter(e.target.value)}>
              <option value="">{tl("All BOMs")}</option>
              {(boms ?? []).map((b) => <option key={b.id} value={b.id}>{b.code}{" "}· {tl("{finishedCode} (rev {revision})", { finishedCode: b.finishedCode, revision: b.revision })}</option>)}
            </select>
          </Field>
        )}
        {linkFilter === "engineering-change" && (
          <Field label="Engineering Change">
            <select value={linkedIdFilter} onChange={(e) => setLinkedIdFilter(e.target.value)}>
              <option value="">{tl("All ECOs")}</option>
              {(ecos ?? []).map((e) => <option key={e.id} value={e.id}>{e.number ?? tl("Draft")} · {e.title}</option>)}
            </select>
          </Field>
        )}
        <Field label="Status">
          <select value={statusFilter} onChange={(e) => setStatusFilter(e.target.value as ControlledDocumentStatus | "")}>
            <option value="">{tl("All statuses")}</option>
            <option value="Draft">{tl("Draft")}</option>
            <option value="InReview">{tl("In review")}</option>
            <option value="Published">{tl("Released")}</option>
            <option value="Archived">{tl("Obsolete")}</option>
          </select>
        </Field>
        <Field label="Search">
          <input placeholder={tl("DRW #, title, CAD tags…")} value={search} onChange={(e) => setSearch(e.target.value)} />
        </Field>
      </div>

      {loading && !drawings ? (
        <Loading />
      ) : !drawings?.length ? (
        <Empty title="No engineering drawings registered yet.">
          {canManage ? tl("Register CAD files (DXF, DWG, STEP, IGES) or engineering PDFs and link them to items, BOMs, or ECOs.") : tl("No drawings match the current filters.")}
        </Empty>
      ) : (
        <div className="card">
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>{tl("Drawing #")}</th>
                  <th>{tl("Title & Specification")}</th>
                  <th>{tl("Format")}</th>
                  <th>{tl("Rev")}</th>
                  <th>{tl("PLM Link")}</th>
                  <th>{tl("Status")}</th>
                  <th>{tl("Lock")}</th>
                  <th>{tl("Actions")}</th>
                </tr>
              </thead>
              <tbody>
                {drawings.map((d) => (
                  <tr key={d.id} className="clickable" onClick={() => { act.setError(null); setSelectedId(d.id); setDetailTab("versions"); }}>
                    <td className="mono">{d.docNumber}</td>
                    <td>
                      <div><strong>{d.title}</strong></div>
                      <div className="small muted">
                        {d.currentFileName ?? "—"} {d.currentSizeBytes > 0 && `· ${formatBytes(d.currentSizeBytes)}`}
                        {d.expiryDate && tl(" · Review by {expiryDate}", { expiryDate: date(d.expiryDate) })}
                      </div>
                    </td>
                    <td><Badge tone="neutral">{fileExtensionBadge(d.currentFileName)}</Badge></td>
                    <td className="mono">{tl("Rev {currentVersionNo}", { currentVersionNo: d.currentVersionNo })}</td>
                    <td>{renderLinkedBadge(d.linkedEntityType, d.linkedEntityId)}</td>
                    <td><Badge tone={STATUS_META[d.status].tone}>{STATUS_META[d.status].label}</Badge></td>
                    <td>
                      {d.checkedOutBy ? <Badge tone="warn">{d.checkedOutByName ?? tl("Locked")}</Badge> : <span className="small muted">{tl("Available")}</span>}
                    </td>
                    <td onClick={(e) => e.stopPropagation()}>
                      <div className="row gap-sm">
                        <Button variant="ghost" onClick={() => { act.setError(null); setSelectedId(d.id); setDetailTab("versions"); }}>{tl("Inspect")}</Button>
                        {d.currentFileName && (
                          <Button variant="secondary" onClick={() => void handleDownload(d.id, d.currentVersionNo, d.currentFileName ?? `${d.docNumber}.bin`)}>
                            {tl("Download")}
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

      {/* Register Engineering Drawing Modal */}
      <Modal
        size="lg"
        title="Register engineering drawing / CAD specification"
        open={draft !== null}
        onClose={() => setDraft(null)}
        footer={
          <>
            <Button onClick={() => setDraft(null)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void createDrawing()}>{tl("Register Rev 1")}</Button>
          </>
        }
      >
        {draft && (
          <div className="stack">
            <Alert>{act.error}</Alert>
            <div style={{ border: "2px dashed var(--border-strong)", borderRadius: "var(--radius)", padding: "16px", textAlign: "center", background: "var(--surface-2)" }}>
              <input ref={fileInputRef} type="file" accept={CAD_ACCEPTED} style={{ display: "none" }} onChange={(e) => void handleFilePick(e.target.files?.[0], "create")} />
              {draft.fileName ? (
                <div className="row gap-sm" style={{ justifyContent: "center" }}>
                  <strong>{draft.fileName}</strong>
                  <span className="muted">({formatBytes(draft.fileSize)})</span>
                  <Button onClick={() => fileInputRef.current?.click()}>{tl("Replace")}</Button>
                </div>
              ) : (
                <div className="stack">
                  <div className="muted">{tl("Upload CAD model or engineering drawing (DXF, DWG, STEP, STP, IGES, PDF, ZIP, images)")}</div>
                  <div><Button onClick={() => fileInputRef.current?.click()}>{tl("Select CAD / drawing file")}</Button></div>
                </div>
              )}
            </div>

            <div className="form-grid">
              <Field label="Drawing Title" required>
                <input value={draft.title} maxLength={200} placeholder={tl("e.g. Gearbox Housing Assembly")} onChange={(e) => setDraft({ ...draft, title: e.target.value })} />
              </Field>
              <Field label="Drawing Number" hint="Leave blank for automatic DRW-xxxx">
                <input value={draft.docNumber} maxLength={50} placeholder={tl("Auto-generated DRW-0001")} onChange={(e) => setDraft({ ...draft, docNumber: e.target.value })} />
              </Field>
              <Field label="Link to PLM Object">
                <select value={draft.linkType} onChange={(e) => setDraft({ ...draft, linkType: e.target.value as PlmLinkType | "", linkedEntityId: "" })}>
                  <option value="">{tl("None")}</option>
                  <option value="item">{tl("Item")}</option>
                  <option value="bom">{tl("Bill of Materials (BOM)")}</option>
                  <option value="engineering-change">{tl("Engineering Change Order (ECO)")}</option>
                </select>
              </Field>
              {draft.linkType === "item" && (
                <Field label="Select Item">
                  <select value={draft.linkedEntityId} onChange={(e) => setDraft({ ...draft, linkedEntityId: e.target.value })}>
                    <option value="">{tl("Choose item…")}</option>
                    {items.map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}
                  </select>
                </Field>
              )}
              {draft.linkType === "bom" && (
                <Field label="Select BOM">
                  <select value={draft.linkedEntityId} onChange={(e) => setDraft({ ...draft, linkedEntityId: e.target.value })}>
                    <option value="">{tl("Choose BOM…")}</option>
                    {(boms ?? []).map((b) => <option key={b.id} value={b.id}>{b.code}{" "}· {tl("{finishedCode} (rev {revision})", { finishedCode: b.finishedCode, revision: b.revision })}</option>)}
                  </select>
                </Field>
              )}
              {draft.linkType === "engineering-change" && (
                <Field label="Select ECO">
                  <select value={draft.linkedEntityId} onChange={(e) => setDraft({ ...draft, linkedEntityId: e.target.value })}>
                    <option value="">{tl("Choose ECO…")}</option>
                    {(ecos ?? []).map((e) => <option key={e.id} value={e.id}>{e.number ?? tl("Draft")} · {e.title}</option>)}
                  </select>
                </Field>
              )}
              <Field label="Access Scope">
                <select value={draft.accessScope} onChange={(e) => setDraft({ ...draft, accessScope: e.target.value as DocumentAccessScope })}>
                  <option value="Company">{tl("Company")}</option>
                  <option value="Confidential">{tl("Confidential (restricted IP)")}</option>
                </select>
              </Field>
              <Field label="Periodic Review / Expiry Date">
                <input type="date" value={draft.expiryDate} onChange={(e) => setDraft({ ...draft, expiryDate: e.target.value })} />
              </Field>
              <Field label="Tags">
                <input value={draft.tags} maxLength={400} onChange={(e) => setDraft({ ...draft, tags: e.target.value })} />
              </Field>
            </div>
            <Field label="Specification / Tolerance Notes">
              <textarea rows={2} maxLength={2000} value={draft.description} onChange={(e) => setDraft({ ...draft, description: e.target.value })} />
            </Field>
            <Field label="Revision Notes">
              <input value={draft.revisionNotes} maxLength={1000} onChange={(e) => setDraft({ ...draft, revisionNotes: e.target.value })} />
            </Field>
          </div>
        )}
      </Modal>

      {/* Drawing Detail Modal */}
      <Modal
        size="lg"
        title={detail ? `${detail.docNumber} · ${detail.title}` : tl("Drawing details")}
        open={selectedId !== null}
        onClose={() => { setSelectedId(null); setNewRevOpen(false); setRejectOpen(false); }}
        footer={<Button onClick={() => setSelectedId(null)}>{tl("Close")}</Button>}
      >
        {detailLoading && !detail ? (
          <Loading />
        ) : detailError ? (
          <Alert>{detailError}</Alert>
        ) : detail ? (
          <div className="stack">
            <Alert>{act.error}</Alert>
            {detail.rejectionNotes && <Alert kind="warning"><strong>{tl("Review rejection:")}</strong> {detail.rejectionNotes}</Alert>}
            {detail.checkedOutBy && <Alert kind="info">{rich(tl("Checked out by {checkedOutByName} ({checkedOutAt}).", { checkedOutAt: dateTime(detail.checkedOutAt) }), { checkedOutByName: <strong>{detail.checkedOutByName ?? tl("User")}</strong> })}</Alert>}

            <div className="row wrap gap-sm">
              <Badge tone={STATUS_META[detail.status].tone}>{STATUS_META[detail.status].label}</Badge>
              <Badge tone="info">{tl("Rev {currentVersionNo}", { currentVersionNo: detail.currentVersionNo })}</Badge>
              {renderLinkedBadge(detail.linkedEntityType, detail.linkedEntityId)}
              {detail.accessScope === "Confidential" && <Badge tone="bad">{tl("Confidential IP")}</Badge>}
            </div>

            {detail.description && <p className="muted" style={{ margin: 0 }}>{detail.description}</p>}

            <div className="row wrap gap-sm">
              {currentVersion && (
                <Button variant="primary" busy={act.busy} onClick={() => void handleDownload(detail.id, currentVersion.versionNo, currentVersion.fileName)}>
                  {tl("Download Rev {versionNo}", { versionNo: currentVersion.versionNo })}
                </Button>
              )}
              {canManage && detail.status !== "Archived" && !detail.checkedOutBy && (
                <Button busy={act.busy} onClick={() => void runAction(`${c.base}/documents/${detail.id}/checkout`, {}, tl("Drawing checked out."))}>{tl("Check out")}</Button>
              )}
              {canManage && detail.checkedOutBy && (isCheckedOutByMe || canApprove) && (
                <Button busy={act.busy} onClick={() => void runAction(`${c.base}/documents/${detail.id}/cancel-checkout`, {}, tl("Checkout released."))}>{tl("Cancel checkout")}</Button>
              )}
              {canManage && detail.status !== "Archived" && !isCheckedOutByOther && (
                <Button onClick={() => { setNewRevOpen((v) => !v); setRejectOpen(false); }}>
                  {newRevOpen ? tl("Cancel revision") : tl("Upload Rev {value}", { value: detail.currentVersionNo + 1 })}
                </Button>
              )}
              {canManage && detail.status === "Draft" && !isCheckedOutByOther && (
                <Button variant="primary" busy={act.busy} onClick={() => void runAction(`${c.base}/documents/${detail.id}/submit`, {}, tl("Submitted for PLM approval."))}>
                  {tl("Submit for approval")}
                </Button>
              )}
              {canApprove && detail.status === "InReview" && (
                <>
                  <Button
                    variant="primary"
                    busy={act.busy}
                    disabled={isSelfUploader && c.company.requireJournalApproval}
                    title={isSelfUploader && c.company.requireJournalApproval ? tl("Maker-checker: uploader cannot approve own revision") : undefined}
                    onClick={() => void runAction(`${c.base}/documents/${detail.id}/approve`, { notes: "Released for production" }, tl("Drawing revision released."))}
                  >
                    {tl("Approve & release")}
                  </Button>
                  <Button variant="danger" onClick={() => { setRejectOpen((v) => !v); setNewRevOpen(false); }}>{tl("Reject")}</Button>
                </>
              )}
              {canApprove && detail.status !== "Archived" && (
                <Button variant="danger" busy={act.busy} onClick={() => void runAction(`${c.base}/documents/${detail.id}/archive`, { notes: "Marked obsolete" }, tl("Drawing archived as obsolete."))}>
                  {tl("Mark obsolete")}
                </Button>
              )}
            </div>

            {rejectOpen && canApprove && (
              <div className="card card-body stack">
                <Field label="Rejection reason" required>
                  <textarea rows={2} value={rejectNotes} maxLength={1000} onChange={(e) => setRejectNotes(e.target.value)} />
                </Field>
                <div className="row gap-sm">
                  <Button variant="danger" busy={act.busy} onClick={() => {
                    void runAction(`${c.base}/documents/${detail.id}/reject`, { notes: rejectNotes }, tl("Drawing returned to Draft."));
                    setRejectOpen(false);
                    setRejectNotes("");
                  }}>{tl("Confirm rejection")}</Button>
                  <Button onClick={() => setRejectOpen(false)}>{tl("Cancel")}</Button>
                </div>
              </div>
            )}

            {newRevOpen && canManage && (
              <div className="card card-body stack">
                <h3>{tl("Check in Revision {currentVersionNo}", { currentVersionNo: detail.currentVersionNo + 1 })}</h3>
                <Field label="Updated CAD / drawing file" required>
                  <input type="file" accept={CAD_ACCEPTED} onChange={(e) => void handleFilePick(e.target.files?.[0], "revision")} />
                </Field>
                <Field label="Change / ECO notes">
                  <input value={newRevNotes} maxLength={1000} placeholder={tl("e.g. Updated bore tolerance per ECO-0003")} onChange={(e) => setNewRevNotes(e.target.value)} />
                </Field>
                <div className="row gap-sm">
                  <Button variant="primary" busy={act.busy} onClick={() => void uploadRevision()}>{tl("Upload Rev {currentVersionNo}", { currentVersionNo: detail.currentVersionNo + 1 })}</Button>
                  <Button onClick={() => setNewRevOpen(false)}>{tl("Cancel")}</Button>
                </div>
              </div>
            )}

            <Tabs<"versions" | "audit">
              value={detailTab}
              onChange={setDetailTab}
              tabs={[
                { id: "versions", label: tl("Revisions ({length})", { length: detail.versions.length }) },
                { id: "audit", label: tl("Audit Trail ({length})", { length: detail.auditEvents.length }) },
              ]}
            />

            {detailTab === "versions" ? (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr><th>{tl("Rev")}</th><th>{tl("File")}</th><th>{tl("Size")}</th><th>SHA-256</th><th>{tl("Status")}</th><th>{tl("Uploaded")}</th><th>{tl("Notes")}</th><th>{tl("Actions")}</th></tr>
                  </thead>
                  <tbody>
                    {detail.versions.map((v) => (
                      <tr key={v.id}>
                        <td className="mono">{tl("Rev {versionNo}", { versionNo: v.versionNo })}</td>
                        <td>{v.fileName}</td>
                        <td className="small">{formatBytes(v.sizeBytes)}</td>
                        <td className="mono small" title={v.sha256}>{v.sha256.slice(0, 12)}…</td>
                        <td><Badge tone={VERSION_META[v.status].tone}>{VERSION_META[v.status].label}</Badge></td>
                        <td className="small">{v.uploadedByName ?? "—"}<br /><span className="muted">{dateTime(v.uploadedAt)}</span></td>
                        <td className="small">{v.revisionNotes ?? "—"}</td>
                        <td>
                          <div className="row gap-sm">
                            <Button variant="ghost" onClick={() => void handleDownload(detail.id, v.versionNo, v.fileName)}>{tl("Download")}</Button>
                            {canApprove && detail.status !== "Archived" && v.versionNo !== detail.currentVersionNo && (
                              <Button variant="secondary" busy={act.busy} onClick={() => void runAction(`${c.base}/documents/${detail.id}/versions/${v.versionNo}/restore`, { notes: tl("Rolled back to Rev {versionNo}", { versionNo: v.versionNo }) }, tl("Restored Rev {versionNo}.", { versionNo: v.versionNo }))}>
                                {tl("Restore")}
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
                    <tr><th>{tl("Timestamp")}</th><th>{tl("Action")}</th><th>{tl("Rev")}</th><th>{tl("User")}</th><th>{tl("Detail")}</th></tr>
                  </thead>
                  <tbody>
                    {detail.auditEvents.map((ev) => (
                      <tr key={ev.id}>
                        <td className="small">{dateTime(ev.occurredAt)}</td>
                        <td><Badge tone="neutral">{tl(words(ev.action))}</Badge></td>
                        <td className="mono small">{ev.versionNo !== null ? tl("Rev {versionNo}", { versionNo: ev.versionNo }) : "—"}</td>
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

export default function EngineeringDrawingsPage() {
  return (
    <Suspense fallback={<Loading />}>
      <EngineeringDrawingsView />
    </Suspense>
  );
}
