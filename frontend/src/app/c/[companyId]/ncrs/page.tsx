"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { SEVERITY_TONE, type Ncr } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useItems } from "@/components/inventory";
import { useT } from "@/lib/i18n";


export default function NcrsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState("Open");
  const { data, error, loading } = useApi<Ncr[]>(`${c.base}/quality/ncrs${qs({ status })}`);
  const { items } = useItems();
  const [form, setForm] = useState<{ title: string; severity: string; itemId: string; branchId: string; date: string; description: string } | null>(null);
  const act = useAction();
  const create = () => act.run(async () => {
    if (!form) return;
    const n = await api<Ncr>(`${c.base}/quality/ncrs`, { method: "POST", body: { title: form.title, severity: form.severity, itemId: form.itemId || null, branchId: form.branchId,
      reportedDate: form.date, description: form.description || null } });
    router.push(`${c.path}/ncrs/${n.id}`);
  });
  const f = form;
  return (
    <>
      <PageHeader title="Non-conformances" subtitle="Record what went wrong, find the root cause, and track corrective and preventive actions to closure."
        actions={c.has("quality.manage") && <Button variant="primary" onClick={() => setForm({ title: "", severity: "Major", itemId: "", branchId: c.branches[0]?.id ?? "", date: todayIso(), description: "" })}>{tl("New non-conformance")}</Button>} />
      <div className="filters"><Field label="Status"><select aria-label={tl("Status")} value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
        <option value="Open">{tl("Open")}</option><option value="Closed">{tl("Closed")}</option><option value="Cancelled">{tl("Cancelled")}</option></select></Field></div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.length ? <Empty title="No non-conformances." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Title")}</th><th>{tl("Item / supplier")}</th><th>{tl("Severity")}</th><th className="num">{tl("Actions open")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>{data.map((n) => (
            <tr key={n.id} className="clickable" onClick={() => router.push(`${c.path}/ncrs/${n.id}`)}>
              <td>{date(n.reportedDate)}</td><td className="mono"><Link href={`${c.path}/ncrs/${n.id}`} onClick={(e) => e.stopPropagation()}>{n.number}</Link></td><td>{n.title}</td>
              <td>{[n.itemCode, n.supplierName].filter(Boolean).join(" · ")}</td><td><Badge tone={SEVERITY_TONE[n.severity]}>{n.severity}</Badge></td>
              <td className="num">{n.actions.filter((a) => a.status === "Open").length || ""}{n.actions.some((a) => a.overdue) && <> <Badge tone="bad">{tl("overdue")}</Badge></>}</td>
              <td>{tl(n.status)}</td></tr>))}</tbody>
        </table></div>}
      </div>
      <Modal title="New non-conformance" open={f !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void create()}>{tl("Create")}</Button></>}>
        {f && <div className="stack">
          <Alert>{act.error}</Alert>
          <Field label="Title" required><input value={f.title} maxLength={200} onChange={(e) => setForm({ ...f, title: e.target.value })} /></Field>
          <Field label="Severity"><select aria-label={tl("Severity")} value={f.severity} onChange={(e) => setForm({ ...f, severity: e.target.value })}>
            <option value="Minor">{tl("Minor")}</option><option value="Major">{tl("Major")}</option><option value="Critical">{tl("Critical")}</option></select></Field>
          <Field label="Item"><select aria-label={tl("Item")} value={f.itemId} onChange={(e) => setForm({ ...f, itemId: e.target.value })}><option value="">—</option>
            {items.map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}</select></Field>
          <Field label="Branch"><select aria-label={tl("Branch")} value={f.branchId} onChange={(e) => setForm({ ...f, branchId: e.target.value })}>
            {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</select></Field>
          <Field label="Reported on"><input type="date" value={f.date} onChange={(e) => setForm({ ...f, date: e.target.value })} /></Field>
          <Field label="Description"><textarea value={f.description} maxLength={2000} onChange={(e) => setForm({ ...f, description: e.target.value })} /></Field>
        </div>}
      </Modal>
    </>
  );
}
