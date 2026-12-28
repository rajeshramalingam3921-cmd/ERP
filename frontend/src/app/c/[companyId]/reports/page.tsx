"use client";
import Link from "@/components/Link";
import { Suspense, useMemo, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { useCompany } from "@/lib/company";
import { MODULES, allowed, disabledSet, switchedOn, type ErpModule, type ModuleItem } from "@/lib/modules";
import { Empty, Loading, PageHeader, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";

type ReportCat = "all" | "finance" | "purchase" | "sales" | "inventory" | "manufacturing" | "operations";

/** A page is a report when it lives under reports/ or is one of the read-only operational/inventory registers. */
const EXTRA_REPORTS = new Set([
  "transport-report", "sales-returns", "maintenance-history", "spare-parts", "maintenance-costs",
  "freight-cost", "statutory-returns", "warehouse-bins",
]);
const isReport = (href: string) =>
  href.startsWith("reports/")
  || (href.startsWith("inventory/") && href !== "inventory")
  || EXTRA_REPORTS.has(href);

const PURCHASE_HREFS = new Set([
  "reports/purchase-register", "reports/po-variance", "reports/supplier-scorecard",
  "reports/supplier-ledger", "reports/supplier-aging", "reports/grni", "reports/tax",
]);
const SALES_HREFS = new Set([
  "reports/sales-register", "reports/sales-margin", "sales-returns",
  "reports/pending-orders", "reports/customer-ledger", "reports/customer-aging",
]);
const INVENTORY_HREFS = new Set([
  "inventory/movements", "inventory/stock-summary", "inventory/batch-expiry",
  "inventory/serials", "inventory/slow-moving", "inventory/availability",
  "inventory/in-transit", "warehouse-bins",
]);
const MFG_HREFS = new Set([
  "reports/production-yield", "reports/standard-cost-variance",
  "reports/batch-genealogy", "reports/rejection-rate",
]);
const OPS_HREFS = new Set([
  "statutory-returns", "maintenance-history", "spare-parts",
  "maintenance-costs", "transport-report", "freight-cost",
]);

function matchesCat(cat: ReportCat, m: ErpModule, i: ModuleItem): boolean {
  if (cat === "all") return true;
  if (cat === "finance") return m.code === "FI/CO";
  if (cat === "purchase") return m.code === "MM" || PURCHASE_HREFS.has(i.href);
  if (cat === "sales") return m.code === "SD" || SALES_HREFS.has(i.href);
  if (cat === "inventory") return m.code === "IM" || INVENTORY_HREFS.has(i.href);
  if (cat === "manufacturing") return m.code === "PP" || m.code === "MES" || m.code === "QM" || MFG_HREFS.has(i.href);
  if (cat === "operations") return m.code === "HR" || m.code === "PM" || m.code === "TM" || OPS_HREFS.has(i.href);
  return true;
}

const VALID_CATS = new Set<ReportCat>(["all", "finance", "purchase", "sales", "inventory", "manufacturing", "operations"]);

const CAT_TITLE: Record<ReportCat, string> = {
  all: "Report centre",
  finance: "Financial reports",
  purchase: "Purchase reports",
  sales: "Sales reports",
  inventory: "Inventory reports",
  manufacturing: "Production & quality reports",
  operations: "HR, maintenance & transport",
};

// Report centre: every report this user may open, grouped by module and filterable by category from the left-side Reports menu.
function ReportCentreInner() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const rawCat = (sp.get("cat") ?? "all") as ReportCat;
  const cat: ReportCat = VALID_CATS.has(rawCat) ? rawCat : "all";
  const [q, setQ] = useState("");

  const setCat = (next: ReportCat) => {
    router.replace(next === "all" ? `${c.path}/reports` : `${c.path}/reports?cat=${next}`);
  };

  const groups = useMemo(() => {
    const off = disabledSet(c.company.disabledModules);
    const term = q.trim().toLowerCase();
    return MODULES.map((m) => ({
      m,
      sections: m.sections.map((s) => ({
        s,
        items: s.items.filter((i) => !i.alias && isReport(i.href) && matchesCat(cat, m, i) && allowed(i.perm, c.has) && switchedOn(m, i, off)
          && (!term || `${i.label} ${s.label} ${m.name} ${i.keywords ?? ""} ${tl(i.label)} ${tl(s.label)} ${tl(m.name)}`.toLowerCase().includes(term))),
      })).filter((x) => x.items.length > 0),
    })).filter((g) => g.sections.length > 0);
  }, [c.company.disabledModules, c.has, cat, q, tl]);

  const count = groups.reduce((n, g) => n + g.sections.reduce((k, s) => k + s.items.length, 0), 0);

  return (
    <div className="stack">
      <PageHeader title={CAT_TITLE[cat]} subtitle={tl("Every report you can open, by module. {count} report(s).", { count })} />
      <Tabs<ReportCat>
        value={cat}
        onChange={setCat}
        tabs={[
          { id: "all", label: tl("All reports") },
          { id: "finance", label: tl("Financial") },
          { id: "purchase", label: tl("Purchase") },
          { id: "sales", label: tl("Sales") },
          { id: "inventory", label: tl("Inventory") },
          { id: "manufacturing", label: tl("Production & quality") },
          { id: "operations", label: tl("HR, maintenance & transport") },
        ]}
      />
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

export default function ReportCentrePage() {
  return <Suspense fallback={<Loading />}><ReportCentreInner /></Suspense>;
}
