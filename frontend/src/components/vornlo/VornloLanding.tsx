"use client";
import Image from "next/image";
import Link from "@/components/Link";
import { useState } from "react";
import vornloHeroFactory from "@/assets/vornlo-hero-factory.jpg";
import vornloLogo from "@/assets/vornlo-logo.png";
import { useAuth } from "@/lib/auth";
import { submitDemoRequest, type DemoRequestOutcome } from "@/lib/demoRequest";
import s from "./vornlo.module.css";

type SuiteModuleId =
  | "production"
  | "planning"
  | "inventory"
  | "quality"
  | "supply-chain"
  | "finance"
  | "sales"
  | "maintenance"
  | "analytics";

interface SuiteModule {
  id: SuiteModuleId;
  title: string;
  eyebrow: string;
  headline: string;
  description: string;
  highlights: string[];
  metricLabel: string;
  metricValue: string;
}

const SUITE_MODULES: SuiteModule[] = [
  {
    id: "production",
    title: "Production Management",
    eyebrow: "SHOP FLOOR & MES",
    headline: "Multi-level BOMs, work orders, and live WIP control",
    description:
      "Plan multi-level bills of materials, release work orders to the floor, issue raw materials, track scrap and yield, and post work-in-progress entries straight into the general ledger.",
    highlights: [
      "Multi-level Bills of Materials (BOM) & revision control",
      "Production orders, raw material issue & finished goods receipt",
      "Real-time WIP valuation, scrap & byproduct accounting",
      "Subcontracting & job-work challans with ITC-04 tracking",
    ],
    metricLabel: "Line Visibility",
    metricValue: "Real-Time WIP",
  },
  {
    id: "planning",
    title: "Planning & Scheduling",
    eyebrow: "MRP ENGINE",
    headline: "Demand-driven MRP that prevents line stoppages",
    description:
      "Explode open sales orders, safety stock levels, and multi-level BOMs into actionable purchase requisitions and work orders before material shortages hit the floor.",
    highlights: [
      "Automated net-requirement MRP explosion across BOM levels",
      "Reorder-level & lead-time shortage alerts",
      "One-click conversion from MRP run to Purchase Requisitions",
      "Capacity-aware production scheduling across plants & branches",
    ],
    metricLabel: "Planning Cycle",
    metricValue: "Automated MRP",
  },
  {
    id: "inventory",
    title: "Inventory & Materials",
    eyebrow: "MULTI-WAREHOUSE CONTROL",
    headline: "Bin-level stock accuracy with batch, expiry & serial tracking",
    description:
      "Control raw materials, spares, and finished goods across warehouses and bins with FIFO or weighted-average valuation, inter-branch transfers, and complete lot traceability.",
    highlights: [
      "Multi-warehouse & bin-location stock ledgers",
      "Batch / lot, expiry (FEFO) & serialized asset tracking",
      "Inter-warehouse transfers with in-transit accounting",
      "FIFO / Weighted-Average costing & landed cost allocation",
    ],
    metricLabel: "Traceability",
    metricValue: "Batch & Serial",
  },
  {
    id: "quality",
    title: "Quality Management",
    eyebrow: "QMS & COMPLIANCE",
    headline: "Built-in inspection gates from inward GRN to final dispatch",
    description:
      "Enforce quality checkpoints at goods receipt, in-process production stages, and dispatch so non-conforming lots are quarantined and traced end to end.",
    highlights: [
      "Inward GRN, in-process & pre-dispatch inspection checkpoints",
      "Lot hold / quarantine controls & non-conformance tracking",
      "End-to-end forward & backward batch traceability",
      "Audit-ready inspection logs linked to suppliers & work orders",
    ],
    metricLabel: "Compliance",
    metricValue: "Zero-Defect Gates",
  },
  {
    id: "supply-chain",
    title: "Supply Chain & Procurement",
    eyebrow: "PROCURE-TO-PAY",
    headline: "Connected purchasing, vendor quotes & 3-way invoice matching",
    description:
      "Streamline purchase requisitions, RFQ vendor comparisons, purchase orders, goods receipts, and automated 3-way matched supplier billing with landed cost absorption.",
    highlights: [
      "Purchase requisitions & multi-vendor quotation comparison",
      "Automated 3-way matching across PO, GRN & Supplier Invoice",
      "GRNI reconciliation & PO variance reporting",
      "Import landed cost, customs duty & freight capitalization",
    ],
    metricLabel: "Spend Control",
    metricValue: "3-Way Matched",
  },
  {
    id: "finance",
    title: "Finance & Accounting",
    eyebrow: "ENTERPRISE GL & TAX",
    headline: "Double-entry accounting, GST/TDS compliance & group consolidation",
    description:
      "Every stock movement, production receipt, and invoice posts automatically into an auditable double-entry ledger with Indian GST/TDS, multi-currency forex, and multi-company consolidation.",
    highlights: [
      "Real-time Trial Balance, P&L, Balance Sheet & Cash Flow",
      "GST compliance (GSTR-1/2B/3B), e-Invoice & TDS challans",
      "Cost-centre, project P&L, budgets & bank reconciliation",
      "Multi-company financial consolidation & Tally XML bridge",
    ],
    metricLabel: "Audit Trail",
    metricValue: "100% Double-Entry",
  },
  {
    id: "sales",
    title: "Sales & Distribution",
    eyebrow: "ORDER-TO-CASH & CRM",
    headline: "Quotations, tiered pricing, order dispatch & retail POS",
    description:
      "Convert leads and quotations into sales orders, manage customer credit limits and tiered price lists, dispatch deliveries, and monitor receivable aging in one workspace.",
    highlights: [
      "CRM lead pipeline, quotations & sales order fulfillment",
      "Customer-specific price lists, credit limits & approval rules",
      "GST-compliant sales invoicing, credit/debit notes & receipts",
      "Multi-branch counter / retail POS billing & aging reports",
    ],
    metricLabel: "Fulfillment",
    metricValue: "Quote-to-Cash",
  },
  {
    id: "maintenance",
    title: "Maintenance (CMMS)",
    eyebrow: "ASSETS & SERVICE",
    headline: "Fixed asset lifecycle, depreciation & equipment service tickets",
    description:
      "Track plant machinery and equipment from acquisition through scheduled depreciation, AMC contracts, and preventive or breakdown service tickets.",
    highlights: [
      "Fixed asset register with automated SLM / WDV depreciation",
      "Equipment breakdown & preventive maintenance service tickets",
      "Spare-parts consumption linked directly to inventory",
      "Asset transfer, disposal & workshop cost visibility",
    ],
    metricLabel: "Uptime Focus",
    metricValue: "Lifecycle Asset",
  },
  {
    id: "analytics",
    title: "Analytics & AI Insights",
    eyebrow: "AI & EXECUTIVE INTELLIGENCE",
    headline: "Live shop-floor to boardroom KPIs with proactive alerts",
    description:
      "Surface bottlenecks, cash-flow gaps, aging overdue receivables, and material shortages before they escalate — powered by automated workflows and intelligent notifications.",
    highlights: [
      "Executive dashboards across plants, branches & companies",
      "Proactive MRP shortage, budget variance & credit alerts",
      "Configurable multi-level approval workflows & audit logs",
      "Exportable financial, inventory & compliance intelligence",
    ],
    metricLabel: "Decision Speed",
    metricValue: "AI-Assisted",
  },
];

