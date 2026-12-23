"use client";
import Link from "@/components/Link";
import { useEffect, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, parseAmount } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { CUSTOMER_GST_TREATMENTS, type Customer, type CustomerCredit, type Paged, type Salesperson } from "@/lib/types";
import { CUSTOMER_TREATMENT_LABEL } from "@/components/tax";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Pagination, Tabs } from "@/components/ui";
import { SalespersonSelect, useSalespersons } from "@/components/sales";
import { useT } from "@/lib/i18n";

type Form = { code: string; name: string; legalName: string; gstin: string; pan: string; stateCode: string; billingAddress: string; shippingAddress: string;
  email: string; phone: string; paymentTermsDays: string; creditLimit: string; receivableAccountId: string; salespersonId: string; isActive: boolean; gstTreatment: string };
const empty: Form = { code: "", name: "", legalName: "", gstin: "", pan: "", stateCode: "", billingAddress: "", shippingAddress: "", email: "", phone: "",
  paymentTermsDays: "30", creditLimit: "", receivableAccountId: "", salespersonId: "", isActive: true, gstTreatment: "" };

export default function CustomersPage() {
  const c = useCompany();
  const [tab, setTab] = useState<"customers" | "salespersons">("customers");
  return (
    <>
      <PageHeader title="Customers" subtitle="Customer master: GST registration, credit limit, payment terms and salesperson." />
      <Tabs tabs={[{ id: "customers", label: "Customers" }, { id: "salespersons", label: "Salespersons" }]} value={tab} onChange={setTab} />
      {tab === "customers" ? <CustomersTab /> : <SalespersonsTab canManage={c.has("customers.manage")} />}
    </>
  );
}

