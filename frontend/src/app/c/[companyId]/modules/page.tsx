"use client";
import Link from "next/link";
import { useMemo, useState } from "react";
import { useCompany } from "@/lib/company";
import { MODULES, allowed, disabledSet, switchedOn } from "@/lib/modules";
import { Badge, Empty, PageHeader } from "@/components/ui";

// Module launcher: every functional area, the pages this user may open in it, and the
// capabilities that are planned but not built. Planned entries are plain text, never links.
export default function ModulesPage() {
  const c = useCompany();
  const [q, setQ] = useState("");
  const [showPlanned, setShowPlanned] = useState(true);

  const modules = useMemo(() => {
    const term = q.trim().toLowerCase();
    return MODULES.map((m) => {
      const off = disabledSet(c.company.disabledModules);
      const items = m.items.filter((i) => allowed(i.perm, c.has) && switchedOn(m, i, off));
      const hiddenByPermission = m.items.length - items.length;
      const match = (s: string) => !term || `${s} ${m.name} ${m.code}`.toLowerCase().includes(term);
      return {
        ...m, hiddenByPermission,
        items: items.filter((i) => match(`${i.label} ${i.keywords ?? ""}`)),
        planned: showPlanned ? m.planned.filter((p) => match(p.label)) : [],
      };
    }).filter((m) => m.items.length > 0 || m.planned.length > 0);
  }, [c.has, c.company.disabledModules, q, showPlanned]);

  const totalLive = MODULES.reduce((n, m) => n + m.items.length, 0);
  const totalPlanned = MODULES.reduce((n, m) => n + m.planned.length, 0);

  return (
    <div>
      <PageHeader title="All modules"
        subtitle={<>Every Vornlo functional area. {totalLive} pages are live; {totalPlanned} capabilities are planned and shown as <em>Planned</em> until they are built.</>} />
      <div className="filters">
        <div className="field grow">
          <label className="field-label" htmlFor="module-search">Search modules</label>
          <input id="module-search" type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder="e.g. GRN, payroll, MRP" />
        </div>
        <label className="check"><input type="checkbox" checked={showPlanned} onChange={(e) => setShowPlanned(e.target.checked)} /> Show planned capabilities</label>
      </div>
      {modules.length === 0 ? <Empty title="No modules match your search." /> : (
        <div className="module-grid">
          {modules.map((m) => {
            const anchor = m.code.replace(/\W/g, "");
            const status = m.items.length === 0 ? (m.hiddenByPermission > 0 ? "No access" : "Planned") : m.planned.length ? "Partial" : "Live";
            const tone = status === "Live" ? "good" : status === "Partial" ? "info" : "neutral";
            return (
              <section key={m.code} id={anchor} className="card module-card" aria-labelledby={`${anchor}-title`}>
                <div className="module-head">
                  <span className="module-icon" aria-hidden>{m.icon}</span>
                  <div style={{ flex: 1, minWidth: 0 }}>
                    <h2 id={`${anchor}-title`} style={{ margin: 0 }}>{m.name}</h2>
                    <div className="module-code">{m.code}</div>
                  </div>
                  <Badge tone={tone}>{status}</Badge>
                </div>
                <p className="muted small" style={{ margin: "0 16px" }}>{m.summary}</p>
                {m.items.length > 0 && (
                  <ul className="module-links">
                    {m.items.map((i) => <li key={i.href}><Link href={`${c.path}/${i.href}`}>{i.label}</Link></li>)}
                  </ul>
                )}
                {m.hiddenByPermission > 0 && <p className="muted small" style={{ margin: "0 16px 8px" }}>{m.hiddenByPermission} more page(s) need permissions your role does not have.</p>}
                {m.planned.length > 0 && (
                  <ul className="module-planned" aria-label={`${m.name}: planned`}>
                    {m.planned.map((p) => <li key={p.label}>{p.label}{p.note ? <span> — {p.note}</span> : null} <Badge>Planned</Badge></li>)}
                  </ul>
                )}
              </section>
            );
          })}
        </div>
      )}
    </div>
  );
}
