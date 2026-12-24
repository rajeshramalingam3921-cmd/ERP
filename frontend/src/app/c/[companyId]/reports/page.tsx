"use client";
import Link from "@/components/Link";
import { useMemo, useState } from "react";
import { useCompany } from "@/lib/company";
import { MODULES, allowed, disabledSet, switchedOn } from "@/lib/modules";
import { Empty, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

/** A page is a report when it lives under reports/ or is one of the read-only inventory registers. */
const isReport = (href: string) => href.startsWith("reports/") || (href.startsWith("inventory/") && href !== "inventory") || href === "transport-report";

// Report centre: every report this user may open, grouped by the module and menu section it belongs to.
export default function ReportCentrePage() {
  const tl = useT();
  const c = useCompany();
  const [q, setQ] = useState("");
  const groups = useMemo(() => {
    const off = disabledSet(c.company.disabledModules);
    const term = q.trim().toLowerCase();
    return MODULES.map((m) => ({
      m,
      sections: m.sections.map((s) => ({
        s,
        items: s.items.filter((i) => !i.alias && isReport(i.href) && allowed(i.perm, c.has) && switchedOn(m, i, off)
          && (!term || `${i.label} ${s.label} ${m.name} ${i.keywords ?? ""} ${tl(i.label)} ${tl(s.label)} ${tl(m.name)}`.toLowerCase().includes(term))),
      })).filter((x) => x.items.length > 0),
    })).filter((g) => g.sections.length > 0);
  }, [c.company.disabledModules, c.has, q, tl]);
  const count = groups.reduce((n, g) => n + g.sections.reduce((k, s) => k + s.items.length, 0), 0);

  return (
    <div>
      <PageHeader title="Report centre" subtitle={tl("Every report you can open, by module. {count} report(s).", { count })} />
      <div className="filters">
        <div className="field grow">
          <label className="field-label" htmlFor="report-search">{tl("Search reports")}</label>
          <input id="report-search" type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder={tl("e.g. aging, ledger, margin")} />
        </div>
      </div>
      {groups.length === 0 ? <Empty title="No reports match." /> : (
        <div className="module-grid">
          {groups.map(({ m, sections }) => (
            <section key={m.code} className="card module-card" aria-labelledby={`rc-${m.code.replace(/\W/g, "")}`}>
              <div className="module-head">
                <span className="module-icon" aria-hidden>{m.icon}</span>
                <h2 id={`rc-${m.code.replace(/\W/g, "")}`} style={{ margin: 0 }}>{tl(m.name)}</h2>
              </div>
              {sections.map(({ s, items }) => (
                <div key={s.num || "overview"} className="module-section">
                  {s.num && items.length !== 1 && <h3 className="module-section-title">{tl(s.label)}</h3>}
                  <ul className="module-links">
                    {items.map((i) => <li key={i.href}><Link href={`${c.path}/${i.href}`}>{tl(i.label)}</Link></li>)}
                  </ul>
                </div>
              ))}
            </section>
          ))}
        </div>
      )}
    </div>
  );
}
