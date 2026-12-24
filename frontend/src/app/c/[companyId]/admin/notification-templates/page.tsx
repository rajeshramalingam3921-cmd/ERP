"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Template = {
  key: string; description: string; placeholders: string[]; defaultTitle: string; defaultBody: string | null;
  customised: boolean; isActive: boolean; titleTemplate: string | null; bodyTemplate: string | null; sampleTitle: string; sampleBody: string | null;
};
const KEY_LABEL: Record<string, string> = { ApprovalRequest: "Approval request", Exception: "Exception (rule broken)", Decision: "Decision", LowStock: "Low stock" };

export default function NotificationTemplatesPage() {
  const tl = useT();
  const c = useCompany();
  const url = `${c.base}/admin/notification-templates`;
  const { data, error, loading, reload } = useApi<Template[]>(url, { written: true });
  const act = useAction();
  const [edit, setEdit] = useState<Template | null>(null);
  const [title, setTitle] = useState("");
  const [body, setBody] = useState("");
  const [active, setActive] = useState(true);
  const canManage = c.has("company.manage");

  const open = (t: Template) => { setEdit(t); setTitle(t.titleTemplate ?? t.defaultTitle); setBody(t.bodyTemplate ?? t.defaultBody ?? ""); setActive(t.customised ? t.isActive : true); act.setError(null); };
  const save = async () => {
    if (!edit) return;
    const ok = await act.run(() => api(`${url}/${edit.key}`, { method: "PUT", body: { titleTemplate: title, bodyTemplate: body.trim() ? body : null, isActive: active } }), tl("Template saved."));
    if (ok) { setEdit(null); await reload(); }
  };
  const reset = async (t: Template) => {
    if (!confirm(tl("Go back to the built-in wording for \"{value}\"?", { value: tl(KEY_LABEL[t.key] ?? t.key) }))) return;
    if (await act.run(() => api(`${url}/${t.key}`, { method: "DELETE" }), tl("Back to the built-in wording."))) await reload();
  };

  return (
    <>
      <PageHeader title="Notification templates" subtitle="The wording of in-app notifications and their e-mails. Placeholders in braces are filled in for each notification." />
      <Alert>{error ?? (edit ? null : act.error)}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {loading && !data ? <Loading /> : data && (
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Notification")}</th><th>{tl("Wording in use (sample)")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>{data.map((t) => (
            <tr key={t.key}>
              <td><strong>{tl(KEY_LABEL[t.key] ?? t.key)}</strong><div className="small muted">{tl(t.description)}</div></td>
              <td><div>{t.sampleTitle}</div>{t.sampleBody && <div className="small muted">{t.sampleBody}</div>}</td>
              <td>{!t.customised ? <Badge>{tl("Built-in")}</Badge> : t.isActive ? <Badge tone="good">{tl("Custom")}</Badge> : <Badge tone="warn">{tl("Custom (off)")}</Badge>}</td>
              <td className="actions">{canManage && <>
                <Button onClick={() => open(t)}>{tl("Edit")}</Button>
                {t.customised && <Button variant="ghost" onClick={() => void reset(t)}>{tl("Reset")}</Button>}
              </>}</td>
            </tr>))}
          </tbody>
        </table></div>
      )}
      <Modal title={edit ? tl("Edit: {name}", { name: tl(KEY_LABEL[edit.key] ?? edit.key) }) : ""} open={!!edit} onClose={() => setEdit(null)}
        footer={<><Button onClick={() => setEdit(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button></>}>
        {edit && <>
          <Alert>{act.error}</Alert>
          <p className="small muted">{tl("Available: {list}. Plain text only.", { list: edit.placeholders.map((p) => `{${p}}`).join(", ") })}</p>
          <div className="form-grid">
            <Field label="Title" required wide><input value={title} maxLength={300} onChange={(e) => setTitle(e.target.value)} /></Field>
            <Field label="Body" wide hint="Leave empty for no body."><textarea rows={3} value={body} maxLength={1000} onChange={(e) => setBody(e.target.value)} /></Field>
            <label className="check"><input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} />{" "}{tl("Use this wording")}</label>
          </div>
        </>}
      </Modal>
    </>
  );
}