function CustomersTab() {
  const tl = useT();
  const c = useCompany();
  const [search, setSearch] = useState("");
  const [debounced, setDebounced] = useState("");
  const [active, setActive] = useState("true");
  const [page, setPage] = useState(1);
  const [editing, setEditing] = useState<Customer | "new" | null>(null);
  const [creditFor, setCreditFor] = useState<Customer | null>(null);
  const [f, setF] = useState<Form>(empty);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const { salespersons } = useSalespersons();
  useEffect(() => { const t = setTimeout(() => setDebounced(search), 300); return () => clearTimeout(t); }, [search]);
  useEffect(() => setPage(1), [debounced, active]);
  const { data, error, loading, reload } = useApi<Paged<Customer>>(`${c.base}/customers${qs({ search: debounced, active, page, pageSize: 25 })}`);
  const receivables = c.accounts.filter((a) => a.subtype === "Receivable" && !a.isGroup && a.isActive);
  const canManage = c.has("customers.manage");
  const spName = (id: string | null) => salespersons.find((s) => s.id === id)?.name ?? "";

  const open = (x: Customer | "new") => {
    setEditing(x); act.setError(null);
    setF(x === "new" ? empty : {
      code: x.code, name: x.name, legalName: x.legalName ?? "", gstin: x.gstin ?? "", pan: x.pan ?? "", stateCode: x.stateCode ?? "",
      billingAddress: x.billingAddress ?? "", shippingAddress: x.shippingAddress ?? "", email: x.email ?? "", phone: x.phone ?? "",
      paymentTermsDays: String(x.paymentTermsDays), creditLimit: x.creditLimit === null ? "" : String(x.creditLimit), receivableAccountId: x.receivableAccountId,
      salespersonId: x.salespersonId ?? "", isActive: x.isActive, gstTreatment: x.gstTreatment,
    });
  };

  const save = () => {
    const terms = Number(f.paymentTermsDays);
    if (!f.code.trim() || !f.name.trim()) { act.setError(tl("Code and name are required.")); return; }
    if (!Number.isInteger(terms) || terms < 0 || terms > 365) { act.setError(tl("Payment terms must be 0–365 days.")); return; }
    const limit = f.creditLimit.trim() === "" ? null : parseAmount(f.creditLimit);
    if (limit === undefined || (f.creditLimit.trim() !== "" && limit === null)) { act.setError(tl("Credit limit must be an amount with at most 2 decimals, or blank for no limit.")); return; }
    void act.run(async () => {
      const body = {
        code: f.code.trim(), name: f.name.trim(), legalName: f.legalName || null, gstin: f.gstin.trim().toUpperCase() || null, pan: f.pan.trim().toUpperCase() || null,
        stateCode: f.stateCode.trim() || null, billingAddress: f.billingAddress || null, shippingAddress: f.shippingAddress || null, email: f.email || null,
        phone: f.phone || null, paymentTermsDays: terms, creditLimit: limit, receivableAccountId: f.receivableAccountId || null, salespersonId: f.salespersonId || null, isActive: f.isActive,
        gstTreatment: f.gstTreatment || null,
      };
      if (editing === "new") await api(`${c.base}/customers`, { method: "POST", body });
      else if (editing) await api(`${c.base}/customers/${editing.id}`, { method: "PUT", body });
      setNotice(editing === "new" ? tl("Customer created.") : tl("Customer updated."));
      setEditing(null); await reload();
    });
  };

  return (
    <>
      <div className="filters">
        <Field label="Search"><input type="search" placeholder={tl("Name, code or GSTIN")} value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
        <Field label="Status"><select value={active} onChange={(e) => setActive(e.target.value)}><option value="true">{tl("Active")}</option><option value="false">{tl("Inactive")}</option><option value="">{tl("All")}</option></select></Field>
        {canManage && <Button variant="primary" onClick={() => open("new")}>{tl("New customer")}</Button>}
      </div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No customers found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("GSTIN")}</th><th>{tl("State")}</th><th className="num">{tl("Terms")}</th><th className="num">{tl("Credit limit")}</th><th>{tl("Salesperson")}</th><th>{tl("Status")}</th><th /></tr></thead>
            <tbody>{data.items.map((x) => (
              <tr key={x.id}>
                <td className="mono">{x.code}</td>
                <td>{x.name}{x.legalName && <div className="muted small">{x.legalName}</div>}</td>
                <td className="mono">{x.gstin ?? <span className="muted">{tl(CUSTOMER_TREATMENT_LABEL[x.gstTreatment] ?? x.gstTreatment)}</span>}</td>
                <td>{x.stateCode}</td><td className="num">{tl("{days} days", { days: x.paymentTermsDays })}</td>
                <td className="num">{x.creditLimit === null ? <span className="muted">{tl("No limit")}</span> : money(x.creditLimit)}</td>
                <td>{spName(x.salespersonId)}</td>
                <td>{x.isActive ? <Badge tone="good">{tl("Active")}</Badge> : <Badge>{tl("Inactive")}</Badge>}</td>
                <td className="row gap-sm">
                  <Button variant="ghost" onClick={() => setCreditFor(x)}>{tl("Credit")}</Button>
                  <Link href={`${c.path}/customers/${x.id}`}>360°</Link>
                  {c.has("sales.view") && <Link href={`${c.path}/reports/customer-ledger?customer=${x.id}`}>{tl("Ledger")}</Link>}
                  {canManage && <Button variant="ghost" onClick={() => open(x)}>{tl("Edit")}</Button>}
                </td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>

      <Modal title={editing === "new" ? tl("New customer") : tl("Edit customer")} open={editing !== null} onClose={() => setEditing(null)} size="lg"
        footer={<><Button onClick={() => setEditing(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Code"><input value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} maxLength={20} /></Field>
          <Field label="Name"><input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} maxLength={200} /></Field>
          <Field label="Legal name"><input value={f.legalName} onChange={(e) => setF({ ...f, legalName: e.target.value })} maxLength={200} /></Field>
          <Field label="GSTIN" hint="Sets state code and PAN automatically."><input value={f.gstin} onChange={(e) => setF({ ...f, gstin: e.target.value.toUpperCase() })} maxLength={15} /></Field>
          <Field label="GST treatment" hint="Blank: registered if a GSTIN is entered, otherwise unregistered. Overseas uses place of supply 96.">
            <select aria-label={tl("GST treatment")} value={f.gstTreatment} onChange={(e) => setF({ ...f, gstTreatment: e.target.value })}>
              <option value="">{tl("From GSTIN")}</option>
              {CUSTOMER_GST_TREATMENTS.map((t) => <option key={t} value={t}>{tl(CUSTOMER_TREATMENT_LABEL[t])}</option>)}
            </select>
          </Field>
          <Field label="PAN"><input value={f.pan} onChange={(e) => setF({ ...f, pan: e.target.value.toUpperCase() })} maxLength={10} /></Field>
          <Field label="GST state code" hint="Default place of supply."><input value={f.stateCode} onChange={(e) => setF({ ...f, stateCode: e.target.value })} maxLength={2} inputMode="numeric" /></Field>
          <Field label="Payment terms (days)"><input value={f.paymentTermsDays} onChange={(e) => setF({ ...f, paymentTermsDays: e.target.value })} inputMode="numeric" /></Field>
          <Field label="Credit limit" hint="Blank = no limit. Orders and invoices beyond it need approval."><input value={f.creditLimit} onChange={(e) => setF({ ...f, creditLimit: e.target.value })} inputMode="decimal" /></Field>
          <Field label="Receivables account">
            <select value={f.receivableAccountId} onChange={(e) => setF({ ...f, receivableAccountId: e.target.value })}>
              <option value="">{tl("Default ({code})", { code: receivables[0]?.code ?? "—" })}</option>
              {receivables.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
            </select>
          </Field>
          <SalespersonSelect value={f.salespersonId} onChange={(v) => setF({ ...f, salespersonId: v })} salespersons={salespersons} />
          <Field label="Email"><input type="email" value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} maxLength={254} /></Field>
          <Field label="Phone"><input value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} maxLength={30} /></Field>
          <Field label="Billing address" wide><textarea value={f.billingAddress} onChange={(e) => setF({ ...f, billingAddress: e.target.value })} maxLength={1000} /></Field>
          <Field label="Shipping address" wide><textarea value={f.shippingAddress} onChange={(e) => setF({ ...f, shippingAddress: e.target.value })} maxLength={1000} placeholder={tl("Blank = same as billing")} /></Field>
          <label className="check field wide"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} />{" "}{tl("Active")}</label>
        </div>
      </Modal>
      {creditFor && <CreditModal customer={creditFor} onClose={() => setCreditFor(null)} />}
    </>
  );
}

function CreditModal({ customer, onClose }: { customer: Customer; onClose: () => void }) {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading } = useApi<CustomerCredit>(`${c.base}/customers/${customer.id}/credit`);
  return (
    <Modal title={tl("Credit position · {name}", { name: customer.name })} open onClose={onClose} footer={<Button onClick={onClose}>{tl("Close")}</Button>}>
      <Alert>{error}</Alert>
      {loading || !data ? <Loading /> : (
        <dl className="meta-list">
          <dt>{tl("Credit limit")}</dt><dd>{data.creditLimit === null ? tl("No limit") : money(data.creditLimit)}</dd>
          <dt>{tl("Ledger balance")}</dt><dd>{money(data.ledgerBalance)}</dd>
          <dt>{tl("Open approved orders (not invoiced)")}</dt><dd>{money(data.openOrders)}</dd>
          <dt>{tl("Total exposure")}</dt><dd><strong>{money(data.exposure)}</strong></dd>
          {data.available !== null && <><dt>{tl("Available")}</dt><dd className={data.available < 0 ? "neg" : ""}>{money(data.available)}</dd></>}
        </dl>
      )}
    </Modal>
  );
}

function SalespersonsTab({ canManage }: { canManage: boolean }) {
  const tl = useT();
  const c = useCompany();
  const { salespersons, reload } = useSalespersons();
  const [editing, setEditing] = useState<Salesperson | "new" | null>(null);
  const [f, setF] = useState({ code: "", name: "", email: "", phone: "", isActive: true });
  const act = useAction();
  const open = (s: Salesperson | "new") => {
    setEditing(s); act.setError(null);
    setF(s === "new" ? { code: "", name: "", email: "", phone: "", isActive: true } : { code: s.code, name: s.name, email: s.email ?? "", phone: s.phone ?? "", isActive: s.isActive });
  };
  const save = () => {
    if (!f.code.trim() || !f.name.trim()) { act.setError(tl("Code and name are required.")); return; }
    void act.run(async () => {
      const body = { code: f.code.trim(), name: f.name.trim(), email: f.email || null, phone: f.phone || null, isActive: f.isActive };
      if (editing === "new") await api(`${c.base}/salespersons`, { method: "POST", body });
      else if (editing) await api(`${c.base}/salespersons/${editing.id}`, { method: "PUT", body });
      setEditing(null); await reload();
    });
  };
  return (
    <>
      {canManage && <div className="filters"><Button variant="primary" onClick={() => open("new")}>{tl("New salesperson")}</Button></div>}
      <div className="card">
        {salespersons.length === 0 ? <Empty title="No salespersons yet." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Email")}</th><th>{tl("Phone")}</th><th>{tl("Status")}</th><th /></tr></thead>
            <tbody>{salespersons.map((s) => (
              <tr key={s.id}><td className="mono">{s.code}</td><td>{s.name}</td><td>{s.email}</td><td>{s.phone}</td>
                <td>{s.isActive ? <Badge tone="good">{tl("Active")}</Badge> : <Badge>{tl("Inactive")}</Badge>}</td>
                <td>{canManage && <Button variant="ghost" onClick={() => open(s)}>{tl("Edit")}</Button>}</td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      <Modal title={editing === "new" ? tl("New salesperson") : tl("Edit salesperson")} open={editing !== null} onClose={() => setEditing(null)}
        footer={<><Button onClick={() => setEditing(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Code"><input value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} maxLength={20} /></Field>
          <Field label="Name"><input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} maxLength={200} /></Field>
          <Field label="Email"><input type="email" value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} maxLength={254} /></Field>
          <Field label="Phone"><input value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} maxLength={30} /></Field>
          <label className="check field wide"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} />{" "}{tl("Active")}</label>
        </div>
      </Modal>
    </>
  );
}
