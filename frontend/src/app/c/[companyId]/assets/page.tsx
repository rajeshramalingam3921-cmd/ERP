"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { api, qs } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, money, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { METHOD_LABEL, type AssetCategory, type AssetTransaction, type DepreciationMethod, type FixedAsset } from "@/lib/hrTypes";
import type { Paged } from "@/lib/types";
import { AccountSelect, BranchSelect, ReasonModal, defaultBranchId } from "@/components/purchasing";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Pagination, StatusBadge, Tabs } from "@/components/ui";
import { TX_LABEL, txSummary } from "@/components/assets";
import { useT } from "@/lib/i18n";

type Tab = "assets" | "categories" | "pending";

export default function AssetsPage() {
  const c = useCompany();
  const [tab, setTab] = useState<Tab>("assets");
  return (
    <>
      <PageHeader title="Fixed assets" subtitle="Asset register, categories and asset transactions awaiting approval." />
      <Tabs tabs={[{ id: "assets", label: "Assets" }, { id: "categories", label: "Categories" }, { id: "pending", label: "Awaiting approval" }]} value={tab} onChange={setTab} />
      {tab === "assets" && <AssetList />}
      {tab === "categories" && <Categories />}
      {tab === "pending" && <Pending canApprove={c.has("assets.approve")} />}
    </>
  );
}

