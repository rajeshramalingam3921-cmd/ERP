"use client";
import { useState } from "react";
import Link from "@/components/Link";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { CompanyCurrency, ExchangeRate, ForexGainLossResult } from "@/lib/phase10Types";
import { Alert, Badge, Button, Field, Loading, PageHeader } from "@/components/ui";
import { rich, useT } from "@/lib/i18n";

export default function CurrenciesPage() {
  const tl = useT();
  const c = useCompany();
  const { data: currencies, loading, error, reload } = useApi<CompanyCurrency[]>(`${c.base}/currencies`);
  const { data: rates, reload: reloadRates } = useApi<ExchangeRate[]>(`${c.base}/currencies/rates`);
  const act = useAction();

  const [code, setCode] = useState("USD");
  const [name, setName] = useState("US Dollar");
  const [symbol, setSymbol] = useState("$");

  const [rCode, setRCode] = useState("USD");
  const [rDate, setRDate] = useState(todayIso);
  const [rVal, setRVal] = useState("84.00");

  const [fxBranch, setFxBranch] = useState(c.branches[0]?.id ?? "");
  const [fxDate, setFxDate] = useState(todayIso);
  const [fxCode, setFxCode] = useState("USD");
  const [fxAmt, setFxAmt] = useState("1000");
  const [fxOrig, setFxOrig] = useState("84.00");
  const [fxSettle, setFxSettle] = useState("84.50");
  const [fxAccount, setFxAccount] = useState("");
  const [fxRes, setFxRes] = useState<ForexGainLossResult | null>(null);

  const canManage = c.has("company.manage");
  const bankAccounts = c.accounts.filter((a) => !a.isGroup && a.isActive);

  const addCurrency = async (e: React.FormEvent) => {
    e.preventDefault();
    const ok = await act.run(() => api(`${c.base}/currencies`, { method: "POST", body: { code, name, symbol, decimalPlaces: 2, isActive: true } }), tl("Currency saved."));
    if (ok) { reload(); setRCode(code.toUpperCase()); }
  };

  const addRate = async (e: React.FormEvent) => {
    e.preventDefault();
    const ok = await act.run(() => api(`${c.base}/currencies/rates`, { method: "POST", body: { currencyCode: rCode, effectiveDate: rDate, rateToBase: Number(rVal) } }), tl("Exchange rate saved."));
    if (ok) { reload(); reloadRates(); }
  };

  const postFx = async (e: React.FormEvent) => {
    e.preventDefault();
    const res = await act.run(() => api<ForexGainLossResult>(`${c.base}/currencies/forex-gain-loss`, {
      method: "POST",
      body: { branchId: fxBranch, entryDate: fxDate, currencyCode: fxCode, foreignAmount: Number(fxAmt), originalRate: Number(fxOrig), settlementRate: Number(fxSettle), counterAccountId: fxAccount },
    }), tl("Forex journal posted."));
    if (res) setFxRes(res);
  };

  return (
    <div className="stack">
      <PageHeader title="Multi-currency & Forex" subtitle={tl("Base currency: {currency} · Manage foreign currencies, dated exchange rates and realized forex gain/loss", { currency: c.company.baseCurrency })} />
      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert tone="good">{act.notice}</Alert>}

      <div className="grid grid-2">
        <div className="card">
          <div className="card-head"><h2>{tl("Enabled foreign currencies")}</h2></div>
          <div className="card-body stack">
            {loading ? <Loading /> : (
              <div className="table-wrap"><table className="table">
                <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Symbol")}</th><th className="num">{tl("Latest rate")}</th><th>{tl("Status")}</th></tr></thead>
                <tbody>
                  {(currencies ?? []).length === 0 ? <tr><td colSpan={5} className="muted">{tl("No foreign currencies added yet.")}</td></tr> : (currencies ?? []).map((x) => (
                    <tr key={x.id}><td className="mono">{x.code}</td><td>{x.name}</td><td>{x.symbol}</td>
                      <td className="num">{x.latestRate ? `${x.latestRate.toFixed(4)} (${date(x.latestRateDate!)})` : "—"}</td>
                      <td><Badge tone={x.isActive ? "good" : "neutral"}>{x.isActive ? tl("Active") : tl("Inactive")}</Badge></td></tr>
                  ))}
                </tbody>
              </table></div>
            )}
            {canManage && (
              <form className="row wrap gap-sm" onSubmit={(e) => void addCurrency(e)}>
                <input value={code} onChange={(e) => setCode(e.target.value)} placeholder={tl("USD")} style={{ width: 80 }} required />
                <input value={name} onChange={(e) => setName(e.target.value)} placeholder={tl("US Dollar")} style={{ flex: 1 }} required />
                <input value={symbol} onChange={(e) => setSymbol(e.target.value)} placeholder="$" style={{ width: 60 }} required />
                <Button type="submit" variant="primary" busy={act.busy}>{tl("Add currency")}</Button>
              </form>
            )}
          </div>
        </div>

        <div className="card">
          <div className="card-head"><h2>{tl("Dated exchange rates")}</h2></div>
          <div className="card-body stack">
            {canManage && (
              <form className="row wrap gap-sm" onSubmit={(e) => void addRate(e)}>
                <select value={rCode} onChange={(e) => setRCode(e.target.value)} style={{ width: 90 }}>
                  {(currencies ?? []).map((x) => <option key={x.id} value={x.code}>{x.code}</option>)}
                </select>
                <input type="date" value={rDate} onChange={(e) => setRDate(e.target.value)} required />
                <input type="number" step="0.000001" value={rVal} onChange={(e) => setRVal(e.target.value)} placeholder={tl("Rate to INR")} style={{ width: 120 }} required />
                <Button type="submit" variant="secondary" busy={act.busy}>{tl("Save rate")}</Button>
              </form>
            )}
            <div className="table-wrap"><table className="table">
              <thead><tr><th>{tl("Currency")}</th><th>{tl("Effective date")}</th><th className="num">{tl("1 unit =")}{" "}{c.company.baseCurrency}</th></tr></thead>
              <tbody>
                {(rates ?? []).slice(0, 12).map((r) => (
                  <tr key={r.id}><td className="mono">{r.currencyCode}</td><td>{date(r.effectiveDate)}</td><td className="num mono">{r.rateToBase.toFixed(4)}</td></tr>
                ))}
              </tbody>
            </table></div>
          </div>
        </div>
      </div>

      {c.has("journal.post") && (
        <div className="card">
          <div className="card-head"><h2>{tl("Post realized Forex Gain / Loss")}</h2></div>
          <form className="card-body stack" onSubmit={(e) => void postFx(e)}>
            <div className="grid grid-4">
              <Field label="Branch"><select value={fxBranch} onChange={(e) => setFxBranch(e.target.value)}>{c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</select></Field>
              <Field label="Entry date"><input type="date" value={fxDate} onChange={(e) => setFxDate(e.target.value)} required /></Field>
              <Field label="Currency"><input value={fxCode} onChange={(e) => setFxCode(e.target.value)} required /></Field>
              <Field label="Foreign amount"><input type="number" step="0.01" value={fxAmt} onChange={(e) => setFxAmt(e.target.value)} required /></Field>
              <Field label="Original rate"><input type="number" step="0.0001" value={fxOrig} onChange={(e) => setFxOrig(e.target.value)} required /></Field>
              <Field label="Settlement rate"><input type="number" step="0.0001" value={fxSettle} onChange={(e) => setFxSettle(e.target.value)} required /></Field>
              <Field label="Counter account">
                <select value={fxAccount} onChange={(e) => setFxAccount(e.target.value)} required>
                  <option value="">{tl("Select bank/control ledger…")}</option>
                  {bankAccounts.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
                </select>
              </Field>
              <div style={{ alignSelf: "flex-end" }}><Button type="submit" variant="primary" busy={act.busy}>{tl("Post to 4310 Forex")}</Button></div>
            </div>
            {fxRes && <Alert tone="good">{rich(tl("Posted {kind}: {amount} in journal {journal}", { kind: tl(fxRes.kind), amount: money(fxRes.gainLossAmount) }), { journal: <Link href={`${c.path}/journals/${fxRes.journalId}`}>{fxRes.journalNumber}</Link> })}</Alert>}
          </form>
        </div>
      )}
    </div>
  );
}
