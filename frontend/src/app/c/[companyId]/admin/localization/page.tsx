"use client";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, setDisplaySettings, todayIso, type DateDisplayFormat, type DisplaySettings, type NumberGrouping } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { useI18n, useT } from "@/lib/i18n";
import { languageOf } from "@/lib/language";
import { Alert, Button, Field, Loading, PageHeader } from "@/components/ui";

type Localization = DisplaySettings & { language: string; customised: boolean; timeZones: string[]; languages: string[] };
type Form = DisplaySettings & { language: string };
const DATE_LABEL: Record<DateDisplayFormat, string> = {
  DayMonthNameYear: "21 Dec 2026", DayMonthYearSlash: "21/12/2026 (day/month/year)", MonthDayYearSlash: "12/21/2026 (month/day/year)", IsoDate: "2026-12-21 (ISO)",
};
const GROUP_LABEL: Record<NumberGrouping, string> = { Indian: "Indian — 12,34,567.89", International: "International — 1,234,567.89" };

export default function LocalizationPage() {
  const tl = useT();
  const c = useCompany();
  const url = `${c.base}/admin/localization`;
  const { data, error, loading, setData } = useApi<Localization>(url);
  const act = useAction();
  const [form, setForm] = useState<Form | null>(null);
  const { setCompanyLanguage, t } = useI18n();
  useEffect(() => { if (data) setForm({ timeZone: data.timeZone, dateFormat: data.dateFormat, numberGrouping: data.numberGrouping, language: data.language }); }, [data]);
  const canManage = c.has("company.manage");

  const save = async () => {
    if (!form) return;
    const saved = await act.run(() => api<Localization>(url, { method: "PUT", body: form }), tl("Saved. Pages now show dates, times and amounts this way."));
    if (saved) { setData(saved); setDisplaySettings(saved); setCompanyLanguage(saved.language); }
  };

  return (
    <>
      <PageHeader title="Localization" subtitle="How dates, times and amounts are shown to everyone in this company." />
      <Alert kind="info">
        {t("Whatever is chosen here, the dates, amounts and tax already in the books stay as they are.")}{" "}
        {t("All pages of the app, the public home page, server messages, notifications and e-mails are translated. Files the server makes (PDF, Excel) and the mobile app are in English. Translations are machine-assisted; have a native speaker review them.")}
      </Alert>
      <Alert>{error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {loading && !data ? <Loading /> : data && form && (
        <div className="card"><div className="card-body">
          <div className="form-grid">
            <Field label="Time zone" hint="Decides which day is today in this company, and the times shown, such as when a document was approved.">
              <select value={form.timeZone} disabled={!canManage} onChange={(e) => setForm({ ...form, timeZone: e.target.value })}>
                {data.timeZones.map((z) => <option key={z} value={z}>{z}</option>)}
              </select>
            </Field>
            <Field label="Date format">
              <select value={form.dateFormat} disabled={!canManage} onChange={(e) => setForm({ ...form, dateFormat: e.target.value as DateDisplayFormat })}>
                {Object.entries(DATE_LABEL).map(([k, v]) => <option key={k} value={k}>{tl(v)}</option>)}
              </select>
            </Field>
            <Field label="Number grouping">
              <select value={form.numberGrouping} disabled={!canManage} onChange={(e) => setForm({ ...form, numberGrouping: e.target.value as NumberGrouping })}>
                {Object.entries(GROUP_LABEL).map(([k, v]) => <option key={k} value={k}>{tl(v)}</option>)}
              </select>
            </Field>
            <Field label="Default language" hint="Each user can choose their own language from the top bar on their device. Notification and payslip e-mails are sent in the default language.">
              <select value={form.language} disabled={!canManage} onChange={(e) => setForm({ ...form, language: e.target.value })}>
                {data.languages.map((code) => { const l = languageOf(code); return <option key={code} value={code}>{l.native}{code !== "en" ? ` — ${l.english}` : ""}</option>; })}
              </select>
            </Field>
          </div>
          <p className="small muted">{tl("Now shown as: {value}", { value: date(todayIso()) })}{" "}· {dateTime(new Date().toISOString())}{" "}· ₹{money(1234567.89)}</p>
          {canManage && <Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button>}
        </div></div>
      )}
    </>
  );
}
