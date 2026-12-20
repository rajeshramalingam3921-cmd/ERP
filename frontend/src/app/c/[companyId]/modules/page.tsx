"use client";
import Link from "next/link";
import { useMemo, useState } from "react";
import { useCompany } from "@/lib/company";
import { MODULES, allowed, disabledSet, switchedOn, type ModuleItem } from "@/lib/modules";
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
      const open = (i: ModuleItem) => allowed(i.perm, c.has) && switchedOn(m, i, off);
      const hiddenByPermission = m.items.filter((i) => !open(i)).length;
      const match = (s: string) => !term || `${s} ${m.name} ${m.code}`.toLowerCase().includes(term);
      const sections = m.sections.map((s) => ({
        ...s,
        items: s.items.filter((i) => open(i) && match(`${i.label} ${s.label} ${i.keywords ?? ""}`)),
        planned: showPlanned ? (s.planned ?? []).filter((p) => match(`${p.label} ${s.label}`)) : [],
      })).filter((s) => s.items.length > 0 || s.planned.length > 0);
      const sectionPlanned = new Set(m.sections.flatMap((s) => (s.planned ?? []).map((p) => p.label)));
      return {
        ...m, hiddenByPermission, sections,
        items: sections.flatMap((s) => s.items),
        planned: showPlanned ? m.planned.filter((p) => !sectionPlanned.has(p.label) && match(p.label)) : [],
      };
    }).filter((m) => m.items.length > 0 || m.planned.length > 0 || m.sections.length > 0);
  }, [c.has, c.company.disabledModules, q, showPlanned]);

  const totalLive = new Set(MODULES.flatMap((m) => m.items.filter((i) => !i.alias).map((i) => i.href))).size;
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
            const anyPlanned = m.planned.length > 0 || m.sections.some((s) => s.planned.length > 0);
            const status = m.items.length === 0 ? (m.hiddenByPermission > 0 ? "No access" : "Planned") : anyPlanned ? "Partial" : "Live";
            const tone = status === "Live" ? "good" : status === "Partial" ? "info" : "neutral";
            return (
              <section key={m.code} id={anchor} className="card module-card" aria-labelledby={`${anchor}-title`}>
                <div className="module-head">
                  <span className="module-icon" aria-hidden>{m.icon}</span>
                  <div style={{ flex: 1, minWidth: 0 }}>
                    <h2 id={`${anchor}-title`} style={{ margin: 0 }}><span className="module-num">{m.num}</span> {m.name}</h2>
                    <div className="module-code">{m.code}</div>
                  </div>
                  <Badge tone={tone}>{status}</Badge>
                </div>
                <p className="muted small" style={{ margin: "0 16px" }}>{m.summary}</p>
                {m.sections.map((s) => (
                  <div key={s.num || "overview"} className="module-section">
                    {s.num && <h3 className="module-section-title"><span className="module-num">{s.num}</span> {s.label}</h3>}
                    {s.items.length > 0 && (
                      <ul className="module-links">
                        {s.items.map((i) => <li key={i.href}><Link href={`${c.path}/${i.href}`}>{i.label}</Link></li>)}
                      </ul>
                    )}
                    {s.planned.length > 0 && (
                      <ul className="module-planned" aria-label={`${s.label}: planned`}>
                        {s.planned.map((p) => <li key={p.label}>{p.label}{p.note ? <span> — {p.note}</span> : null} <Badge>Planned</Badge></li>)}
                      </ul>
                    )}
                  </div>
                ))}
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
