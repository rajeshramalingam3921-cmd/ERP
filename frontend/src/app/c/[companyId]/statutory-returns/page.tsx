"use client";
import { useEffect, useState } from "react";
import { api, download } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, monthLabel } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { type EcrReturn, type EsiReturn, type PayComponent, type PayrollRunListItem, type ReturnException, type StatutoryReturnSettings } from "@/lib/hrTypes";
import { Alert, Button, Field, Loading, PageHeader } from "@/components/ui";
import { useT, rich } from "@/lib/i18n";

function Exceptions({ items }: { items: ReturnException[] }) {
  const tl = useT();
  if (items.length === 0) return null;
  return (
    <Alert kind="warning">
      {rich(tl("{count} — fix the employee record and download again:"), { count: <strong>{tl("{count} employee(s) left out of the file", { count: items.length })}</strong> })}
      <ul>{items.map((x) => <li key={`${x.employeeCode}-${x.code}`}>{x.employeeCode} {x.employeeName}: {tl(x.message)}</li>)}</ul>
    </Alert>
  );
}

function SettingsCard({ components, onSaved }: { components: PayComponent[]; onSaved: () => void }) {
  const tl = useT();
  const c = useCompany();
  const { data, error } = useApi<StatutoryReturnSettings>(`${c.base}/statutory-return-settings`);
  const [s, setS] = useState<StatutoryReturnSettings | null>(null);
  const [ceiling, setCeiling] = useState("");
  const act = useAction();
  useEffect(() => { if (data) { setS(data); setCeiling(data.pensionWageCeiling?.toString() ?? ""); } }, [data]);
  if (!s) return error ? <Alert>{error}</Alert> : <Loading />;
  const canEdit = c.has("payroll.manage");
  const of = (kind: PayComponent["kind"]) => components.filter((x) => x.kind === kind && x.isActive);
  const one = (label: string, key: "epfEmployeeComponentId" | "epsComponentId" | "epfEmployerComponentId" | "esiEmployeeComponentId" | "esiEmployerComponentId", kind: PayComponent["kind"]) => (
    <Field label={label}><select aria-label={label} disabled={!canEdit} value={s[key] ?? ""} onChange={(e) => setS({ ...s, [key]: e.target.value || null })}>
      <option value="">{tl("Not used")}</option>{of(kind).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
  );
  const many = (label: string, key: "epfWageComponentIds" | "esiWageComponentIds", hint: string) => (
    <Field label={label} hint={hint}><div>{of("Earning").map((x) => (
      <label key={x.id} className="check"><input type="checkbox" disabled={!canEdit} aria-label={`${label}: ${x.code}`} checked={s[key].includes(x.id)}
        onChange={(e) => setS({ ...s, [key]: e.target.checked ? [...s[key], x.id] : s[key].filter((y) => y !== x.id) })} /> {x.code} · {x.name}</label>))}</div></Field>
  );
  const save = () => void act.run(async () => {
    const cap = ceiling.trim() ? Number(ceiling) : null;
    if (cap !== null && !(cap > 0)) throw new Error(tl("The pension wage ceiling must be a positive amount."));
    setS(await api<StatutoryReturnSettings>(`${c.base}/statutory-return-settings`, { method: "PUT", body: { ...s, pensionWageCeiling: cap } }));
    onSaved();
  }, tl("Mapping saved."));
  return (
    <div className="card"><div className="card-body">
      <h3>{tl("Component mapping")}</h3>
      <p className="muted small">{tl("The files use your own pay components — no statutory rate is built in. Map them once; amounts come from each approved payslip.")}</p>
      <div className="form-grid">
        {many(tl("PF wages"), "epfWageComponentIds", tl("Earnings that make up PF wages"))}
        {one(tl("Employee PF"), "epfEmployeeComponentId", "Deduction")}
        {one(tl("Pension (EPS)"), "epsComponentId", "EmployerContribution")}
        {one(tl("Employer PF (EPF − EPS)"), "epfEmployerComponentId", "EmployerContribution")}
        <Field label="Pension / EDLI wage ceiling" hint="As notified; blank = no ceiling"><input inputMode="decimal" disabled={!canEdit} value={ceiling} onChange={(e) => setCeiling(e.target.value)} /></Field>
        {many(tl("ESI wages"), "esiWageComponentIds", tl("None ticked = the payslip's gross"))}
        {one(tl("Employee ESI"), "esiEmployeeComponentId", "Deduction")}
        {one(tl("Employer ESI"), "esiEmployerComponentId", "EmployerContribution")}
      </div>
      <Alert kind="success">{act.notice}</Alert><Alert>{act.error}</Alert>
      {canEdit && <Button variant="primary" busy={act.busy} onClick={save}>{tl("Save mapping")}</Button>}
    </div></div>
  );
}

export default function StatutoryReturnsPage() {
  const tl = useT();
  const c = useCompany();
  const { data: runs } = useApi<PayrollRunListItem[]>(`${c.base}/payroll-runs`);
  const { data: components } = useApi<PayComponent[]>(`${c.base}/pay-components`);
  const approved = (runs ?? []).filter((r) => r.status === "Approved");
  const [runId, setRunId] = useState("");
  const [version, setVersion] = useState(0);
  useEffect(() => { if (!runId && approved.length) setRunId(approved[0].id); }, [approved, runId]);
  const personal = c.has("hr.personal");
  const ecr = useApi<EcrReturn>(personal && runId ? `${c.base}/payroll-runs/${runId}/pf-ecr?v=${version}` : null, { written: true });
  const esi = useApi<EsiReturn>(personal && runId ? `${c.base}/payroll-runs/${runId}/esi-return?v=${version}` : null, { written: true });
  const dl = useAction();

  return (
    <>
      <PageHeader title="PF / ESI returns" subtitle="Monthly provident-fund ECR and ESI contribution files from an approved payroll" />
      {components && <SettingsCard components={components} onSaved={() => setVersion((v) => v + 1)} />}
      {!personal ? <Alert kind="info">{tl("The return files carry UAN and ESI numbers; they need the “personal details” (hr.personal) permission as well as payroll.")}</Alert> : (
        <>
          <div className="card"><div className="card-body">
            <Field label="Payroll month"><select aria-label={tl("Payroll month")} value={runId} onChange={(e) => setRunId(e.target.value)}>
              {approved.length === 0 && <option value="">{tl("No approved payroll yet")}</option>}
              {approved.map((r) => <option key={r.id} value={r.id}>{monthLabel(r.month)}</option>)}</select></Field>
            <p className="muted small">{tl("Check the preview, then upload the file on the respective portal yourself; nothing is sent from here. Each download is recorded in the audit log.")}</p>
          </div></div>
          <Alert>{dl.error}</Alert>
          {runId && (
            <div className="grid grid-2">
              <div className="card"><div className="card-body">
                <h3>{tl("PF — ECR")}</h3>
                {ecr.error ? <Alert>{ecr.error}</Alert> : !ecr.data ? <Loading /> : (
                  <>
                    <Exceptions items={ecr.data.exceptions} />
                    <div className="table-wrap"><table data-testid="ecr-rows">
                      <thead><tr><th>{tl("UAN")}</th><th>{tl("Name")}</th><th className="num">{tl("EPF wages")}</th><th className="num">{tl("EPS wages")}</th><th className="num">{tl("EE PF")}</th><th className="num">{tl("EPS")}</th><th className="num">{tl("ER PF")}</th><th className="num">{tl("NCP")}</th></tr></thead>
                      <tbody>{ecr.data.rows.length === 0 ? <tr><td colSpan={8} className="muted">{tl("No PF members this month.")}</td></tr> : ecr.data.rows.map((r) => (
                        <tr key={r.employeeId}><td className="mono">{r.uan}</td><td>{r.name}</td><td className="num">{money(r.epfWages)}</td><td className="num">{money(r.epsWages)}</td>
                          <td className="num">{money(r.epfContribution)}</td><td className="num">{money(r.epsContribution)}</td><td className="num">{money(r.epfEpsDifference)}</td><td className="num">{r.ncpDays}</td></tr>))}</tbody>
                    </table></div>
                    <Button disabled={ecr.data.rows.length === 0} busy={dl.busy} onClick={() => void dl.run(() => download(`${c.base}/payroll-runs/${runId}/pf-ecr?format=txt`, ecr.data!.fileName))}>{tl("Download ECR (.txt)")}</Button>
                  </>
                )}
              </div></div>
              <div className="card"><div className="card-body">
                <h3>{tl("ESI contribution")}</h3>
                {esi.error ? <Alert>{esi.error}</Alert> : !esi.data ? <Loading /> : (
                  <>
                    <Exceptions items={esi.data.exceptions} />
                    <div className="table-wrap"><table data-testid="esi-rows">
                      <thead><tr><th>{tl("IP number")}</th><th>{tl("Name")}</th><th className="num">{tl("Days")}</th><th className="num">{tl("Wages")}</th><th className="num">{tl("EE")}</th><th className="num">{tl("ER")}</th></tr></thead>
                      <tbody>{esi.data.rows.length === 0 ? <tr><td colSpan={6} className="muted">{tl("No ESI-covered employees this month.")}</td></tr> : esi.data.rows.map((r) => (
                        <tr key={r.employeeId}><td className="mono">{r.ipNumber}</td><td>{r.name}</td><td className="num">{r.days}</td><td className="num">{money(r.wages)}</td>
                          <td className="num">{money(r.employeeContribution)}</td><td className="num">{money(r.employerContribution)}</td></tr>))}</tbody>
                    </table></div>
                    <Button disabled={esi.data.rows.length === 0} busy={dl.busy} onClick={() => void dl.run(() => download(`${c.base}/payroll-runs/${runId}/esi-return?format=csv`, esi.data!.fileName))}>{tl("Download ESI file (.csv)")}</Button>
                  </>
                )}
              </div></div>
            </div>
          )}
        </>
      )}
    </>
  );
}
