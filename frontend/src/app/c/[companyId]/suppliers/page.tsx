"use client";
import Link from "@/components/Link";
import { useEffect, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction, useApi } from "@/lib/hooks";
import { SUPPLIER_GST_TREATMENTS, type Paged, type Supplier } from "@/lib/types";
import { DEDUCTEE_LABEL, SUPPLIER_TREATMENT_LABEL, useTdsSections } from "@/components/tax";
import { SupplierBankModal } from "@/components/SupplierBankModal";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Pagination } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Form = { code: string; name: string; legalName: string; gstin: string; pan: string; stateCode: string; address: string; email: string; phone: string; paymentTermsDays: string; payableAccountId: string; isActive: boolean; gstTreatment: string; deducteeType: string; tdsSectionId: string };
const empty: Form = { code: "", name: "", legalName: "", gstin: "", pan: "", stateCode: "", address: "", email: "", phone: "", paymentTermsDays: "30", payableAccountId: "", isActive: true, gstTreatment: "", deducteeType: "Other", tdsSectionId: "" };

export default function SuppliersPage() {
  const tl = useT();
  const c = useCompany();
  const [search, setSearch] = useState("");
  const [debounced, setDebounced] = useState("");
  const [active, setActive] = useState("true");
  const [page, setPage] = useState(1);
  const [editing, setEditing] = useState<Supplier | "new" | null>(null);
  const [f, setF] = useState<Form>(empty);
  const [notice, setNotice] = useState<string | null>(null);
  const [bank, setBank] = useState<Supplier | null>(null);
  const act = useAction();
  useEffect(() => { const t = setTimeout(() => setDebounced(search), 300); return () => clearTimeout(t); }, [search]);
  useEffect(() => setPage(1), [debounced, active]);
  const { data, error, loading, reload } = useApi<Paged<Supplier>>(`${c.base}/suppliers${qs({ search: debounced, active, page, pageSize: 25 })}`);
  const payables = c.accounts.filter((a) => a.subtype === "Payable" && !a.isGroup && a.isActive);
  const canManage = c.has("suppliers.manage");
  const { sections } = useTdsSections();

  const open = (s: Supplier | "new") => {
    setEditing(s); act.setError(null);
    setF(s === "new" ? empty : {
      code: s.code, name: s.name, legalName: s.legalName ?? "", gstin: s.gstin ?? "", pan: s.pan ?? "", stateCode: s.stateCode ?? "", address: s.address ?? "",
      email: s.email ?? "", phone: s.phone ?? "", paymentTermsDays: String(s.paymentTermsDays), payableAccountId: s.payableAccountId, isActive: s.isActive,
      gstTreatment: s.gstTreatment, deducteeType: s.deducteeType, tdsSectionId: s.tdsSectionId ?? "",
    });
  };

  const save = () => {
    const terms = Number(f.paymentTermsDays);
    if (!f.code.trim() || !f.name.trim()) { act.setError(tl("Code and name are required.")); return; }
    if (!Number.isInteger(terms) || terms < 0 || terms > 365) { act.setError(tl("Payment terms must be 0–365 days.")); return; }
    void act.run(async () => {
      const body = {
        code: f.code.trim(), name: f.name.trim(), legalName: f.legalName || null, gstin: f.gstin.trim().toUpperCase() || null, pan: f.pan.trim().toUpperCase() || null,
        stateCode: f.stateCode.trim() || null, address: f.address || null, email: f.email || null, phone: f.phone || null, paymentTermsDays: terms,
        payableAccountId: f.payableAccountId || null, isActive: f.isActive,
        gstTreatment: f.gstTreatment || null, deducteeType: f.deducteeType, tdsSectionId: f.tdsSectionId || null,
      };
      if (editing === "new") await api(`${c.base}/suppliers`, { method: "POST", body });
      else if (editing) await api(`${c.base}/suppliers/${editing.id}`, { method: "PUT", body });
      setNotice(editing === "new" ? tl("Supplier created.") : tl("Supplier updated."));
      setEditing(null); await reload();
    });
  };

  return (
    <>
      <PageHeader title="Suppliers" subtitle="Vendor master: GST registration, payment terms and payables account."
        actions={canManage && <Button variant="primary" onClick={() => open("new")}>{tl("New supplier")}</Button>} />
      <div className="filters">
        <Field label="Search"><input type="search" placeholder={tl("Name, code or GSTIN")} value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
        <Field label="Status"><select value={active} onChange={(e) => setActive(e.target.value)}><option value="true">{tl("Active")}</option><option value="false">{tl("Inactive")}</option><option value="">{tl("All")}</option></select></Field>
      </div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No suppliers found." /> : (
          <>
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("GSTIN")}</th><th>{tl("State")}</th><th className="num">{tl("Terms")}</th><th>{tl("Status")}</th><th /></tr></thead>
              <tbody>{data.items.map((s) => (
                <tr key={s.id}>
                  <td className="mono">{s.code}</td>
                  <td>{s.name}{s.legalName && <div className="muted small">{s.legalName}</div>}</td>
                  <td className="mono">{s.gstin ?? <span className="muted">{tl(SUPPLIER_TREATMENT_LABEL[s.gstTreatment] ?? s.gstTreatment)}</span>}</td>
                  <td>{s.stateCode}</td>
                  <td className="num">{tl("{days} days", { days: s.paymentTermsDays })}</td>
                  <td>{s.isActive ? <Badge tone="good">{tl("Active")}</Badge> : <Badge>{tl("Inactive")}</Badge>}</td>
                  <td className="row gap-sm">
                    <Link href={`${c.path}/reports/supplier-ledger?supplier=${s.id}`}>{tl("Ledger")}</Link>
                    <Button variant="ghost" onClick={() => setBank(s)}>{tl("Bank")}</Button>
                    {canManage && <Button variant="ghost" onClick={() => open(s)}>{tl("Edit")}</Button>}
                  </td>
                </tr>
              ))}</tbody>
            </table></div>
            <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
          </>
        )}
      </div>

      <Modal title={editing === "new" ? tl("New supplier") : tl("Edit supplier")} open={editing !== null} onClose={() => setEditing(null)} size="lg"
        footer={<><Button onClick={() => setEditing(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Code"><input value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} maxLength={20} /></Field>
          <Field label="Name"><input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} maxLength={200} /></Field>
          <Field label="Legal name"><input value={f.legalName} onChange={(e) => setF({ ...f, legalName: e.target.value })} maxLength={200} /></Field>
          <Field label="GSTIN" hint="Sets state code and PAN automatically."><input value={f.gstin} onChange={(e) => setF({ ...f, gstin: e.target.value.toUpperCase() })} maxLength={15} /></Field>
          <Field label="GST treatment" hint="Blank: registered if a GSTIN is entered, otherwise unregistered.">
            <select aria-label={tl("GST treatment")} value={f.gstTreatment} onChange={(e) => setF({ ...f, gstTreatment: e.target.value })}>
              <option value="">{tl("From GSTIN")}</option>
              {SUPPLIER_GST_TREATMENTS.map((t) => <option key={t} value={t}>{tl(SUPPLIER_TREATMENT_LABEL[t])}</option>)}
            </select>
          </Field>
          <Field label="PAN"><input value={f.pan} onChange={(e) => setF({ ...f, pan: e.target.value.toUpperCase() })} maxLength={10} /></Field>
          <Field label="GST state code" hint="Two digits, e.g. 33. Decides CGST+SGST vs IGST."><input value={f.stateCode} onChange={(e) => setF({ ...f, stateCode: e.target.value })} maxLength={2} inputMode="numeric" /></Field>
          <Field label="Payment terms (days)"><input value={f.paymentTermsDays} onChange={(e) => setF({ ...f, paymentTermsDays: e.target.value })} inputMode="numeric" /></Field>
          <Field label="Payables account">
            <select value={f.payableAccountId} onChange={(e) => setF({ ...f, payableAccountId: e.target.value })}>
              <option value="">{tl("Default ({code})", { code: payables[0]?.code ?? "—" })}</option>
              {payables.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
            </select>
          </Field>
          <Field label="Deductee type" hint="Chooses which TDS rate of a section applies.">
            <select aria-label={tl("Deductee type")} value={f.deducteeType} onChange={(e) => setF({ ...f, deducteeType: e.target.value })}>
              {Object.entries(DEDUCTEE_LABEL).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
            </select>
          </Field>
          <Field label="Default TDS section" hint="Proposed on this supplier's bills; can be changed per bill.">
            <select aria-label={tl("Default TDS section")} value={f.tdsSectionId} onChange={(e) => setF({ ...f, tdsSectionId: e.target.value })}>
              <option value="">{tl("No TDS")}</option>
              {sections.map((t) => <option key={t.id} value={t.id}>{t.code} · {t.name}</option>)}
            </select>
          </Field>
          <Field label="Email"><input type="email" value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} maxLength={254} /></Field>
          <Field label="Phone"><input value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} maxLength={30} /></Field>
          <Field label="Address" wide><textarea value={f.address} onChange={(e) => setF({ ...f, address: e.target.value })} maxLength={1000} /></Field>
          <label className="check field wide"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} />{" "}{tl("Active")}</label>
        </div>
      </Modal>
      {bank && <SupplierBankModal supplier={bank} onClose={() => setBank(null)} />}
    </>
  );
}