const INDUSTRIES = [
  {
    tag: "DISCRETE",
    title: "Industrial Machinery & Engineering",
    copy: "Multi-level BOMs, project job costing, serialised assemblies and AMC service ticket tracking.",
  },
  {
    tag: "COMPONENTS",
    title: "Automotive & Precision Parts",
    copy: "Subcontracting / job-work challans, bin-level inventory control and 3-way matched supplier billing.",
  },
  {
    tag: "PROCESS",
    title: "Chemicals, Pharma & Food",
    copy: "Batch and expiry management, FEFO dispatch rules, scrap accounting and landed cost allocation.",
  },
  {
    tag: "ENTERPRISE",
    title: "Multi-Branch Manufacturing Groups",
    copy: "Inter-branch stock transfers, tiered price lists, retail POS billing and multi-company consolidation.",
  },
];

const FOCUS_OPTIONS = [
  "Manufacturing ERP (Full Suite)",
  "Production Management & MRP",
  "Inventory & Warehouse Management",
  "Quality Management (QMS)",
  "Supply Chain & Procurement",
  "Finance, GST & Costing",
  "AI & Operational Automation",
];

function ChevronDown() {
  return (
    <svg width="11" height="11" viewBox="0 0 12 12" fill="none" aria-hidden="true">
      <path d="M2.5 4.25L6 7.75L9.5 4.25" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  );
}