function AssetList() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [search, setSearch] = useState("");
  const [debounced, setDebounced] = useState("");
  const [status, setStatus] = useState("");
  const [categoryId, setCategoryId] = useState("");
  const [page, setPage] = useState(1);
  const { data: cats } = useApi<AssetCategory[]>(`${c.base}/asset-categories`);
  useEffect(() => { const t = setTimeout(() => setDebounced(search), 300); return () => clearTimeout(t); }, [search]);
  useEffect(() => setPage(1), [debounced, status, categoryId]);
  const { data, error } = useApi<Paged<FixedAsset>>(`${c.base}/assets${qs({ search: debounced, status, categoryId, page, pageSize: 25 })}`);
  const [adding, setAdding] = useState(false);
  const [f, setF] = useState({ branchId: defaultBranchId(c.branches), categoryId: "", code: "", name: "", serialNumber: "", location: "", acquisitionDate: todayIso(), description: "" });
  const act = useAction();
  const save = () => {
    if (!f.categoryId || !f.code.trim() || !f.name.trim()) { act.setError(tl("Category, code and name are required.")); return; }
    void act.run(async () => {
      const a = await api<FixedAsset>(`${c.base}/assets`, { method: "POST", body: {
        ...f, code: f.code.trim(), name: f.name.trim(), serialNumber: f.serialNumber.trim() || null, location: f.location.trim() || null,
        description: f.description.trim() || null, acquisitionDate: f.acquisitionDate || null,
      } });
      router.push(`${c.path}/assets/${a.id}`);
    });
  };
  return (
    <>
      <div className="filters">
        <Field label="Search"><input type="search" placeholder={tl("Code, name or serial")} value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
          <option value="Draft">{tl("Draft")}</option><option value="Capitalised">{tl("In use")}</option><option value="Disposed">{tl("Disposed")}</option></select></Field>
        <Field label="Category"><select value={categoryId} onChange={(e) => setCategoryId(e.target.value)}><option value="">{tl("All")}</option>
          {(cats ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
        <div className="spacer" />
        {c.has("assets.manage") && <Button variant="primary" onClick={() => { act.setError(null); setAdding(true); }}>{tl("Register asset")}</Button>}
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {!data ? <Loading /> : data.items.length === 0 ? <Empty title="No assets found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Category")}</th><th>{tl("Branch")}</th><th>{tl("Location")}</th><th>{tl("In use from")}</th><th className="num">{tl("Cost")}</th><th className="num">{tl("Net book value")}</th><th>{tl("Status")}</th></tr></thead>
            <tbody>{data.items.map((a) => (
              <tr key={a.id}><td className="mono"><Link href={`${c.path}/assets/${a.id}`}>{a.code}</Link></td><td>{a.name}</td><td>{a.categoryCode}</td><td>{a.branchName}</td>
                <td>{a.location ?? ""}{a.custodianName && <div className="muted small">{a.custodianName}</div>}</td><td>{date(a.capitalisationDate)}</td>
                <td className="num">{money(a.cost)}</td><td className="num">{money(a.netBookValue)}</td>
                <td><StatusBadge status={a.status} />{a.pendingTransactionId && <div><Badge tone="warn">{tl("Pending")}</Badge></div>}</td></tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
      <Modal title="Register asset" open={adding} onClose={() => setAdding(false)} size="lg"
        footer={<><Button onClick={() => setAdding(false)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Register")}</Button></>}>
        <Alert>{act.error}</Alert>
        {(cats ?? []).length === 0 ? <Empty title="Set up an asset category first." /> : (
          <div className="form-grid">
            <Field label="Asset category"><select value={f.categoryId} onChange={(e) => setF({ ...f, categoryId: e.target.value })}><option value="">{tl("Select…")}</option>
              {(cats ?? []).filter((x) => x.isActive).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
            <BranchSelect value={f.branchId} onChange={(branchId) => setF({ ...f, branchId })} />
            <Field label="Asset code"><input value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} maxLength={30} /></Field>
            <Field label="Asset name"><input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} maxLength={200} /></Field>
            <Field label="Serial number"><input value={f.serialNumber} onChange={(e) => setF({ ...f, serialNumber: e.target.value })} maxLength={100} /></Field>
            <Field label="Location"><input value={f.location} onChange={(e) => setF({ ...f, location: e.target.value })} maxLength={200} /></Field>
            <Field label="Acquired on"><input type="date" value={f.acquisitionDate} onChange={(e) => setF({ ...f, acquisitionDate: e.target.value })} /></Field>
            <Field label="Description" wide><textarea value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} maxLength={1000} /></Field>
          </div>
        )}
        <p className="muted small">{tl("The asset starts as a draft with the category's depreciation defaults. Capitalise it from its page; the cost is posted when another user approves.")}</p>
      </Modal>
    </>
  );
}

type CatForm = {
  code: string; name: string; assetAccountId: string; accumulatedDepreciationAccountId: string; depreciationExpenseAccountId: string;
  disposalGainAccountId: string; disposalLossAccountId: string; defaultMethod: DepreciationMethod; defaultUsefulLifeMonths: string; defaultWdvRate: string;
  defaultResidualPercent: string; taxHalfRateDaysThreshold: string; taxOpeningWdv: string; taxOpeningYearStart: string; taxRates: { effectiveFrom: string; rate: string }[]; isActive: boolean;
};

function Categories() {
  const tl = useT();
  const c = useCompany();
  const { data, error, reload } = useApi<AssetCategory[]>(`${c.base}/asset-categories`);
  const [editing, setEditing] = useState<AssetCategory | "new" | null>(null);
  const blank: CatForm = {
    code: "", name: "", assetAccountId: "", accumulatedDepreciationAccountId: "", depreciationExpenseAccountId: "", disposalGainAccountId: "", disposalLossAccountId: "",
    defaultMethod: "StraightLine", defaultUsefulLifeMonths: "60", defaultWdvRate: "", defaultResidualPercent: "0", taxHalfRateDaysThreshold: "", taxOpeningWdv: "0",
    taxOpeningYearStart: "", taxRates: [], isActive: true,
  };
  const [f, setF] = useState<CatForm>(blank);
  const act = useAction();
  const canManage = c.has("assets.manage");
  const ledgers = (type: string) => c.accounts.filter((a) => !a.isGroup && a.isActive && a.type === type && !["Payable", "Receivable", "Cash", "Bank", "Inventory"].includes(a.subtype));
  const open = (x: AssetCategory | "new") => {
    act.setError(null); setEditing(x);
    setF(x === "new" ? blank : {
      ...x, defaultUsefulLifeMonths: x.defaultUsefulLifeMonths?.toString() ?? "", defaultWdvRate: x.defaultWdvRate?.toString() ?? "",
      defaultResidualPercent: String(x.defaultResidualPercent), taxHalfRateDaysThreshold: x.taxHalfRateDaysThreshold?.toString() ?? "",
      taxOpeningWdv: String(x.taxOpeningWdv), taxOpeningYearStart: x.taxOpeningYearStart ?? "", taxRates: x.taxRates.map((r) => ({ effectiveFrom: r.effectiveFrom, rate: String(r.rate) })),
    });
  };
  const n = (s: string) => (s.trim() === "" ? null : Number(s));
  const save = () => {
    const body = {
      ...f, code: f.code.trim(), name: f.name.trim(), defaultUsefulLifeMonths: f.defaultMethod === "StraightLine" ? n(f.defaultUsefulLifeMonths) : null,
      defaultWdvRate: f.defaultMethod === "WrittenDownValue" ? n(f.defaultWdvRate) : null, defaultResidualPercent: n(f.defaultResidualPercent) ?? 0,
      taxHalfRateDaysThreshold: n(f.taxHalfRateDaysThreshold), taxOpeningWdv: n(f.taxOpeningWdv) ?? 0, taxOpeningYearStart: f.taxOpeningYearStart || null,
      taxRates: f.taxRates.map((r) => ({ effectiveFrom: r.effectiveFrom, rate: Number(r.rate) })),
    };
    if ([body.defaultUsefulLifeMonths, body.defaultWdvRate, body.defaultResidualPercent, body.taxHalfRateDaysThreshold, body.taxOpeningWdv, ...body.taxRates.map((r) => r.rate)]
      .some((v) => v !== null && !Number.isFinite(v))) { act.setError(tl("Numbers only in the depreciation and tax fields.")); return; }
    void act.run(async () => {
      if (editing === "new") await api(`${c.base}/asset-categories`, { method: "POST", body });
      else if (editing) await api(`${c.base}/asset-categories/${editing.id}`, { method: "PUT", body });
      setEditing(null); await reload();
    });
  };
  return (
    <>
      <Alert>{error}</Alert>
      <div className="card">
        <div className="card-head"><h2>{tl("Asset categories")}</h2>{canManage && <Button variant="primary" onClick={() => open("new")}>{tl("New category")}</Button>}</div>
        {!data ? <Loading /> : data.length === 0 ? <Empty title="No asset categories yet." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Book depreciation")}</th><th>{tl("Residual")}</th><th>{tl("Tax rate (latest)")}</th><th>{tl("Status")}</th><th /></tr></thead>
            <tbody>{data.map((x) => {
              const tax = x.taxRates[x.taxRates.length - 1];
              return <tr key={x.id}><td className="mono">{x.code}</td><td>{x.name}</td>
                <td>{tl(METHOD_LABEL[x.defaultMethod])} · {x.defaultMethod === "StraightLine" ? tl("{months} months", { months: x.defaultUsefulLifeMonths ?? 0 }) : tl("{rate}% a year", { rate: x.defaultWdvRate ?? 0 })}</td>
                <td>{x.defaultResidualPercent}%</td><td>{tax ? tl("{rate}% from {effectiveFrom}", { rate: tax.rate, effectiveFrom: date(tax.effectiveFrom) }) : <span className="muted">{tl("Not set")}</span>}</td>
                <td>{x.isActive ? <Badge tone="good">{tl("Active")}</Badge> : <Badge>{tl("Inactive")}</Badge>}</td>
                <td>{canManage && <Button variant="ghost" onClick={() => open(x)}>{tl("Edit")}</Button>}</td></tr>;
            })}</tbody>
          </table></div>
        )}
      </div>
      <Modal title={editing === "new" ? tl("New asset category") : tl("Edit asset category")} open={editing !== null} onClose={() => setEditing(null)} size="lg"
        footer={<><Button onClick={() => setEditing(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Category code"><input value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} maxLength={20} /></Field>
          <Field label="Category name"><input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} maxLength={200} /></Field>
          <AccountSelect label={tl("Asset ledger")} value={f.assetAccountId} onChange={(v) => setF({ ...f, assetAccountId: v })} accounts={ledgers("Asset")} />
          <AccountSelect label={tl("Accumulated depreciation ledger")} value={f.accumulatedDepreciationAccountId} onChange={(v) => setF({ ...f, accumulatedDepreciationAccountId: v })} accounts={ledgers("Asset")} />
          <AccountSelect label={tl("Depreciation expense ledger")} value={f.depreciationExpenseAccountId} onChange={(v) => setF({ ...f, depreciationExpenseAccountId: v })} accounts={ledgers("Expense")} />
          <AccountSelect label={tl("Gain on disposal ledger")} value={f.disposalGainAccountId} onChange={(v) => setF({ ...f, disposalGainAccountId: v })} accounts={ledgers("Income")} />
          <AccountSelect label={tl("Loss on disposal ledger")} value={f.disposalLossAccountId} onChange={(v) => setF({ ...f, disposalLossAccountId: v })} accounts={ledgers("Expense")} />
          <Field label="Book depreciation method"><select value={f.defaultMethod} onChange={(e) => setF({ ...f, defaultMethod: e.target.value as DepreciationMethod })}>
            <option value="StraightLine">{tl("Straight line")}</option><option value="WrittenDownValue">{tl("Written-down value")}</option></select></Field>
          {f.defaultMethod === "StraightLine"
            ? <Field label="Useful life (months)"><input value={f.defaultUsefulLifeMonths} onChange={(e) => setF({ ...f, defaultUsefulLifeMonths: e.target.value })} inputMode="numeric" /></Field>
            : <Field label="Annual rate (%)"><input value={f.defaultWdvRate} onChange={(e) => setF({ ...f, defaultWdvRate: e.target.value })} inputMode="decimal" /></Field>}
          <Field label="Residual value (% of cost)"><input value={f.defaultResidualPercent} onChange={(e) => setF({ ...f, defaultResidualPercent: e.target.value })} inputMode="decimal" /></Field>
          <label className="check"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} />{" "}{tl("Active")}</label>
        </div>
        <h3>{tl("Tax depreciation (kept separate from the books)")}</h3>
        <p className="muted small">{tl("Enter the written-down-value rates that apply to this block, with the tax year each takes effect. Nothing is built in.")}</p>
        <div className="form-grid">
          <Field label="Half rate if used fewer than (days)" hint="Leave blank if no such rule applies."><input value={f.taxHalfRateDaysThreshold} onChange={(e) => setF({ ...f, taxHalfRateDaysThreshold: e.target.value })} inputMode="numeric" /></Field>
          <Field label="Opening tax written-down value"><input value={f.taxOpeningWdv} onChange={(e) => setF({ ...f, taxOpeningWdv: e.target.value })} inputMode="decimal" /></Field>
          <Field label="At the start of tax year"><input type="date" value={f.taxOpeningYearStart} onChange={(e) => setF({ ...f, taxOpeningYearStart: e.target.value })} /></Field>
        </div>
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Tax year from")}</th><th>{tl("Rate %")}</th><th /></tr></thead>
          <tbody>{f.taxRates.map((r, i) => (
            <tr key={i}><td><input type="date" aria-label={tl("Tax rate {n} from", { n: i + 1 })} value={r.effectiveFrom} onChange={(e) => setF({ ...f, taxRates: f.taxRates.map((x, j) => j === i ? { ...x, effectiveFrom: e.target.value } : x) })} /></td>
              <td><input aria-label={tl("Tax rate {n} percent", { n: i + 1 })} value={r.rate} onChange={(e) => setF({ ...f, taxRates: f.taxRates.map((x, j) => j === i ? { ...x, rate: e.target.value } : x) })} inputMode="decimal" /></td>
              <td><Button variant="ghost" onClick={() => setF({ ...f, taxRates: f.taxRates.filter((_, j) => j !== i) })}>{tl("Remove")}</Button></td></tr>
          ))}</tbody>
        </table></div>
        <Button onClick={() => setF({ ...f, taxRates: [...f.taxRates, { effectiveFrom: "", rate: "" }] })}>{tl("Add tax rate")}</Button>
      </Modal>
    </>
  );
}

function Pending({ canApprove }: { canApprove: boolean }) {
  const tl = useT();
  const c = useCompany();
  const { me } = useAuth();
  const { data, error, reload } = useApi<AssetTransaction[]>(`${c.base}/asset-transactions?status=Pending`);
  const [rejecting, setRejecting] = useState<AssetTransaction | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const decide = (t: AssetTransaction, action: string, note?: string) => void act.run(async () => {
    await api(`${c.base}/asset-transactions/${t.id}/${action}`, { method: "POST", body: { note: note ?? null } });
    setRejecting(null); setNotice(action === "approve" ? tl("Approved and posted.") : tl("Rejected.")); await reload();
  });
  return (
    <>
      <Alert kind="success">{notice}</Alert>
      <Alert>{error ?? act.error}</Alert>
      <div className="card">
        {!data ? <Loading /> : data.length === 0 ? <Empty title="Nothing is awaiting approval." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Asset")}</th><th>{tl("Transaction")}</th><th>{tl("Date")}</th><th>{tl("Details")}</th><th /></tr></thead>
            <tbody>{data.map((t) => (
              <tr key={t.id}><td><Link href={`${c.path}/assets/${t.assetId}`}>{t.assetCode}</Link> · {t.assetName}</td><td>{tl(TX_LABEL[t.type])}</td><td>{date(t.date)}</td>
                <td>{txSummary(t, c, tl)}{t.notes && <div className="muted small">{t.notes}</div>}</td>
                <td className="row gap-sm">{canApprove && t.createdBy !== me?.user.id ? <>
                  <Button variant="primary" busy={act.busy} onClick={() => decide(t, "approve")}>{tl("Approve & post")}</Button>
                  <Button variant="danger" onClick={() => setRejecting(t)}>{tl("Reject")}</Button></> : <span className="muted small">{tl("Awaiting another approver")}</span>}</td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      <ReasonModal title={tl("Reject asset transaction")} open={!!rejecting} onClose={() => setRejecting(null)} busy={act.busy} onConfirm={(r) => rejecting && decide(rejecting, "reject", r)} />
    </>
  );
}
