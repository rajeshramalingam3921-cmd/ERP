"use client";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Switch = { code: string; name: string; enabled: boolean };

export default function ModuleSwitchesPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, setData } = useApi<Switch[]>(`${c.base}/modules`);
  const [draft, setDraft] = useState<Record<string, boolean>>({});
  const act = useAction();
  const can = c.has("company.manage");
  useEffect(() => { if (data) setDraft(Object.fromEntries(data.map((m) => [m.code, m.enabled]))); }, [data]);
  const changed = data?.some((m) => draft[m.code] !== m.enabled) ?? false;
  const save = () => act.run(async () => {
    const disabled = Object.entries(draft).filter(([, on]) => !on).map(([code]) => code);
    setData(await api<Switch[]>(`${c.base}/modules`, { method: "PUT", body: { disabled } }));
    await c.reloadMasters();
  }, tl("Module switches saved."));
  return (
    <>
      <PageHeader title="Module switches" subtitle="Switch off optional modules this company does not use. Accounting, purchasing, sales, inventory, tax, HR and administration are always on."
        actions={can && <Button variant="primary" disabled={!changed} busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button>} />
      <Alert>{error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <Alert kind="info">{tl("A switched-off module disappears from the menu and its pages and API are refused for everyone, including administrators. Its data is kept; switching it back on shows it again.")}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Module")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>{(data ?? []).map((m) => (
            <tr key={m.code}><td><strong>{tl(m.name)}</strong> <span className="small muted mono">{m.code}</span></td>
              <td>{draft[m.code] ? <Badge tone="good">{tl("On")}</Badge> : <Badge>{tl("Off")}</Badge>}{draft[m.code] !== m.enabled && <span className="small muted">{" "}{tl("(unsaved)")}</span>}</td>
              <td><label className="row gap-sm"><input type="checkbox" aria-label={tl("{name} on", { name: tl(m.name) })} disabled={!can} checked={!!draft[m.code]}
                onChange={(e) => setDraft({ ...draft, [m.code]: e.target.checked })} />{" "}{tl("On")}</label></td></tr>
          ))}</tbody>
        </table></div>}
      </div>
    </>
  );
}
