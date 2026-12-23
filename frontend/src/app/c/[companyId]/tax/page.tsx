"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseAmount, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { GstRateSlab, TaxSettings, TdsRate, TdsSection, TdsThresholdMode } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";
import { parsePercent, THRESHOLD_MODE_LABEL } from "@/components/tax";
import { useT } from "@/lib/i18n";

type Tab = "settings" | "gst" | "tds";

/**
 * Company tax configuration. Nothing statutory is pre-loaded: rates, thresholds and sections are entered by the company
 * with effective dates, so they can be kept current as the law changes. Each change is audited by the server.
 */
export default function TaxSetupPage() {
  const [tab, setTab] = useState<Tab>("settings");
  return (
    <>
      <PageHeader title="Tax setup" subtitle="GST and TDS rules for this company, maintained with effective dates. Verify them against current law before relying on them." />
      <Tabs value={tab} onChange={setTab} tabs={[{ id: "settings", label: "GST settings" }, { id: "gst", label: "GST rate slabs" }, { id: "tds", label: "TDS sections" }]} />
      {tab === "settings" && <SettingsTab />}
      {tab === "gst" && <GstRatesTab />}
      {tab === "tds" && <TdsTab />}
    </>
  );
}

function SettingsTab() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, setData } = useApi<TaxSettings>(`${c.base}/tax-settings`);
  const [f, setF] = useState<Record<string, string | boolean> | null>(null);
  const act = useAction();
  const [saved, setSaved] = useState(false);
  const can = c.has("tax.manage");
  if (loading && !data) return <Loading />;
  if (!data) return <Alert>{error}</Alert>;
  const v = f ?? {
    enforceGstRates: data.enforceGstRates, minHsnDigits: String(data.minHsnDigits), b2clThreshold: data.b2clThreshold === null ? "" : String(data.b2clThreshold),
    lutNumber: data.lutNumber ?? "", lutValidFrom: data.lutValidFrom ?? "", lutValidTo: data.lutValidTo ?? "", tdsRoundToRupee: data.tdsRoundToRupee,
  };
  const set = (p: Record<string, string | boolean>) => { setSaved(false); setF({ ...v, ...p }); };
  const save = () => {
    const b2cl = (v.b2clThreshold as string).trim() === "" ? null : parseAmount(v.b2clThreshold as string);
    if ((v.b2clThreshold as string).trim() !== "" && b2cl === null) return act.setError(tl("B2C-large threshold must be an amount with at most 2 decimals."));
    void act.run(async () => {
      const r = await api<TaxSettings>(`${c.base}/tax-settings`, { method: "PUT", body: {
        enforceGstRates: v.enforceGstRates, minHsnDigits: Number(v.minHsnDigits), b2clThreshold: b2cl, lutNumber: (v.lutNumber as string).trim() || null,
        lutValidFrom: v.lutValidFrom || null, lutValidTo: v.lutValidTo || null, tdsRoundToRupee: v.tdsRoundToRupee,
      } });
      setData(r); setF(null); setSaved(true);
    });
  };
  return (
    <div className="card"><div className="card-body stack">
      <Alert>{act.error}</Alert>
      <Alert kind="success">{saved && tl("Tax settings saved.")}</Alert>
      <fieldset disabled={!can} style={{ border: 0, padding: 0, margin: 0 }}>
        <div className="form-grid">
          <label className="check field wide"><input type="checkbox" checked={v.enforceGstRates as boolean} onChange={(e) => set({ enforceGstRates: e.target.checked })} />{" "}{tl("Only allow GST rates from the rate slabs valid on the document date")}</label>
          <Field label="Minimum HSN/SAC digits on tax invoices" hint="Set according to your turnover band; 0 leaves HSN optional.">
            <select aria-label={tl("Minimum HSN digits")} value={v.minHsnDigits as string} onChange={(e) => set({ minHsnDigits: e.target.value })}>
              <option value="0">{tl("Optional")}</option><option value="4">{tl("4 digits")}</option><option value="6">{tl("6 digits")}</option><option value="8">{tl("8 digits")}</option>
            </select>
          </Field>
          <Field label="B2C-large invoice threshold" hint="Inter-state sales to unregistered buyers above this value are reported as B2CL. Blank: not set (the report warns).">
            <input aria-label={tl("B2CL threshold")} inputMode="decimal" value={v.b2clThreshold as string} onChange={(e) => set({ b2clThreshold: e.target.value })} />
          </Field>
          <Field label="Letter of undertaking (LUT) number" hint="Needed to supply SEZ / export without paying IGST."><input value={v.lutNumber as string} maxLength={50} onChange={(e) => set({ lutNumber: e.target.value })} /></Field>
          <Field label="LUT valid from"><input type="date" value={v.lutValidFrom as string} onChange={(e) => set({ lutValidFrom: e.target.value })} /></Field>
          <Field label="LUT valid to"><input type="date" value={v.lutValidTo as string} onChange={(e) => set({ lutValidTo: e.target.value })} /></Field>
          <label className="check field wide"><input type="checkbox" checked={v.tdsRoundToRupee as boolean} onChange={(e) => set({ tdsRoundToRupee: e.target.checked })} />{" "}{tl("Round TDS deducted to whole rupees")}</label>
        </div>
      </fieldset>
      {can && <div><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save tax settings")}</Button></div>}
    </div></div>
  );
}