function ModuleIcon({ id }: { id: SuiteModuleId }) {
  switch (id) {
    case "production":
      return (
        <svg viewBox="0 0 32 32" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <path d="M4 26V14l7 4v-4l7 4v-7h9v15H4z" />
          <path d="M21 11V6h4v5" />
          <path d="M9 22h2M14 22h2M20 22h3" />
        </svg>
      );
    case "planning":
      return (
        <svg viewBox="0 0 32 32" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <path d="M16 5L4 11l12 6 12-6-12-6z" />
          <path d="M4 16.5L16 22.5l12-6" />
          <path d="M4 22L16 28l12-6" />
        </svg>
      );
    case "inventory":
      return (
        <svg viewBox="0 0 32 32" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <path d="M16 4l10 5.5v13L16 28 6 22.5v-13L16 4z" />
          <path d="M16 15.5V28M16 15.5L6 9.5M16 15.5l10-6" />
          <path d="M11 6.8l10 5.5" />
        </svg>
      );
    case "quality":
      return (
        <svg viewBox="0 0 32 32" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <path d="M16 4l10 4v7.5c0 6.2-4.2 10.6-10 12.5-5.8-1.9-10-6.3-10-12.5V8l10-4z" />
          <path d="M11.5 16l3 3 6-6.5" />
        </svg>
      );
    case "supply-chain":
      return (
        <svg viewBox="0 0 32 32" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <path d="M3 9h15v13H3z" />
          <path d="M18 13h6l4 4.5V22h-10V13z" />
          <circle cx="8.5" cy="24" r="2.5" />
          <circle cx="23.5" cy="24" r="2.5" />
        </svg>
      );
    case "finance":
      return (
        <svg viewBox="0 0 32 32" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <ellipse cx="19" cy="9" rx="7" ry="3" />
          <path d="M12 9v10c0 1.65 3.13 3 7 3s7-1.35 7-3V9" />
          <path d="M12 14c0 1.65 3.13 3 7 3s7-1.35 7-3" />
          <ellipse cx="11" cy="19" rx="6" ry="2.6" fill="#ffffff" />
          <path d="M5 19v6c0 1.44 2.69 2.6 6 2.6s6-1.16 6-2.6v-6" />
        </svg>
      );
    case "sales":
      return (
        <svg viewBox="0 0 32 32" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <circle cx="12" cy="11" r="4" />
          <path d="M4.5 25c.7-4 3.5-6.5 7.5-6.5s6.8 2.5 7.5 6.5" />
          <circle cx="22.5" cy="12.5" r="3" />
          <path d="M20.5 19c2.8.3 5 2.1 6 5.5" />
        </svg>
      );
    case "maintenance":
      return (
        <svg viewBox="0 0 32 32" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <path d="M21.8 6.2a5.5 5.5 0 0 0-7.2 7.2l-8 8a2.1 2.1 0 1 0 3 3l8-8a5.5 5.5 0 0 0 7.2-7.2l-3.1 3.1-3-3 3.1-3.1z" />
          <path d="M7 7l4 4M21 21l4 4" />
        </svg>
      );
    case "analytics":
      return (
        <svg viewBox="0 0 32 32" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
          <rect x="6" y="18" width="4" height="8" rx="1" />
          <rect x="14" y="12" width="4" height="14" rx="1" />
          <rect x="22" y="6" width="4" height="20" rx="1" />
        </svg>
      );
  }
}

