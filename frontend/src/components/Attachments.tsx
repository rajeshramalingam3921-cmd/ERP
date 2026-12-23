"use client";
import { useRef, useState } from "react";
import { api, download } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { AttachmentEntityType, AttachmentList } from "@/lib/types";
import { ReasonModal } from "./purchasing";
import { Alert, Badge, Button } from "./ui";
import { useT } from "@/lib/i18n";

export function fileSize(bytes: number) {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

/**
 * Files attached to one document. The server decides who may see, add and remove them (the permissions of the document
 * itself); this panel only hides controls the server would refuse.
 */
export function Attachments({ entityType, entityId }: { entityType: AttachmentEntityType; entityId: string }) {
  const tl = useT();
  const { base } = useCompany();
  const [showRemoved, setShowRemoved] = useState(false);
  const path = `${base}/attachments?entityType=${entityType}&entityId=${entityId}&includeRemoved=${showRemoved}`;
  const { data, error, reload } = useApi<AttachmentList>(path);
  const act = useAction();
  const fileInput = useRef<HTMLInputElement>(null);
  const [description, setDescription] = useState("");
  const [removing, setRemoving] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const upload = async (file: File) => {
    setNotice(null);
    if (data && file.size > data.maxBytes) { act.setError(tl("The file is larger than the limit of {maxBytes}.", { maxBytes: fileSize(data.maxBytes) })); return; }
    const form = new FormData();
    form.append("entityType", entityType);
    form.append("entityId", entityId);
    if (description.trim()) form.append("description", description.trim());
    form.append("file", file);
    const r = await act.run(() => api(`${base}/attachments`, { method: "POST", body: form }));
    if (fileInput.current) fileInput.current.value = "";
    if (r) { setDescription(""); setNotice(tl("Attached {name}.", { name: file.name })); await reload(); }
  };

  const remove = async (reason: string) => {
    if (!removing) return;
    const ok = await act.run(() => api(`${base}/attachments/${removing}/remove`, { method: "POST", body: { reason } }).then(() => true));
    if (ok) { setRemoving(null); await reload(); }
  };

  return (
    <section className="card" aria-labelledby={`att-${entityId}`} style={{ marginTop: 16 }}>
      <div className="card-head">
        <h2 id={`att-${entityId}`}>{tl("Attachments")}</h2>
        <label className="row gap-sm muted">
          <input type="checkbox" checked={showRemoved} onChange={(e) => setShowRemoved(e.target.checked)} />{" "}{tl("Show removed")}
        </label>
      </div>
      <div className="card-body">
      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {notice && <Alert kind="success">{notice}</Alert>}
      {data && !data.storageConfigured && <Alert kind="info">{tl("File storage is not configured on this server, so attachments cannot be added.")}</Alert>}
      {data && (data.items.length === 0
        ? <p className="muted">{tl("No attachments.")}</p>
        : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("File")}</th><th>{tl("Size")}</th><th>{tl("Added")}</th><th aria-label={tl("Actions")} /></tr></thead>
            <tbody>
              {data.items.map((a) => (
                <tr key={a.id}>
                  <td>
                    {a.removedAt
                      ? <span className="muted"><s>{a.fileName}</s> <Badge tone="bad">{tl("Removed")}</Badge></span>
                      : <Button variant="ghost" onClick={() => download(`${base}/attachments/${a.id}/download`, a.fileName).catch((e) => act.setError(e.message))}>{a.fileName}</Button>}
                    {a.description && <div className="muted">{a.description}</div>}
                    {a.removedAt && <div className="muted">{tl("Removed by {name} on {date}: {reason}", { name: a.removedByName ?? tl("a user"), date: dateTime(a.removedAt), reason: a.removalReason })}</div>}
                  </td>
                  <td className="num">{fileSize(a.sizeBytes)}</td>
                  <td>{a.uploadedByName ?? tl("A user")}<div className="muted">{dateTime(a.uploadedAt)}</div></td>
                  <td>{data.canAttach && !a.removedAt && <Button variant="ghost" onClick={() => setRemoving(a.id)}>{tl("Remove")}</Button>}</td>
                </tr>
              ))}
            </tbody>
          </table></div>
        ))}
      {data?.canAttach && data.storageConfigured && (
        <div className="row gap-sm wrap">
          <input aria-label={tl("Attachment description")} placeholder={tl("Description (optional)")} value={description} maxLength={200}
            onChange={(e) => setDescription(e.target.value)} />
          <input ref={fileInput} type="file" aria-label={tl("Attach file")} accept={data.allowedExtensions.join(",")} disabled={act.busy}
            onChange={(e) => { const f = e.target.files?.[0]; if (f) void upload(f); }} />
          <span className="muted">{tl("{types} up to {size}", { types: data.allowedExtensions.join(", "), size: fileSize(data.maxBytes) })}</span>
        </div>
      )}
      </div>
      <ReasonModal title={tl("Remove attachment")} open={removing !== null} onClose={() => setRemoving(null)} onConfirm={remove} busy={act.busy}
        action="Remove" note={tl("The file is hidden from the document but kept, with who removed it and why.")} />
    </section>
  );
}