type SlabEdit = { id: string | null; rate: string; description: string; effectiveFrom: string; effectiveTo: string };

function GstRatesTab() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<GstRateSlab[]>(`${c.base}/gst-rates`);
  const [edit, setEdit] = useState<SlabEdit | null>(null);
  const act = useAction();
  const can = c.has("tax.manage");
  const today = todayIso();
  const save = () => {
    if (!edit) return;
    const rate = parsePercent(edit.rate);
    if (rate === null) return act.setError(tl("Rate must be 0–100 with at most 3 decimals."));
    if (!edit.effectiveFrom) return act.setError(tl("Effective-from date is required."));
    void act.run(async () => {
      const body = { rate, description: edit.description.trim() || null, effectiveFrom: edit.effectiveFrom, effectiveTo: edit.effectiveTo || null };
      await api(edit.id ? `${c.base}/gst-rates/${edit.id}` : `${c.base}/gst-rates`, { method: edit.id ? "PUT" : "POST", body });
      setEdit(null); await reload();
    });
  };
  return (
    <div className="card">
      <div className="card-head"><h2>{tl("GST rate slabs")}</h2>{can && <Button variant="primary" onClick={() => { act.setError(null); setEdit({ id: null, rate: "", description: "", effectiveFrom: today, effectiveTo: "" }); }}>{tl("Add rate")}</Button>}</div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : !data?.length ? <Empty title="No rate slabs yet.">{tl("Add the rates that apply to your supplies. Enforcement stays off until you turn it on in GST settings.")}</Empty> : (
        <div className="table-wrap"><table>
          <thead><tr><th className="num">{tl("Rate")}</th><th>{tl("Description")}</th><th>{tl("From")}</th><th>{tl("To")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>{data.map((r) => {
            const current = r.effectiveFrom <= today && (!r.effectiveTo || r.effectiveTo >= today);
            return (
              <tr key={r.id}><td className="num">{r.rate}%</td><td>{r.description}</td><td>{date(r.effectiveFrom)}</td><td>{r.effectiveTo ? date(r.effectiveTo) : <span className="muted">{tl("Open")}</span>}</td>
                <td>{current ? <Badge tone="good">{tl("Current")}</Badge> : r.effectiveFrom > today ? <Badge tone="info">{tl("Future")}</Badge> : <Badge>{tl("Ended")}</Badge>}</td>
                <td className="num">{can && <Button variant="ghost" onClick={() => { act.setError(null); setEdit({ id: r.id, rate: String(r.rate), description: r.description ?? "", effectiveFrom: r.effectiveFrom, effectiveTo: r.effectiveTo ?? "" }); }}>{tl("Edit")}</Button>}</td></tr>
            );
          })}</tbody>
        </table></div>
      )}
      <p className="muted small card-body">{tl("A rate that documents have used can only be ended (give it an end date), not changed; add a new slab for the new rate.")}</p>
      <Modal title={edit?.id ? tl("Edit GST rate") : tl("Add GST rate")} open={!!edit} onClose={() => setEdit(null)}
        footer={<><Button onClick={() => setEdit(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save")}</Button></>}>
        {edit && <><Alert>{act.error}</Alert><div className="form-grid">
          <Field label="Rate (%)"><input inputMode="decimal" value={edit.rate} onChange={(e) => setEdit({ ...edit, rate: e.target.value })} /></Field>
          <Field label="Description"><input value={edit.description} maxLength={200} onChange={(e) => setEdit({ ...edit, description: e.target.value })} /></Field>
          <Field label="Effective from"><input type="date" value={edit.effectiveFrom} onChange={(e) => setEdit({ ...edit, effectiveFrom: e.target.value })} /></Field>
          <Field label="Effective to" hint="Blank: until further notice."><input type="date" value={edit.effectiveTo} min={edit.effectiveFrom} onChange={(e) => setEdit({ ...edit, effectiveTo: e.target.value })} /></Field>
        </div></>}
      </Modal>
    </div>
  );
}

type RateEdit = { key: number; effectiveFrom: string; effectiveTo: string; rateIndividual: string; rateOther: string; rateNoPan: string; singleThreshold: string; aggregateThreshold: string };
type SectionEdit = { id: string | null; code: string; name: string; thresholdMode: TdsThresholdMode; payableAccountId: string; isActive: boolean; rates: RateEdit[] };
let rk = 0;
const blankRate = (): RateEdit => ({ key: ++rk, effectiveFrom: todayIso(), effectiveTo: "", rateIndividual: "", rateOther: "", rateNoPan: "", singleThreshold: "", aggregateThreshold: "" });
const str = (n: number | null) => (n === null ? "" : String(n));

function TdsTab() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<TdsSection[]>(`${c.base}/tds-sections`);
  const [edit, setEdit] = useState<SectionEdit | null>(null);
  const act = useAction();
  const can = c.has("tax.manage");
  const payables = c.accounts.filter((a) => a.subtype === "TdsPayable" && !a.isGroup && a.isActive);
  const acct = (id: string | null) => c.accounts.find((a) => a.id === id);
  const today = todayIso();

  const open = (s: TdsSection | null) => {
    act.setError(null);
    setEdit(s ? {
      id: s.id, code: s.code, name: s.name, thresholdMode: s.thresholdMode, payableAccountId: s.payableAccountId ?? "", isActive: s.isActive,
      rates: s.rates.map((r) => ({ key: ++rk, effectiveFrom: r.effectiveFrom, effectiveTo: r.effectiveTo ?? "", rateIndividual: String(r.rateIndividual), rateOther: String(r.rateOther),
        rateNoPan: String(r.rateNoPan), singleThreshold: str(r.singleThreshold), aggregateThreshold: str(r.aggregateThreshold) })),
    } : { id: null, code: "", name: "", thresholdMode: "FullAmountOnceExceeded", payableAccountId: "", isActive: true, rates: [blankRate()] });
  };
  const updRate = (key: number, p: Partial<RateEdit>) => edit && setEdit({ ...edit, rates: edit.rates.map((r) => (r.key === key ? { ...r, ...p } : r)) });

  const save = () => {
    if (!edit) return;
    if (!edit.code.trim() || !edit.name.trim()) return act.setError(tl("Section code and name are required."));
    if (!edit.rates.length) return act.setError(tl("Add at least one rate period."));
    const rates: Omit<TdsRate, "id">[] = [];
    for (const [i, r] of edit.rates.entries()) {
      const ind = parsePercent(r.rateIndividual), oth = parsePercent(r.rateOther), nopan = parsePercent(r.rateNoPan);
      if (ind === null || oth === null || nopan === null) return act.setError(tl("Rate period {n}: rates must be 0–100 with at most 3 decimals.", { n: i + 1 }));
      const single = r.singleThreshold.trim() === "" ? null : parseAmount(r.singleThreshold);
      const agg = r.aggregateThreshold.trim() === "" ? null : parseAmount(r.aggregateThreshold);
      if ((r.singleThreshold.trim() && single === null) || (r.aggregateThreshold.trim() && agg === null)) return act.setError(tl("Rate period {n}: thresholds must be amounts with at most 2 decimals.", { n: i + 1 }));
      if (!r.effectiveFrom) return act.setError(tl("Rate period {n}: effective-from date is required.", { n: i + 1 }));
      rates.push({ effectiveFrom: r.effectiveFrom, effectiveTo: r.effectiveTo || null, rateIndividual: ind, rateOther: oth, rateNoPan: nopan, singleThreshold: single, aggregateThreshold: agg });
    }
    void act.run(async () => {
      const body = { code: edit.code.trim(), name: edit.name.trim(), thresholdMode: edit.thresholdMode, payableAccountId: edit.payableAccountId || null, isActive: edit.isActive, rates };
      await api(edit.id ? `${c.base}/tds-sections/${edit.id}` : `${c.base}/tds-sections`, { method: edit.id ? "PUT" : "POST", body });
      setEdit(null); await reload();
    });
  };

  return (
    <div className="card">
      <div className="card-head"><h2>{tl("TDS sections")}</h2>{can && <Button variant="primary" onClick={() => open(null)}>{tl("Add section")}</Button>}</div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : !data?.length ? <Empty title="No TDS sections yet.">{tl("Add each section you deduct under, with its rates and thresholds for the period they apply.")}</Empty> : (
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Section")}</th><th>{tl("Name")}</th><th className="num">{tl("Current rate (ind. / other / no PAN)")}</th><th className="num">{tl("Thresholds (single / year)")}</th><th>{tl("Payable ledger")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>{data.map((s) => {
            const cur = s.rates.find((r) => r.effectiveFrom <= today && (!r.effectiveTo || r.effectiveTo >= today));
            const a = acct(s.payableAccountId);
            return (
              <tr key={s.id}><td className="mono">{s.code}</td><td>{s.name}</td>
                <td className="num">{cur ? `${cur.rateIndividual}% / ${cur.rateOther}% / ${cur.rateNoPan}%` : <span className="muted">{tl("No rate for today")}</span>}</td>
                <td className="num">{cur ? `${cur.singleThreshold === null ? "—" : money(cur.singleThreshold)} / ${cur.aggregateThreshold === null ? "—" : money(cur.aggregateThreshold)}` : ""}</td>
                <td>{a ? `${a.code} · ${a.name}` : <span className="muted">{tl("Default")}</span>}</td>
                <td>{s.isActive ? <Badge tone="good">{tl("Active")}</Badge> : <Badge>{tl("Inactive")}</Badge>}</td>
                <td className="num">{can && <Button variant="ghost" onClick={() => open(s)}>{tl("Edit")}</Button>}</td></tr>
            );
          })}</tbody>
        </table></div>
      )}
      <Modal title={edit?.id ? tl("Edit TDS section") : tl("Add TDS section")} open={!!edit} onClose={() => setEdit(null)} size="lg"
        footer={<><Button onClick={() => setEdit(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save")}</Button></>}>
        {edit && <><Alert>{act.error}</Alert>
          <div className="form-grid">
            <Field label="Section code"><input value={edit.code} maxLength={20} onChange={(e) => setEdit({ ...edit, code: e.target.value.toUpperCase() })} /></Field>
            <Field label="Name"><input value={edit.name} maxLength={200} onChange={(e) => setEdit({ ...edit, name: e.target.value })} /></Field>
            <Field label="Threshold rule">
              <select aria-label={tl("Threshold rule")} value={edit.thresholdMode} onChange={(e) => setEdit({ ...edit, thresholdMode: e.target.value as TdsThresholdMode })}>
                {Object.entries(THRESHOLD_MODE_LABEL).map(([k, v]) => <option key={k} value={k}>{tl(v)}</option>)}
              </select>
            </Field>
            <Field label="TDS payable ledger">
              <select aria-label={tl("TDS payable ledger")} value={edit.payableAccountId} onChange={(e) => setEdit({ ...edit, payableAccountId: e.target.value })}>
                <option value="">{tl("Default TDS payable")}</option>
                {payables.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
              </select>
            </Field>
            <label className="check"><input type="checkbox" checked={edit.isActive} onChange={(e) => setEdit({ ...edit, isActive: e.target.checked })} />{" "}{tl("Active")}</label>
          </div>
          <h3>{tl("Rates by period")}</h3>
          <div className="table-wrap"><table className="lines-table">
            <thead><tr><th>{tl("From")}</th><th>{tl("To")}</th><th className="num">{tl("Individual / HUF %")}</th><th className="num">{tl("Other %")}</th><th className="num">{tl("No PAN %")}</th><th className="num">{tl("Single bill threshold")}</th><th className="num">{tl("Yearly threshold")}</th><th /></tr></thead>
            <tbody>{edit.rates.map((r, i) => (
              <tr key={r.key}>
                <td><input type="date" aria-label={tl("Period {n} from", { n: i + 1 })} value={r.effectiveFrom} onChange={(e) => updRate(r.key, { effectiveFrom: e.target.value })} /></td>
                <td><input type="date" aria-label={tl("Period {n} to", { n: i + 1 })} value={r.effectiveTo} onChange={(e) => updRate(r.key, { effectiveTo: e.target.value })} /></td>
                <td className="amount"><input aria-label={tl("Period {n} individual rate", { n: i + 1 })} inputMode="decimal" value={r.rateIndividual} onChange={(e) => updRate(r.key, { rateIndividual: e.target.value })} /></td>
                <td className="amount"><input aria-label={tl("Period {n} other rate", { n: i + 1 })} inputMode="decimal" value={r.rateOther} onChange={(e) => updRate(r.key, { rateOther: e.target.value })} /></td>
                <td className="amount"><input aria-label={tl("Period {n} no-PAN rate", { n: i + 1 })} inputMode="decimal" value={r.rateNoPan} onChange={(e) => updRate(r.key, { rateNoPan: e.target.value })} /></td>
                <td className="amount"><input aria-label={tl("Period {n} single threshold", { n: i + 1 })} inputMode="decimal" value={r.singleThreshold} placeholder={tl("None")} onChange={(e) => updRate(r.key, { singleThreshold: e.target.value })} /></td>
                <td className="amount"><input aria-label={tl("Period {n} yearly threshold", { n: i + 1 })} inputMode="decimal" value={r.aggregateThreshold} placeholder={tl("None")} onChange={(e) => updRate(r.key, { aggregateThreshold: e.target.value })} /></td>
                <td><button className="icon-btn" aria-label={tl("Remove period {n}", { n: i + 1 })} disabled={edit.rates.length <= 1} onClick={() => setEdit({ ...edit, rates: edit.rates.filter((x) => x.key !== r.key) })}>✕</button></td>
              </tr>
            ))}</tbody>
          </table></div>
          <div style={{ padding: "8px 0" }}><Button variant="ghost" onClick={() => setEdit({ ...edit, rates: [...edit.rates, blankRate()] })}>{tl("+ Add rate period")}</Button></div>
          <p className="muted small">{tl("With no thresholds, TDS is deducted on every bill. The yearly threshold counts this supplier's posted bills under the same section in the financial year.")}</p>
        </>}
      </Modal>
    </div>
  );
}
