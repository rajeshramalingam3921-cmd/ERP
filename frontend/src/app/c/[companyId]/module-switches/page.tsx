"use client";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Loading, PageHeader } from "@/components/ui";

type Switch = { code: string; name: string; enabled: boolean };

export default function ModuleSwitchesPage() {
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
  }, "Module switches saved.");
  return (
    <>
      <PageHeader title="Module switches" subtitle="Switch off optional modules this company does not use. Accounting, purchasing, sales, inventory, tax, HR and administration are always on."
        actions={can && <Button variant="primary" disabled={!changed} busy={act.busy} onClick={() => void save()}>Save</Button>} />
      <Alert>{error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <Alert kind="info">A switched-off module disappears from the menu and its pages and API are refused for everyone, including administrators. Its data is kept; switching it back on shows it again.</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : <div className="table-wrap"><table>
          <thead><tr><th>Module</th><th>Status</th><th /></tr></thead>
          <tbody>{(data ?? []).map((m) => (
            <tr key={m.code}><td><strong>{m.name}</strong> <span className="small muted mono">{m.code}</span></td>
              <td>{draft[m.code] ? <Badge tone="good">On</Badge> : <Badge>Off</Badge>}{draft[m.code] !== m.enabled && <span className="small muted"> (unsaved)</span>}</td>
              <td><label className="row gap-sm"><input type="checkbox" aria-label={`${m.name} on`} disabled={!can} checked={!!draft[m.code]}
                onChange={(e) => setDraft({ ...draft, [m.code]: e.target.checked })} /> On</label></td></tr>
          ))}</tbody>
        </table></div>}
      </div>
    </>
  );
}
