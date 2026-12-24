"use client";
import Link from "@/components/Link";
import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useAction } from "@/lib/hooks";
import type { Company } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

const MONTHS = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

export default function CompaniesPage() {
  const tl = useT();
  const { me, ready, logout, reload } = useAuth();
  const router = useRouter();
  const [open, setOpen] = useState(false);
  useEffect(() => { if (ready && !me) router.replace("/login"); }, [ready, me, router]);
  if (!me) return <Loading />;

  return (
    <main className="content" style={{ margin: "0 auto", maxWidth: 900 }}>
      <PageHeader title="Select a company" subtitle={tl("Signed in as {fullName} ({email})", { fullName: me.user.fullName, email: me.user.email })}
        actions={<>
          {me.user.isSystemAdmin && <Button variant="primary" onClick={() => setOpen(true)}>{tl("New company")}</Button>}
          <Link className="btn btn-ghost" href="/account">{tl("Account & devices")}</Link>
          <Button variant="ghost" onClick={() => void logout()}>{tl("Sign out")}</Button>
        </>} />
      <div className="card">
        {me.companies.length === 0 ? (
          <Empty title="You don't have access to any company yet.">
            {me.user.isSystemAdmin ? tl("Create the first company to get started.") : tl("Ask an administrator to give you access.")}
          </Empty>
        ) : (
          <table>
            <thead><tr><th>{tl("Code")}</th><th>{tl("Company")}</th><th>{tl("Access")}</th></tr></thead>
            <tbody>
              {me.companies.map((c) => (
                <tr key={c.id} className="clickable" onClick={() => router.push(`/c/${c.id}/dashboard`)}>
                  <td className="mono">{c.code}</td>
                  <td><Link href={`/c/${c.id}/dashboard`}>{c.name}</Link></td>
                  <td className="muted">{c.allBranches ? tl("All branches") : tl("Selected branches")}{" "}· {tl("{count} permissions", { count: c.permissions.length })}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
      <CreateCompany open={open} onClose={() => setOpen(false)} onCreated={async (c) => { await reload(); router.push(`/c/${c.id}/dashboard`); }} />
    </main>
  );
}

function CreateCompany({ open, onClose, onCreated }: { open: boolean; onClose: () => void; onCreated: (c: Company) => void }) {
  const tl = useT();
  const [f, setF] = useState({ code: "", name: "", legalName: "", gstin: "", pan: "", stateCode: "", address: "", financialYearStartMonth: 4, requireJournalApproval: true });
  const { busy, error, run } = useAction();
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>) =>
    setF({ ...f, [k]: e.target.type === "checkbox" ? (e.target as HTMLInputElement).checked : k === "financialYearStartMonth" ? Number(e.target.value) : e.target.value });
  const submit = () => run(async () => {
    const body = { ...f, gstin: f.gstin || null, pan: f.pan || null, stateCode: f.stateCode || null, legalName: f.legalName || null, address: f.address || null };
    onCreated(await api<Company>("/api/v1/companies", { method: "POST", body }));
  });
  return (
    <Modal title="New company" open={open} onClose={onClose} size="lg"
      footer={<><Button onClick={onClose}>{tl("Cancel")}</Button><Button variant="primary" busy={busy} onClick={() => void submit()} disabled={!f.code || !f.name}>{tl("Create company")}</Button></>}>
      <Alert>{error}</Alert>
      <p className="muted" style={{ marginTop: 0 }}>{tl("Creates a head office branch, standard roles, a starter Indian chart of accounts and the current financial year with monthly periods.")}</p>
      <div className="form-grid">
        <Field label="Code" hint="2–20 letters/digits, e.g. ACME"><input value={f.code} onChange={set("code")} maxLength={20} /></Field>
        <Field label="Display name"><input value={f.name} onChange={set("name")} /></Field>
        <Field label="Legal name"><input value={f.legalName} onChange={set("legalName")} /></Field>
        <Field label="GSTIN" hint="15 characters"><input value={f.gstin} onChange={(e) => setF({ ...f, gstin: e.target.value.toUpperCase() })} maxLength={15} /></Field>
        <Field label="PAN"><input value={f.pan} onChange={(e) => setF({ ...f, pan: e.target.value.toUpperCase() })} maxLength={10} /></Field>
        <Field label="GST state code" hint="Two digits, e.g. 33"><input value={f.stateCode} onChange={set("stateCode")} maxLength={2} inputMode="numeric" /></Field>
        <Field label="Financial year starts in">
          <select value={f.financialYearStartMonth} onChange={set("financialYearStartMonth")}>{MONTHS.map((m, i) => <option key={m} value={i + 1}>{tl(m)}</option>)}</select>
        </Field>
        <Field label="Address" wide><textarea value={f.address} onChange={set("address")} /></Field>
        <label className="check field wide"><input type="checkbox" checked={f.requireJournalApproval} onChange={set("requireJournalApproval")} />{" "}{tl("Require a second person to approve journals (maker-checker)")}</label>
      </div>
    </Modal>
  );
}