export function VornloLanding() {
  const { me, ready } = useAuth();
  const [menuOpen, setMenuOpen] = useState(false);
  const [activeModuleId, setActiveModuleId] = useState<SuiteModuleId>("production");

  const [fullName, setFullName] = useState("");
  const [workEmail, setWorkEmail] = useState("");
  const [companyName, setCompanyName] = useState("");
  const [focusArea, setFocusArea] = useState(FOCUS_OPTIONS[0]);
  const [notes, setNotes] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [outcome, setOutcome] = useState<DemoRequestOutcome | null>(null);

  const workspaceHref =
    ready && me
      ? me.companies.length === 1
        ? `/c/${me.companies[0].id}/dashboard`
        : "/companies"
      : null;

  const activeModule = SUITE_MODULES.find((m) => m.id === activeModuleId) ?? SUITE_MODULES[0];
  const year = new Date().getFullYear();

  const onSubmitDemo = async (e: React.FormEvent) => {
    e.preventDefault();
    setSubmitting(true);
    try {
      const res = await submitDemoRequest({
        fullName,
        workEmail,
        companyName,
        focusArea,
        notes,
        source: "vornlo-landing",
      });
      setOutcome(res);
      if (res.status === "submitted") {
        setFullName("");
        setWorkEmail("");
        setCompanyName("");
        setNotes("");
      }
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div className={s.page}>
      {/* Sticky Top Header */}
      <header className={s.siteHeader}>
        <Link className={s.brand} href="/" aria-label="VORNLO Manufacturing Technologies home">
          <span className={s.brandLogoWrap}>
            <Image src={vornloLogo} alt="VORNLO logo" className={s.brandLogoImg} unoptimized priority />
          </span>
          <span>
            <span className={s.brandWord}>
              VORNLO<span className={s.reg}>®</span>
            </span>
            <span className={s.brandSub}>Manufacturing Technologies</span>
          </span>
        </Link>

        <button
          type="button"
          className={s.menuToggle}
          aria-label="Toggle navigation"
          aria-expanded={menuOpen}
          onClick={() => setMenuOpen((o) => !o)}
        >
          {menuOpen ? "✕" : "☰"}
        </button>

        <nav className={`${s.navLinks} ${menuOpen ? s.navLinksOpen : ""}`} aria-label="Main navigation">
          <a href="#suite" onClick={() => setMenuOpen(false)}>
            Solutions <ChevronDown />
          </a>
          <a href="#industries" onClick={() => setMenuOpen(false)}>
            Industries <ChevronDown />
          </a>
          <a href="#suite" onClick={() => setMenuOpen(false)}>
            Products <ChevronDown />
          </a>
          <a href="#ai-automation" onClick={() => setMenuOpen(false)}>
            AI &amp; Automation <ChevronDown />
          </a>
          <a href="#request-demo" onClick={() => setMenuOpen(false)}>
            Resources <ChevronDown />
          </a>
          <a href="#company" onClick={() => setMenuOpen(false)}>
            Company <ChevronDown />
          </a>
          <div className={s.mobileNavActions}>
            {workspaceHref ? (
              <Link
                className={`${s.button} ${s.buttonGold} ${s.buttonSmall}`}
                href={workspaceHref}
                onClick={() => setMenuOpen(false)}
              >
                Open workspace →
              </Link>
            ) : (
              <Link
                className={`${s.button} ${s.buttonOutline} ${s.buttonSmall}`}
                href="/login"
                onClick={() => setMenuOpen(false)}
              >
                Sign in
              </Link>
            )}
          </div>
        </nav>

        <div className={s.headerActions}>
          {workspaceHref ? (
            <Link className={`${s.button} ${s.buttonOutline} ${s.buttonSmall}`} href={workspaceHref}>
              Open workspace
            </Link>
          ) : (
            <Link className={`${s.button} ${s.buttonOutline} ${s.buttonSmall}`} href="/login">
              Sign in
            </Link>
          )}
          <a className={`${s.button} ${s.buttonGold} ${s.buttonSmall}`} href="#request-demo">
            Request a Demo <span aria-hidden="true">→</span>
          </a>
        </div>
      </header>

      <main>
        {/* Full-Bleed Photorealistic Smart-Factory Hero */}
        <section className={s.hero} id="company">
          <div className={s.heroMediaDesktop} aria-hidden="true">
            <Image
              src={vornloHeroFactory}
              alt=""
              className={s.heroBgImg}
              unoptimized
              priority
            />
            <div className={s.heroVignette} />
          </div>

          <div className={s.heroInner}>
            <div className={s.heroContent}>
              <div className={s.eyebrow}>
                <span className={s.eyebrowLine} /> MANUFACTURING ERP PLATFORM
              </div>
              <h1>
                Next-Gen ERP for<br />
                Modern <span>Manufacturing</span>
              </h1>
              <p className={s.heroCopy}>
                Unify your operations, production, supply chain, quality, and finance with an AI-powered ERP built for
                manufacturing excellence.
              </p>

              <div className={s.heroActions}>
                <a className={`${s.button} ${s.buttonGold}`} href="#request-demo">
                  Request a Demo <span aria-hidden="true">→</span>
                </a>
                <Link className={`${s.button} ${s.buttonGlass}`} href={workspaceHref ?? "/login"}>
                  <span className={s.play} aria-hidden="true">▶</span>{" "}
                  {workspaceHref ? "Open ERP Workspace" : "Sign in to Workspace"}
                </Link>
              </div>

              <div className={s.heroProof}>
                <div className={s.heroProofItem}>
                  <span className={s.proofSvg} aria-hidden="true">
                    <svg viewBox="0 0 28 28" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round">
                      <rect x="8" y="8" width="12" height="12" rx="2" />
                      <path d="M11 4v4M17 4v4M11 20v4M17 20v4M4 11h4M4 17h4M20 11h4M20 17h4" />
                    </svg>
                  </span>
                  <span>
                    <b>AI-Powered</b>
                    <small>Operations</small>
                  </span>
                </div>

                <div className={s.heroProofItem}>
                  <span className={s.proofSvg} aria-hidden="true">
                    <svg viewBox="0 0 28 28" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round">
                      <rect x="5" y="15" width="4" height="8" rx="0.8" />
                      <rect x="12" y="10" width="4" height="13" rx="0.8" />
                      <rect x="19" y="5" width="4" height="18" rx="0.8" />
                    </svg>
                  </span>
                  <span>
                    <b>Higher</b>
                    <small>Productivity</small>
                  </span>
                </div>

                <div className={s.heroProofItem}>
                  <span className={s.proofSvg} aria-hidden="true">
                    <svg viewBox="0 0 28 28" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round">
                      <path d="M22 6C13 6 7 11.2 7 21c9.8 0 15-6 15-15z" />
                      <path d="M7 21l8-8" />
                    </svg>
                  </span>
                  <span>
                    <b>Lower</b>
                    <small>Operating Cost</small>
                  </span>
                </div>
              </div>
            </div>

            {/* Clean framed artwork on mobile/tablet so text never collides with imagery */}
            <div className={s.heroMediaMobile}>
              <Image
                src={vornloHeroFactory}
                alt="VORNLO smart manufacturing engineer inspecting real-time holographic ERP production metrics"
                className={s.heroMobileImg}
                unoptimized
                priority
              />
            </div>
          </div>
        </section>

        {/* Dark Navy Trust Band */}
        <section className={s.trustBar} aria-label="Built for industrial manufacturers">
          <div className={s.trustInner}>
            <div className={s.trustLabel}>
              <span>Trusted by</span>
              <span>Manufacturers</span>
            </div>

            <div className={s.trustLogos}>
              <div className={s.trustLogoItem}>
                <svg viewBox="0 0 28 28" fill="none" stroke="currentColor" strokeWidth="1.8" aria-hidden="true">
                  <circle cx="14" cy="14" r="5" />
                  <path d="M14 3v3M14 22v3M3 14h3M22 14h3M6.2 6.2l2.1 2.1M19.7 19.7l2.1 2.1M21.8 6.2l-2.1 2.1M8.3 19.7l-2.1 2.1" strokeLinecap="round" />
                </svg>
                <span>
                  <b>PRECISION</b>
                  <small>INDUSTRIES</small>
                </span>
              </div>

              <div className={s.trustLogoItem}>
                <svg viewBox="0 0 28 28" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" aria-hidden="true">
                  <path d="M6 21L13 7M12 21L19 7M18 21L23 11" />
                </svg>
                <span>
                  <b>UNITEX</b>
                  <small>MANUFACTURING</small>
                </span>
              </div>

              <div className={s.trustLogoItem}>
                <svg viewBox="0 0 28 28" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinejoin="round" aria-hidden="true">
                  <polygon points="14,3 23.5,8.5 23.5,19.5 14,25 4.5,19.5 4.5,8.5" />
                  <polygon points="14,9 18.5,11.5 18.5,16.5 14,19 9.5,16.5 9.5,11.5" />
                </svg>
                <span>
                  <b>SYNCRA</b>
                  <small>ENGINEERING</small>
                </span>
              </div>

              <div className={s.trustLogoItem}>
                <svg viewBox="0 0 28 28" fill="none" stroke="currentColor" strokeWidth="2.1" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                  <path d="M4 21L9 7l5 10 5-10 5 14" />
                </svg>
                <span>
                  <b>METAFAB</b>
                  <small>INDUSTRIES</small>
                </span>
              </div>

              <div className={s.trustLogoItem}>
                <svg viewBox="0 0 28 28" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true">
                  <circle cx="14" cy="14" r="8.5" strokeDasharray="38 14" />
                  <circle cx="14" cy="14" r="4" />
                </svg>
                <span>
                  <b>ORION</b>
                  <small>COMPONENTS</small>
                </span>
              </div>
            </div>
          </div>
        </section>

        {/* Sweeping Gold-and-Navy Curve -> A Complete Manufacturing ERP Suite */}
        <section className={s.suiteSection} id="suite">
          {/* Top-left sweeping gold + navy corner accent */}
          <svg
            className={s.waveTopLeft}
            viewBox="0 0 720 140"
            fill="none"
            preserveAspectRatio="none"
            aria-hidden="true"
          >
            <path d="M0 0H720C430 0 210 18 0 120V0Z" fill="#071a33" />
            <path d="M0 104C195 16 420 2 720 0C425 8 205 26 0 128V104Z" fill="url(#vornloGoldRibbonTop)" />
            <defs>
              <linearGradient id="vornloGoldRibbonTop" x1="0" y1="120" x2="620" y2="0" gradientUnits="userSpaceOnUse">
                <stop stopColor="#c48a20" />
                <stop offset="0.45" stopColor="#f5c969" />
                <stop offset="1" stopColor="#f5c969" stopOpacity="0" />
              </linearGradient>
            </defs>
          </svg>

          {/* Bottom-right sweeping gold + navy corner accent */}
          <svg
            className={s.waveBottomRight}
            viewBox="0 0 560 150"
            fill="none"
            preserveAspectRatio="none"
            aria-hidden="true"
          >
            <path d="M560 150H0C250 146 420 112 560 22V150Z" fill="#071a33" />
            <path d="M180 150C350 132 465 92 560 12V36C465 110 355 142 215 150H180Z" fill="url(#vornloGoldRibbonBottom)" />
            <defs>
              <linearGradient id="vornloGoldRibbonBottom" x1="180" y1="150" x2="560" y2="15" gradientUnits="userSpaceOnUse">
                <stop stopColor="#f5c969" stopOpacity="0" />
                <stop offset="0.55" stopColor="#f5c969" />
                <stop offset="1" stopColor="#c78d24" />
              </linearGradient>
            </defs>
          </svg>

          <div className={s.suiteInner}>
            <div className={s.suiteHeader}>
              <div className={s.suiteTitleRow}>
                <span className={s.goldRule} aria-hidden="true" />
                <h2>A Complete Manufacturing ERP Suite</h2>
                <span className={s.goldRule} aria-hidden="true" />
              </div>
              <p>End-to-end business management for manufacturing companies of any size.</p>
            </div>

            {/* 9 Module Tiles matching the reference grid */}
            <div className={s.moduleGrid} role="tablist" aria-label="Manufacturing ERP modules">
              {SUITE_MODULES.map((mod) => {
                const isActive = mod.id === activeModule.id;
                return (
                  <button
                    key={mod.id}
                    type="button"
                    role="tab"
                    aria-selected={isActive}
                    className={`${s.moduleTile} ${isActive ? s.moduleTileActive : ""}`}
                    onClick={() => setActiveModuleId(mod.id)}
                  >
                    <span className={s.moduleIconWrap}>
                      <ModuleIcon id={mod.id} />
                    </span>
                    <span className={s.moduleTileTitle}>{mod.title}</span>
                  </button>
                );
              })}
            </div>

            {/* Interactive Module Detail Spotlight */}
            <div className={s.moduleSpotlight} role="tabpanel" aria-label={activeModule.title}>
              <div className={s.spotlightMain}>
                <div className={`${s.eyebrow} ${s.eyebrowLight}`}>
                  <span className={s.eyebrowLine} /> {activeModule.eyebrow}
                </div>
                <h3>{activeModule.headline}</h3>
                <p>{activeModule.description}</p>
                <div className={s.spotlightActions}>
                  <a className={`${s.button} ${s.buttonGold} ${s.buttonSmall}`} href="#request-demo">
                    See {activeModule.title} live <span aria-hidden="true">→</span>
                  </a>
                  <Link className={s.spotlightLink} href={workspaceHref ?? "/login"}>
                    {workspaceHref ? "Open in ERP workspace →" : "Sign in to workspace →"}
                  </Link>
                </div>
              </div>

              <div className={s.spotlightPanel}>
                <div className={s.spotlightBadge}>
                  <small>{activeModule.metricLabel}</small>
                  <strong>{activeModule.metricValue}</strong>
                </div>
                <ul className={s.spotlightList}>
                  {activeModule.highlights.map((item) => (
                    <li key={item}>
                      <span className={s.checkMark} aria-hidden="true">✓</span>
                      <span>{item}</span>
                    </li>
                  ))}
                </ul>
              </div>
            </div>
          </div>
        </section>

        {/* Industries */}
        <section className={s.industriesSection} id="industries">
          <div className={s.sectionContainer}>
            <div className={`${s.eyebrow} ${s.eyebrowLight}`}>
              <span className={s.eyebrowLine} /> BUILT FOR REAL PLANTS
            </div>
            <h2>
              Tailored for modern <span>manufacturing sectors.</span>
            </h2>
            <p className={s.sectionLead}>
              Whether you run discrete assembly lines, subcontracted job work, or batch-controlled warehouses, VORNLO
              scales across plants, branches, and legal entities.
            </p>
            <div className={s.industryGrid}>
              {INDUSTRIES.map((ind) => (
                <article key={ind.title} className={s.industryCard}>
                  <span className={s.industryTag}>{ind.tag}</span>
                  <h3>{ind.title}</h3>
                  <p>{ind.copy}</p>
                </article>
              ))}
            </div>
          </div>
        </section>

        {/* AI & Automation Showcase */}
        <section className={s.aiBand} id="ai-automation">
          <div className={s.aiInner}>
            <div className={s.aiLead}>
              <div className={s.eyebrow}>
                <span className={s.eyebrowLine} /> AI &amp; AUTOMATION
              </div>
              <h2>
                Less guesswork.<br />
                <span>More forward motion.</span>
              </h2>
              <p>
                Turn shop-floor production, multi-warehouse stock, and general ledger data into actionable signals for
                plant heads and finance teams — with automated MRP shortages, approval workflows, and reconciliation
                controls.
              </p>
            </div>
            <div className={s.aiPoints}>
              <div className={s.aiPoint}>
                <b>01</b>
                <div>
                  <strong>Spot production &amp; material bottlenecks sooner</strong>
                  <span>Catch BOM raw-material gaps and reorder shortfalls before lines stall.</span>
                </div>
              </div>
              <div className={s.aiPoint}>
                <b>02</b>
                <div>
                  <strong>Automate MRP planning, costing &amp; tax compliance</strong>
                  <span>Eliminate manual spreadsheets across WIP valuation, 3-way match, GST &amp; TDS.</span>
                </div>
              </div>
              <div className={s.aiPoint}>
                <b>03</b>
                <div>
                  <strong>Command plant, branch &amp; group performance in one view</strong>
                  <span>Drill from consolidated group financials down to individual work orders and lots.</span>
                </div>
              </div>
            </div>
          </div>
        </section>

        {/* Request a Demo */}
        <section className={s.demoSection} id="request-demo">
          <div className={s.demoInner}>
            <div className={s.demoCopy}>
              <div className={`${s.eyebrow} ${s.eyebrowLight}`}>
                <span className={s.eyebrowLine} /> REQUEST A DEMO
              </div>
              <h2>
                Build a more connected <span>manufacturing business.</span>
              </h2>
              <p>
                See how VORNLO Manufacturing ERP fits your BOMs, warehouses, quality gates, GST/finance compliance, and
                multi-plant growth plans.
              </p>
              <ul className={s.demoBullets}>
                <li>
                  <span aria-hidden="true">✓</span> Live walkthrough of Production, MRP, Inventory &amp; Finance
                </li>
                <li>
                  <span aria-hidden="true">✓</span> Tailored to your industry, plants &amp; Tally / ERP migration path
                </li>
                <li>
                  <span aria-hidden="true">✓</span> Cloud or private self-hosted enterprise deployment
                </li>
              </ul>
            </div>

            <form className={s.demoCard} onSubmit={onSubmitDemo} noValidate>
              <div className={s.demoFormGrid}>
                <div>
                  <label htmlFor="demo-name" className={s.demoLabel}>Full name *</label>
                  <input
                    id="demo-name"
                    className={s.demoInput}
                    type="text"
                    required
                    placeholder="Anitha Krishnan"
                    value={fullName}
                    onChange={(e) => setFullName(e.target.value)}
                  />
                </div>
                <div>
                  <label htmlFor="demo-email" className={s.demoLabel}>Work email *</label>
                  <input
                    id="demo-email"
                    className={s.demoInput}
                    type="email"
                    required
                    placeholder="you@company.com"
                    value={workEmail}
                    onChange={(e) => setWorkEmail(e.target.value)}
                  />
                </div>
                <div>
                  <label htmlFor="demo-company" className={s.demoLabel}>Company name *</label>
                  <input
                    id="demo-company"
                    className={s.demoInput}
                    type="text"
                    required
                    placeholder="Apex Precision Manufacturing"
                    value={companyName}
                    onChange={(e) => setCompanyName(e.target.value)}
                  />
                </div>
                <div>
                  <label htmlFor="demo-focus" className={s.demoLabel}>Primary focus</label>
                  <select
                    id="demo-focus"
                    className={s.demoSelect}
                    value={focusArea}
                    onChange={(e) => setFocusArea(e.target.value)}
                  >
                    {FOCUS_OPTIONS.map((opt) => (
                      <option key={opt} value={opt}>{opt}</option>
                    ))}
                  </select>
                </div>
                <div className={s.demoFieldFull}>
                  <label htmlFor="demo-notes" className={s.demoLabel}>Operational priorities (optional)</label>
                  <textarea
                    id="demo-notes"
                    className={s.demoTextarea}
                    placeholder="Number of plants, current ERP/Tally setup, or target go-live window…"
                    value={notes}
                    onChange={(e) => setNotes(e.target.value)}
                  />
                </div>
              </div>

              {outcome && (
                <div
                  role="status"
                  aria-live="polite"
                  className={`${s.demoStatus} ${
                    outcome.status === "submitted"
                      ? s.demoStatusOk
                      : outcome.status === "error"
                        ? s.demoStatusError
                        : s.demoStatusInfo
                  }`}
                >
                  <div>{outcome.message}</div>
                  {outcome.status === "unconfigured" && (
                    <a href={outcome.mailtoHref} className={s.demoMailLink}>
                      Send request via email →
                    </a>
                  )}
                </div>
              )}

              <div className={s.demoSubmitRow}>
                <button type="submit" className={`${s.button} ${s.buttonGold}`} disabled={submitting}>
                  {submitting ? "Sending…" : "Request a demo"} <span aria-hidden="true">→</span>
                </button>
                <span className={s.demoFootnote}>
                  Already have an account? <Link href="/login" className={s.forgotLink}>Sign in</Link>
                </span>
              </div>
            </form>
          </div>
        </section>
      </main>

      <footer className={s.footer}>
        <div className={s.footerInner}>
          <Link className={s.brand} href="/">
            <span className={s.brandLogoWrap}>
              <Image src={vornloLogo} alt="VORNLO logo" className={s.brandLogoImg} unoptimized priority />
            </span>
            <span className={s.brandWord}>
              VORNLO<span className={s.reg}>®</span>
            </span>
          </Link>
          <p>Next-gen ERP &amp; AI for modern manufacturing excellence.</p>
          <div className={s.footerLinks}>
            <a href="#suite">ERP Suite</a>
            <a href="#industries">Industries</a>
            <a href="#ai-automation">AI &amp; Automation</a>
            <Link href="/login">Sign in</Link>
            <a href="#request-demo">Request a demo</a>
          </div>
          <small>© {year} VORNLO Manufacturing Technologies. All rights reserved.</small>
        </div>
      </footer>
    </div>
  );
}
