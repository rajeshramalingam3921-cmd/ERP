"use client";
import { useMemo, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { STATUS_LABEL, date, fyRange, money, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { AssetCategory, AssetMovement, AssetRegister, MovementRow, TaxDepreciation } from "@/lib/hrTypes";
import { Alert, Empty, Field, Loading, PageHeader, Tabs } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

type Tab = "register" | "movement" | "tax";

export default function AssetReports() {
  const tl = useT();
  const c = useCompany();
  const [tab, setTab] = useState<Tab>("register");
  const fy = useMemo(() => fyRange(c.company.financialYearStartMonth), [c.company.financialYearStartMonth]);
  const { data: cats } = useApi<AssetCategory[]>(`${c.base}/asset-categories`);
  const [categoryId, setCategoryId] = useState("");
  const [asOf, setAsOf] = useState(todayIso() > fy.to ? fy.to : todayIso());
  const [from, setFrom] = useState(fy.from);
  const [to, setTo] = useState(fy.to);
  const [yearStart, setYearStart] = useState(fy.from);
  const tabs: { id: Tab; label: string }[] = [{ id: "register", label: "Asset register" }, { id: "movement", label: "Depreciation & movement" }];
  if (c.membership.allBranches) tabs.push({ id: "tax", label: "Tax depreciation" });
  const category = (
    <Field label="Category"><select value={categoryId} onChange={(e) => setCategoryId(e.target.value)}><option value="">{tl("All categories")}</option>
      {(cats ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
  );
  return (
    <>
      <PageHeader title="Asset reports" subtitle="Book values come from posted asset entries. Tax depreciation is calculated separately and posts nothing." />
      <Tabs tabs={tabs} value={tab} onChange={setTab} />
      {tab === "register" && <>
        <div className="filters"><Field label="As at"><input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>{category}
          <ExportButtons path={`${c.base}/reports/asset-register${qs({ asOf, categoryId })}`} name="asset-register" /></div>
        <Register path={`${c.base}/reports/asset-register${qs({ asOf, categoryId })}`} />
      </>}
      {tab === "movement" && <>
        <div className="filters">
          <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
          <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>{category}
          <ExportButtons path={`${c.base}/reports/asset-depreciation${qs({ from, to, categoryId })}`} name="asset-movement" />
        </div>
        <Movement path={`${c.base}/reports/asset-depreciation${qs({ from, to, categoryId })}`} />
      </>}
      {tab === "tax" && <>
        <div className="filters"><Field label="Tax year starting"><input type="date" value={yearStart} onChange={(e) => setYearStart(e.target.value)} /></Field>
          <ExportButtons path={`${c.base}/reports/tax-depreciation${qs({ yearStart })}`} name="tax-depreciation" /></div>
        <Tax path={`${c.base}/reports/tax-depreciation${qs({ yearStart })}`} />
      </>}
    </>
  );
}

function Register({ path }: { path: string }) {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading } = useApi<AssetRegister>(path);
  return (
    <div className="card">
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : !data || data.rows.length === 0 ? <Empty title="No capitalised assets at this date." /> : (
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Code")}</th><th>{tl("Asset")}</th><th>{tl("Category")}</th><th>{tl("Branch")}</th><th>{tl("Location / custodian")}</th><th>{tl("In use from")}</th><th className="num">{tl("Cost")}</th>
            <th className="num">{tl("Depreciation")}</th><th className="num">{tl("Impairment")}</th><th className="num">{tl("Net book value")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>{data.rows.map((r) => (
            <tr key={r.assetId}><td className="mono">{r.code}</td><td>{r.name}</td><td>{r.categoryCode}</td><td>{c.branches.find((b) => b.id === r.branchId)?.name}</td>
              <td>{r.location}{r.custodianName && <div className="muted small">{r.custodianName}</div>}</td><td>{date(r.capitalisationDate)}</td>
              <td className="num">{money(r.cost)}</td><td className="num">{money(r.accumulatedDepreciation)}</td><td className="num">{money(r.impairment)}</td>
              <td className="num">{money(r.netBookValue)}</td><td>{tl(STATUS_LABEL[r.status] ?? r.status)}</td></tr>
          ))}</tbody>
          <tfoot><tr><td colSpan={6}>{tl("Total")}</td><td className="num">{money(data.cost)}</td><td className="num">{money(data.accumulatedDepreciation)}</td>
            <td className="num">{money(data.impairment)}</td><td className="num"><strong>{money(data.netBookValue)}</strong></td><td /></tr></tfoot>
        </table></div>
      )}
    </div>
  );
}

function Movement({ path }: { path: string }) {
  const tl = useT();
  const { data, error, loading } = useApi<AssetMovement>(path);
  const row = (r: MovementRow, total = false) => (
    <tr key={r.assetId}>
      <td>{total ? <strong>{tl("Total")}</strong> : <>{r.code} · {r.name}<div className="muted small">{r.categoryCode}</div></>}</td>
      <td className="num">{money(r.openingCost)}</td><td className="num">{money(r.additions)}</td><td className="num">{money(r.disposalCost)}</td><td className="num">{money(r.closingCost)}</td>
      <td className="num">{money(r.openingAccumulated)}</td><td className="num">{money(r.broughtIn)}</td><td className="num">{money(r.depreciation)}</td><td className="num">{money(r.impairment)}</td>
      <td className="num">{money(r.disposalAccumulated)}</td><td className="num">{money(r.closingAccumulated)}</td><td className="num">{money(r.closingNbv)}</td>
    </tr>
  );
  return (
    <div className="card">
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : !data || data.rows.length === 0 ? <Empty title="No asset movement in this period." /> : (
        <div className="table-wrap"><table>
          <thead>
            <tr><th rowSpan={2}>{tl("Asset")}</th><th colSpan={4} className="num">{tl("Cost")}</th><th colSpan={6} className="num">{tl("Accumulated depreciation and impairment")}</th><th rowSpan={2} className="num">{tl("Closing book value")}</th></tr>
            <tr><th className="num">{tl("Opening")}</th><th className="num">{tl("Additions")}</th><th className="num">{tl("Disposals")}</th><th className="num">{tl("Closing")}</th>
              <th className="num">{tl("Opening")}</th><th className="num">{tl("Brought in")}</th><th className="num">{tl("Charge")}</th><th className="num">{tl("Impairment")}</th><th className="num">{tl("On disposals")}</th><th className="num">{tl("Closing")}</th></tr>
          </thead>
          <tbody>{data.rows.map((r) => row(r))}</tbody>
          <tfoot>{row(data.totals, true)}</tfoot>
        </table></div>
      )}
    </div>
  );
}

function Tax({ path }: { path: string }) {
  const tl = useT();
  const { data, error, loading } = useApi<TaxDepreciation>(path, { written: true });
  return (
    <>
      <Alert kind="info">{tl("Calculated from the rates, thresholds and opening values entered on each category. Have it checked before using it for a return.")}</Alert>
      <div className="card">
        <Alert>{error}</Alert>
        {loading && !data ? <Loading /> : !data || data.rows.length === 0 ? <Empty title="No categories with tax activity." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Block")}</th><th className="num">{tl("Rate")}</th><th className="num">{tl("Opening WDV")}</th><th className="num">{tl("Additions")}</th><th className="num">{tl("of which at half rate")}</th>
              <th className="num">{tl("Sale proceeds")}</th><th className="num">{tl("Base")}</th><th className="num">{tl("Depreciation")}</th><th className="num">{tl("Closing WDV")}</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={r.categoryId}><td>{r.code} · {r.name}{r.note && <div className="muted small">{r.note}</div>}</td><td className="num">{r.rate === null ? "—" : `${r.rate}%`}</td>
                <td className="num">{money(r.opening)}</td><td className="num">{money(r.additions)}</td><td className="num">{money(r.additionsHalfRate)}</td><td className="num">{money(r.deletions)}</td>
                <td className="num">{money(r.base)}</td><td className="num">{money(r.depreciation)}</td><td className="num">{money(r.closing)}</td></tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={7}>{tl("Total for {from} – {to}", { from: date(data.yearStart), to: date(data.yearEnd) })}</td><td className="num"><strong>{money(data.depreciation)}</strong></td><td /></tr></tfoot>
          </table></div>
        )}
      </div>
    </>
  );
}
