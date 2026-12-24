"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction, useApi } from "@/lib/hooks";
import type { KpiBoard, KpiCatalogueEntry } from "@/lib/phase2eTypes";
import { KpiCard, MonthPicker, thisMonth } from "@/components/Overview";
import { Alert, Button, Empty, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

/** Overview page each KPI comes from, so a tile can link to its detail. */
const SOURCE_PAGE: Record<string, string> = { finance: "finance", procurement: "procurement", inventory: "inventory", sales: "sales", production: "production-planning" };
const MAX = 24;

export default function KpiDashboardsPage() {
  const tl = useT();
  const c = useCompany();
  const [month, setMonth] = useState(thisMonth());
  const { data, error, loading, reload } = useApi<KpiBoard>(`${c.base}/kpi-board?month=${month}`);
  const [editing, setEditing] = useState(false);
  return (
    <div className="stack">
      <PageHeader title="My KPI Dashboard" subtitle="Pick the KPIs you want to watch from the module overviews you can open. Each figure is worked out the same way as on its overview page."
        actions={<Button onClick={() => setEditing(true)}>{tl("Choose KPIs")}</Button>} />
      <Alert>{error}</Alert>
      <MonthPicker month={month} setMonth={setMonth} period={data?.period} />
      {loading && !data ? <Loading /> : !data ? null : data.tiles.length === 0 ? (
        <div className="card"><Empty title="No KPIs to show.">{tl("Your role does not open any module overview, so there are no KPIs to pick. Ask an administrator if you need one.")}</Empty></div>
      ) : (
        <>
          {data.isDefault && <Alert kind="info">{tl("This is the starting board. Use Choose KPIs to pick and order your own.")}</Alert>}
          <div className="kpi-row" aria-label={tl("My KPIs")}>
            {data.tiles.map((t) => (
              <div key={t.key} className="stack" style={{ gap: 4 }}>
                <span className="muted small">{tl(t.sourceLabel)}</span>
                <KpiCard kpi={t.kpi} months={data.period.months} href={`${c.path}/${SOURCE_PAGE[t.source] ?? ""}`} />
              </div>
            ))}
          </div>
        </>
      )}
      {editing && data && <Chooser current={data.isDefault ? [] : data.tiles.map((t) => t.key)} onClose={() => setEditing(false)} onSaved={async () => { setEditing(false); await reload(); }} />}
    </div>
  );
}

function Chooser({ current, onClose, onSaved }: { current: string[]; onClose: () => void; onSaved: () => Promise<void> }) {
  const tl = useT();
  const c = useCompany();
  const { data: catalogue, error } = useApi<KpiCatalogueEntry[]>(`${c.base}/kpi-board/catalogue`);
  const [keys, setKeys] = useState<string[]>(current);
  const act = useAction();
  const label = (k: string) => { const e = catalogue?.find((x) => x.key === k); return e ? `${tl(e.sourceLabel)}: ${tl(e.label)}` : k; };
  const toggle = (k: string) => setKeys((ks) => ks.includes(k) ? ks.filter((x) => x !== k) : ks.length >= MAX ? ks : [...ks, k]);
  const move = (i: number, d: -1 | 1) => setKeys((ks) => { const n = [...ks]; const j = i + d; if (j < 0 || j >= n.length) return ks; [n[i], n[j]] = [n[j], n[i]]; return n; });
  const save = (list: string[]) => void act.run(async () => { await api(`${c.base}/kpi-board`, { method: "PUT", body: { keys: list } }); await onSaved(); });
  const sources = [...new Set((catalogue ?? []).map((e) => e.sourceLabel))];
  return (
    <Modal open size="lg" title="Choose KPIs" onClose={onClose} footer={<>
      <Button onClick={() => save([])} busy={act.busy}>{tl("Reset to starting board")}</Button>
      <Button onClick={onClose}>{tl("Close")}</Button>
      <Button variant="primary" busy={act.busy} onClick={() => keys.length === 0 ? act.setError(tl("Pick at least one KPI, or reset to the starting board.")) : save(keys)}>{tl("Save board")}</Button>
    </>}>
      <Alert>{error ?? act.error}</Alert>
      {!catalogue ? <Loading /> : (
        <div className="form-grid">
          <div>
            <h3>{tl("Available")}</h3>
            {sources.map((s) => (
              <fieldset key={s} className="stack" style={{ gap: 4, border: 0, padding: 0, marginBottom: 12 }}>
                <legend className="muted small">{tl(s)}</legend>
                {catalogue.filter((e) => e.sourceLabel === s).map((e) => (
                  <label key={e.key} className="row" style={{ gap: 8 }}>
                    <input type="checkbox" checked={keys.includes(e.key)} disabled={!keys.includes(e.key) && keys.length >= MAX} onChange={() => toggle(e.key)} aria-label={`${tl(s)} ${tl(e.label)}`} />
                    {tl(e.label)}
                  </label>
                ))}
              </fieldset>
            ))}
          </div>
          <div>
            <h3>{tl("On my board ({count} of {max})", { count: keys.length, max: MAX })}</h3>
            {keys.length === 0 ? <p className="muted">{tl("Nothing picked yet.")}</p> : (
              <ol className="stack" style={{ gap: 4 }} aria-label={tl("Board order")}>
                {keys.map((k, i) => (
                  <li key={k} className="row" style={{ gap: 6, justifyContent: "space-between" }}>
                    <span>{label(k)}</span>
                    <span className="row" style={{ gap: 4 }}>
                      <Button variant="ghost" onClick={() => move(i, -1)} disabled={i === 0} aria-label={tl("Move {k} up", { k: label(k) })}>↑</Button>
                      <Button variant="ghost" onClick={() => move(i, 1)} disabled={i === keys.length - 1} aria-label={tl("Move {k} down", { k: label(k) })}>↓</Button>
                      <Button variant="ghost" onClick={() => toggle(k)} aria-label={tl("Remove {k}", { k: label(k) })}>×</Button>
                    </span>
                  </li>
                ))}
              </ol>
            )}
          </div>
        </div>
      )}
    </Modal>
  );
}
