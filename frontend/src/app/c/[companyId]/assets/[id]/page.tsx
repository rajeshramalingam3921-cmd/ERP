"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, monthLabel, parseAmount, todayIso, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { METHOD_LABEL, type AssetBookEntry, type AssetTransaction, type AssetTxType, type DepreciationMethod, type FixedAsset, type ScheduleMonth } from "@/lib/hrTypes";
import type { Customer, Paged, Supplier } from "@/lib/types";
import { TX_LABEL, txSummary } from "@/components/assets";
import { EmployeeSelect, useEmployees } from "@/components/hr";
import { AccountSelect, JournalLink, ReasonModal } from "@/components/purchasing";
import { Alert, Button, Empty, Field, Loading, Modal, PageHeader, StatusBadge, Tabs } from "@/components/ui";
import { Attachments } from "@/components/Attachments";
import { useT } from "@/lib/i18n";

type Tab = "transactions" | "schedule" | "history";
const TX_TITLE: Record<AssetTxType, string> = {
  Capitalisation: "Capitalise asset", Transfer: "Transfer asset", Impairment: "Record impairment", Disposal: "Dispose of or sell asset", Revision: "Revise depreciation",
};

export default function AssetDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: a, error, loading, reload } = useApi<FixedAsset>(`${c.base}/assets/${id}`);
  const { data: txs, reload: reloadTx } = useApi<AssetTransaction[]>(`${c.base}/asset-transactions${qs({ assetId: id })}`);
  const [tab, setTab] = useState<Tab>("transactions");
  const [request, setRequest] = useState<AssetTxType | null>(null);
  const [rejecting, setRejecting] = useState<AssetTransaction | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !a) return <Loading />;
  if (error || !a) return <Alert>{error ?? tl("Asset not found.")}</Alert>;
  const refresh = async (msg: string) => { setNotice(msg); await Promise.all([reload(), reloadTx()]); };
  const decide = (t: AssetTransaction, action: string, note?: string) => void act.run(async () => {
    await api(`${c.base}/asset-transactions/${t.id}/${action}`, { method: "POST", body: { note: note ?? null } });
    setRejecting(null);
    await refresh(action === "approve" ? tl("{action} approved and posted.", { action: tl(TX_LABEL[t.type]) }) : action === "reject" ? tl("Request rejected.") : tl("Request cancelled."));
  });
  const canManage = c.has("assets.manage"), canApprove = c.has("assets.approve");
  const pending = txs?.find((t) => t.status === "Pending");
  const types: AssetTxType[] = a.status === "Draft" ? ["Capitalisation"] : a.status === "Capitalised" ? ["Transfer", "Impairment", "Disposal", "Revision"] : [];

  return (
    <>
      <PageHeader title={`${a.code} · ${a.name}`}
        subtitle={<><StatusBadge status={a.status} /> &nbsp;{a.categoryCode} · {a.branchName}{a.location && ` · ${a.location}`}{a.custodianName && tl(" · with {custodianName}", { custodianName: a.custodianName })}</>}
        actions={<>
          <Link className="btn btn-ghost" href={`${c.path}/assets`}>{tl("All assets")}</Link>
          {canManage && !pending && types.map((t) => <Button key={t} variant={t === "Capitalisation" ? "primary" : "secondary"} onClick={() => { act.setError(null); setRequest(t); }}>
            {t === "Capitalisation" ? tl("Capitalise") : t === "Disposal" ? tl("Dispose / sell") : t === "Revision" ? tl("Revise depreciation") : tl(TX_LABEL[t])}</Button>)}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {pending && (
        <Alert kind="warning">
          <strong>{tl(TX_LABEL[pending.type])}{" "}{tl("awaiting approval")}</strong> ({date(pending.date)}): {txSummary(pending, c, tl)}.{" "}
          {canApprove && pending.createdBy !== me?.user.id && <>
            <Button variant="primary" busy={act.busy} onClick={() => decide(pending, "approve")}>{tl("Approve & post")}</Button>{" "}
            <Button variant="danger" onClick={() => setRejecting(pending)}>{tl("Reject")}</Button>{" "}</>}
          {canManage && <Button variant="ghost" busy={act.busy} onClick={() => decide(pending, "cancel")}>{tl("Withdraw")}</Button>}
        </Alert>
      )}
      <div className="grid grid-4">
        {([[tl("Cost"), a.cost], [tl("Accumulated depreciation"), a.accumulatedDepreciation], [tl("Net book value"), a.netBookValue], [tl("Residual value"), a.residualValue]] as const).map(([l, v]) => (
          <div key={l} className="card stat"><div className="stat-label">{l}</div><div className="stat-value">{money(v)}</div></div>
        ))}
      </div>
      <div className="card" style={{ marginTop: 16 }}><div className="card-body">
        <dl className="meta-list">
          <dt>{tl("Depreciation")}</dt><dd>{tl(METHOD_LABEL[a.method])} · {a.method === "StraightLine" ? tl("{months} months ({used} used)", { months: a.usefulLifeMonths ?? 0, used: a.monthsDepreciated }) : tl("{rate}% a year", { rate: a.wdvRate ?? 0 })}</dd>
          <dt>{tl("Depreciated to")}</dt><dd>{a.depreciatedTo ? monthLabel(a.depreciatedTo) : tl("Not yet")}</dd>
          <dt>{tl("Acquired / in use from")}</dt><dd>{date(a.acquisitionDate) || "—"} / {date(a.capitalisationDate) || "—"}</dd>
          {a.disposalDate && <><dt>{tl("Disposed")}</dt><dd>{date(a.disposalDate)}</dd></>}
          <dt>{tl("Serial number")}</dt><dd className="mono">{a.serialNumber ?? "—"}</dd>
          {a.description && <><dt>{tl("Description")}</dt><dd>{a.description}</dd></>}
        </dl>
      </div></div>
      <div style={{ marginTop: 16 }}><Tabs tabs={[{ id: "transactions", label: "Transactions" }, { id: "schedule", label: "Depreciation schedule" }, { id: "history", label: "Book history" }]}
        value={tab} onChange={setTab} /></div>
      {tab === "transactions" && (
        <div className="card">
          {!txs ? <Loading /> : txs.length === 0 ? <Empty title="No transactions yet." /> : (
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Date")}</th><th>{tl("Type")}</th><th>{tl("Details")}</th><th>{tl("Status")}</th><th>{tl("Requested")}</th><th>{tl("Decided")}</th><th /></tr></thead>
              <tbody>{txs.map((t) => (
                <tr key={t.id}><td>{date(t.date)}</td><td>{tl(TX_LABEL[t.type])}</td>
                  <td>{txSummary(t, c, tl)}{t.type === "Disposal" && t.status === "Posted" && <div className="small">{tl("Depreciation to date")}{" "}{money(t.depreciationCharged)}; {t.gainLoss >= 0 ? tl("gain {amount}", { amount: money(t.gainLoss) }) : tl("loss {amount}", { amount: money(-t.gainLoss) })}</div>}
                    {t.decisionNote && <div className="muted small">{t.decisionNote}</div>}</td>
                  <td><StatusBadge status={t.status} /></td><td className="small">{dateTime(t.createdAt)}</td><td className="small">{dateTime(t.decidedAt)}</td>
                  <td>{t.journalIds.map((j, i) => <span key={j}>{i > 0 && " · "}<JournalLink id={j}>{tl("Journal")}</JournalLink></span>)}</td></tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
      )}
      {tab === "schedule" && <Schedule a={a} />}
      {tab === "history" && <History a={a} />}
      {request && <RequestModal a={a} type={request} onClose={() => setRequest(null)} onDone={() => { setRequest(null); void refresh(tl("Request saved; another user approves it.")); }} />}
      <ReasonModal title={tl("Reject asset transaction")} open={!!rejecting} onClose={() => setRejecting(null)} busy={act.busy} onConfirm={(r) => rejecting && decide(rejecting, "reject", r)} />
      <div className="no-print"><Attachments entityType="FixedAsset" entityId={id} /></div>
    </>
  );
}

function Schedule({ a }: { a: FixedAsset }) {
  const tl = useT();
  const c = useCompany();
  const [cost, setCost] = useState("");
  const [from, setFrom] = useState(todayIso());
  const draft = a.status === "Draft";
  const costNum = parseAmount(cost);
  const path = a.status === "Disposed" ? null : draft ? (costNum ? `${c.base}/assets/${a.id}/schedule${qs({ months: 120, cost: costNum, date: from })}` : null) : `${c.base}/assets/${a.id}/schedule?months=120`;
  const { data, error } = useApi<ScheduleMonth[]>(path);
  return (
    <div className="card">
      {draft && <div className="card-body filters">
        <Field label="Preview cost"><input value={cost} onChange={(e) => setCost(e.target.value)} inputMode="decimal" /></Field>
        <Field label="In use from"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
      </div>}
      <Alert>{error}</Alert>
      {a.status === "Disposed" ? <Empty title="The asset has been disposed of." /> : !path ? <Empty title="Enter a cost to preview the schedule." /> : !data ? <Loading /> : data.length === 0 ? <Empty title="Fully depreciated." /> : (
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Month")}</th><th className="num">{tl("Opening book value")}</th><th className="num">{tl("Depreciation")}</th><th className="num">{tl("Closing book value")}</th></tr></thead>
          <tbody>{data.map((m) => <tr key={m.month}><td>{monthLabel(m.month)}</td><td className="num">{money(m.openingNbv)}</td><td className="num">{money(m.amount)}</td><td className="num">{money(m.closingNbv)}</td></tr>)}</tbody>
        </table></div>
      )}
      <p className="muted small card-body">{tl("Projection from current values. Impairments and revisions change later months; nothing posts until a depreciation run is approved.")}</p>
    </div>
  );
}

function History({ a }: { a: FixedAsset }) {
  const tl = useT();
  const c = useCompany();
  const { data, error } = useApi<AssetBookEntry[]>(`${c.base}/assets/${a.id}/history`);
  return (
    <div className="card">
      <Alert>{error}</Alert>
      {!data ? <Loading /> : data.length === 0 ? <Empty title="Nothing posted yet." /> : (
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Date")}</th><th>{tl("Entry")}</th><th className="num">{tl("Cost")}</th><th className="num">{tl("Depreciation")}</th><th className="num">{tl("Impairment")}</th></tr></thead>
          <tbody>{data.map((e, i) => <tr key={i}><td>{date(e.date)}</td><td>{tl(words(e.kind))}</td><td className="num">{money(e.costChange)}</td><td className="num">{money(e.depreciationChange)}</td><td className="num">{money(e.impairmentChange)}</td></tr>)}</tbody>
        </table></div>
      )}
    </div>
  );
}

function RequestModal({ a, type, onClose, onDone }: { a: FixedAsset; type: AssetTxType; onClose: () => void; onDone: () => void }) {
  const tl = useT();
  const c = useCompany();
  const employees = useEmployees(type === "Transfer");
  const { data: suppliers } = useApi<Paged<Supplier>>(type === "Capitalisation" ? `${c.base}/suppliers?pageSize=200` : null);
  const { data: customers } = useApi<Paged<Customer>>(type === "Disposal" ? `${c.base}/customers?pageSize=200` : null);
  const [key] = useState(newIdempotencyKey);
  const nextMonth = a.depreciatedTo ? (() => { const d = new Date(`${a.depreciatedTo}T00:00:00`); d.setMonth(d.getMonth() + 1); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-01`; })() : null;
  const [f, setF] = useState({
    date: type === "Capitalisation" ? (a.acquisitionDate ?? todayIso()) : (nextMonth && nextMonth > todayIso() ? nextMonth : todayIso()),
    amount: "", account: "", partyId: "", openingAccumulated: "", openingDepreciatedTo: "", toBranchId: a.branchId, toLocation: "", toCustodianId: "",
    clearCustodian: false, clearingAccountId: "", method: a.method as DepreciationMethod, usefulLifeMonths: a.usefulLifeMonths?.toString() ?? "",
    wdvRate: a.wdvRate?.toString() ?? "", residualValue: type === "Revision" ? String(a.residualValue) : "", notes: "",
  });
  const act = useAction();
  const acct = c.accounts.find((x) => x.id === f.account);
  const ledgers = c.accounts.filter((x) => !x.isGroup && x.isActive);
  const submit = () => {
    const amount = f.amount.trim() === "" ? 0 : parseAmount(f.amount);
    if (amount === null) { act.setError(tl("Amounts take up to 2 decimals.")); return; }
    const opening = f.openingAccumulated.trim() === "" ? 0 : parseAmount(f.openingAccumulated);
    if (opening === null) { act.setError(tl("Amounts take up to 2 decimals.")); return; }
    const party = acct?.subtype === "Payable" ? { partyType: "Supplier", partyId: f.partyId || null } : acct?.subtype === "Receivable" ? { partyType: "Customer", partyId: f.partyId || null } : {};
    const body: Record<string, unknown> = { type, date: f.date, amount, notes: f.notes.trim() || null, ...party };
    if (type === "Capitalisation") Object.assign(body, { creditAccountId: f.account || null, openingAccumulated: opening, openingDepreciatedTo: opening > 0 && f.openingDepreciatedTo ? `${f.openingDepreciatedTo}-01` : null,
      residualValue: f.residualValue.trim() === "" ? null : parseAmount(f.residualValue) });
    if (type === "Impairment") body.expenseAccountId = f.account || null;
    if (type === "Disposal") body.proceedsAccountId = f.account || null;
    if (type === "Transfer") Object.assign(body, { toBranchId: f.toBranchId, toLocation: f.toLocation.trim() || null, toCustodianId: f.toCustodianId || null,
      clearCustodian: f.clearCustodian, clearingAccountId: f.toBranchId !== a.branchId ? f.clearingAccountId || null : null });
    if (type === "Revision") Object.assign(body, { method: f.method, usefulLifeMonths: f.method === "StraightLine" ? Number(f.usefulLifeMonths) || null : null,
      wdvRate: f.method === "WrittenDownValue" ? Number(f.wdvRate) || null : null, residualValue: parseAmount(f.residualValue) });
    void act.run(async () => {
      await api(`${c.base}/assets/${a.id}/transactions`, { method: "POST", body, headers: { "Idempotency-Key": key } });
      onDone();
    });
  };
  const title = tl(TX_TITLE[type]);
  return (
    <Modal title={title} open onClose={onClose} size="lg"
      footer={<><Button onClick={onClose}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={submit}>{tl("Submit for approval")}</Button></>}>
      <Alert>{act.error}</Alert>
      {type !== "Capitalisation" && type !== "Revision" && nextMonth && <p className="muted small">{tl("Depreciation is posted to {to}; date this in {next}.", { to: monthLabel(a.depreciatedTo!), next: monthLabel(nextMonth) })}</p>}
      <div className="form-grid">
        {type !== "Revision" && <Field label={type === "Capitalisation" ? tl("Date put to use") : tl("Date")}><input type="date" value={f.date} onChange={(e) => setF({ ...f, date: e.target.value })} /></Field>}
        {type === "Capitalisation" && <>
          <Field label="Cost"><input value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value })} inputMode="decimal" /></Field>
          <AccountSelect label={tl("Credit ledger")} value={f.account} onChange={(v) => setF({ ...f, account: v, partyId: "" })}
            accounts={ledgers.filter((x) => !["Inventory", "Receivable"].includes(x.subtype))} />
          {acct?.subtype === "Payable" && <Field label="Supplier"><select value={f.partyId} onChange={(e) => setF({ ...f, partyId: e.target.value })}><option value="">{tl("Select…")}</option>
            {(suppliers?.items ?? []).map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}</select></Field>}
          <Field label="Residual value" hint="Blank: the category's percentage of cost."><input value={f.residualValue} onChange={(e) => setF({ ...f, residualValue: e.target.value })} inputMode="decimal" /></Field>
          <Field label="Depreciation brought in" hint="Only for an asset already part-depreciated before this system."><input value={f.openingAccumulated} onChange={(e) => setF({ ...f, openingAccumulated: e.target.value })} inputMode="decimal" /></Field>
          {f.openingAccumulated.trim() !== "" && f.openingAccumulated.trim() !== "0" &&
            <Field label="Depreciated up to (month)"><input type="month" value={f.openingDepreciatedTo} onChange={(e) => setF({ ...f, openingDepreciatedTo: e.target.value })} /></Field>}
        </>}
        {type === "Impairment" && <>
          <Field label="Impairment amount" hint={tl("Up to the net book value, {netBookValue}.", { netBookValue: money(a.netBookValue) })}><input value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value })} inputMode="decimal" /></Field>
          <AccountSelect label={tl("Impairment expense ledger")} value={f.account} onChange={(v) => setF({ ...f, account: v })} accounts={ledgers.filter((x) => x.type === "Expense")} />
        </>}
        {type === "Disposal" && <>
          <Field label="Sale proceeds" hint="0 if scrapped."><input value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value })} inputMode="decimal" /></Field>
          <AccountSelect label={tl("Proceeds received into")} value={f.account} onChange={(v) => setF({ ...f, account: v, partyId: "" })}
            accounts={ledgers.filter((x) => x.type === "Asset" && !["Inventory", "Payable"].includes(x.subtype))} />
          {acct?.subtype === "Receivable" && <Field label="Customer"><select value={f.partyId} onChange={(e) => setF({ ...f, partyId: e.target.value })}><option value="">{tl("Select…")}</option>
            {(customers?.items ?? []).map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}</select></Field>}
        </>}
        {type === "Transfer" && <>
          <Field label="To branch"><select value={f.toBranchId} onChange={(e) => setF({ ...f, toBranchId: e.target.value })}>
            {c.branches.filter((b) => b.isActive).map((b) => <option key={b.id} value={b.id}>{b.name}{b.id === a.branchId ? tl(" (current)") : ""}</option>)}</select></Field>
          {f.toBranchId !== a.branchId && <AccountSelect label={tl("Inter-branch clearing ledger")} value={f.clearingAccountId} onChange={(v) => setF({ ...f, clearingAccountId: v })}
            accounts={ledgers.filter((x) => x.subtype === "None")} />}
          <Field label="New location"><input value={f.toLocation} onChange={(e) => setF({ ...f, toLocation: e.target.value })} maxLength={200} /></Field>
          <EmployeeSelect label={tl("New custodian")} optional="Unchanged" value={f.toCustodianId} onChange={(v) => setF({ ...f, toCustodianId: v, clearCustodian: false })} employees={employees} />
          <label className="check"><input type="checkbox" checked={f.clearCustodian} onChange={(e) => setF({ ...f, clearCustodian: e.target.checked, toCustodianId: "" })} />{" "}{tl("Remove the custodian")}</label>
        </>}
        {type === "Revision" && <>
          <Field label="Method"><select value={f.method} onChange={(e) => setF({ ...f, method: e.target.value as DepreciationMethod })}>
            <option value="StraightLine">{tl("Straight line")}</option><option value="WrittenDownValue">{tl("Written-down value")}</option></select></Field>
          {f.method === "StraightLine"
            ? <Field label="Total useful life (months)" hint={tl("{monthsDepreciated} months already used.", { monthsDepreciated: a.monthsDepreciated })}><input value={f.usefulLifeMonths} onChange={(e) => setF({ ...f, usefulLifeMonths: e.target.value })} inputMode="numeric" /></Field>
            : <Field label="Annual rate (%)"><input value={f.wdvRate} onChange={(e) => setF({ ...f, wdvRate: e.target.value })} inputMode="decimal" /></Field>}
          <Field label="Residual value"><input value={f.residualValue} onChange={(e) => setF({ ...f, residualValue: e.target.value })} inputMode="decimal" /></Field>
        </>}
        <Field label="Notes" wide><input value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} maxLength={500} /></Field>
      </div>
      {type === "Revision" && <p className="muted small">{tl("Applies from the next undepreciated month; earlier depreciation is not restated.")}</p>}
    </Modal>
  );
}
