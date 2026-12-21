"use client";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, setDisplaySettings, type DateDisplayFormat, type DisplaySettings, type NumberGrouping } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Button, Field, Loading, PageHeader } from "@/components/ui";

type Localization = DisplaySettings & { customised: boolean; timeZones: string[]; languages: string[] };
const DATE_LABEL: Record<DateDisplayFormat, string> = {
  DayMonthNameYear: "21 Dec 2026", DayMonthYearSlash: "21/12/2026 (day/month/year)", MonthDayYearSlash: "12/21/2026 (month/day/year)", IsoDate: "2026-12-21 (ISO)",
};
const GROUP_LABEL: Record<NumberGrouping, string> = { Indian: "Indian — 12,34,567.89", International: "International — 1,234,567.89" };

export default function LocalizationPage() {
  const c = useCompany();
  const url = `${c.base}/admin/localization`;
  const { data, error, loading, setData } = useApi<Localization>(url);
  const act = useAction();
  const [form, setForm] = useState<DisplaySettings | null>(null);
  useEffect(() => { if (data) setForm({ timeZone: data.timeZone, dateFormat: data.dateFormat, numberGrouping: data.numberGrouping }); }, [data]);
  const canManage = c.has("company.manage");

  const save = async () => {
    if (!form) return;
    const saved = await act.run(() => api<Localization>(url, { method: "PUT", body: form }), "Saved. Pages now show dates, times and amounts this way.");
    if (saved) { setData(saved); setDisplaySettings(saved); }
  };

  return (
    <>
      <PageHeader title="Localization" subtitle="How dates, times and amounts are shown to everyone in this company." />
      <Alert kind="info">
        Display only: amounts, tax, posting dates and the books are stored and calculated the same way whatever is chosen here.
        The screens are in English; other languages are not available.
      </Alert>
      <Alert>{error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {loading && !data ? <Loading /> : data && form && (
        <div className="card"><div className="card-body">
          <div className="form-grid">
            <Field label="Time zone" hint="Used for times such as when a document was approved.">
              <select value={form.timeZone} disabled={!canManage} onChange={(e) => setForm({ ...form, timeZone: e.target.value })}>
                {data.timeZones.map((z) => <option key={z} value={z}>{z}</option>)}
              </select>
            </Field>
            <Field label="Date format">
              <select value={form.dateFormat} disabled={!canManage} onChange={(e) => setForm({ ...form, dateFormat: e.target.value as DateDisplayFormat })}>
                {Object.entries(DATE_LABEL).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
              </select>
            </Field>
            <Field label="Number grouping">
              <select value={form.numberGrouping} disabled={!canManage} onChange={(e) => setForm({ ...form, numberGrouping: e.target.value as NumberGrouping })}>
                {Object.entries(GROUP_LABEL).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
              </select>
            </Field>
            <Field label="Language"><input value={data.languages.join(", ")} disabled /></Field>
          </div>
          <p className="small muted">Now shown as: {date(new Date().toISOString().slice(0, 10))} · {dateTime(new Date().toISOString())} · ₹{money(1234567.89)}</p>
          {canManage && <Button variant="primary" busy={act.busy} onClick={() => void save()}>Save</Button>}
        </div></div>
      )}
    </>
  );
}
