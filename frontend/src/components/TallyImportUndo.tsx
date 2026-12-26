"use client";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { TallyUndoPreview } from "@/lib/phase12Types";
import { Alert, Button, Field, Modal } from "@/components/ui";
import { useT } from "@/lib/i18n";

/** Takes an import back out of the company. Shows nothing while there is no import; `after` changes when one may have been made. */
export function TallyImportUndo({ after, onUndone }: { after: string | undefined; onUndone: () => void }) {
  const tl = useT();
  const c = useCompany();
  const allowed = c.has("company.manage");
  const url = `${c.base}/tally-xml/backup/undo`;
  const [found, setFound] = useState<TallyUndoPreview | null>(null);
  const [asking, setAsking] = useState(false);
  const [confirm, setConfirm] = useState("");
  const [undone, setUndone] = useState(false);
  const act = useAction();

  useEffect(() => {
    if (!allowed || after === "Running") return;
    let left = false;
    api<TallyUndoPreview | undefined>(url).then((p) => { if (!left) { setFound(p ?? null); if (p) setUndone(false); } }).catch(() => undefined);
    return () => { left = true; };
  }, [allowed, url, after]);

  const close = () => { setAsking(false); setConfirm(""); act.setError(null); };
  const undo = () => act.run(async () => {
    await api(url, { method: "POST", body: { confirm } });
    setAsking(false); setConfirm(""); setFound(null); setUndone(true);
    onUndone();
    await c.reloadMasters();
  });

  if (undone) return <Alert kind="success">{tl("The import was undone. The company can take a backup again.")}</Alert>;
  if (!found || after === "Running") return null;
  const code = c.company.code;
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-head"><h2>{tl("Undo import")}</h2></div>
      <div className="card-body">
        <p>{tl("Imported on {date} by {user}: {journals} journals, {ledgers} ledgers, {customers} customers, {suppliers} suppliers, {items} items.", {
          date: dateTime(found.importedAt), user: found.importedBy ?? "–", journals: found.journals, ledgers: found.accounts, customers: found.customers, suppliers: found.suppliers, items: found.items })}</p>
        {found.blocked ? <Alert kind="warning">{found.blocked}</Alert> : <Button variant="danger" onClick={() => setAsking(true)}>{tl("Undo import")}</Button>}
      </div>
      <Modal title="Undo import" open={asking} onClose={close}
        footer={<><Button onClick={close}>{tl("Cancel")}</Button><Button variant="danger" busy={act.busy} disabled={confirm.trim().toUpperCase() !== code.toUpperCase()} onClick={() => void undo()}>{tl("Undo import")}</Button></>}>
        <Alert kind="error">{act.error}</Alert>
        <p>{tl("Everything the import brought over is deleted from {company}. To get it back, import the backup again.", { company: c.company.name })}</p>
        {found.changed > 0 && <Alert kind="warning">{tl("Imported records changed since then: {count}. These changes are lost too.", { count: found.changed })}</Alert>}
        <Field label={tl("Type the company code {code} to confirm", { code })}>
          <input value={confirm} autoComplete="off" onChange={(e) => setConfirm(e.target.value)} />
        </Field>
      </Modal>
    </div>
  );
}
