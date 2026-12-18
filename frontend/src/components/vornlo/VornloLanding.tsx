"use client";
import Image from "next/image";
import Link from "next/link";
import { useState } from "react";
import vornloLogo from "@/assets/vornlo-logo.png";
import { useAuth } from "@/lib/auth";
import { submitDemoRequest, type DemoRequestOutcome } from "@/lib/demoRequest";
import s from "./vornlo.module.css";

const SOLUTIONS = [
  {
    icon: "▦",
    title: "Production management",
    copy: "Plan multi-level BOMs, release shop-floor work orders, track WIP accounting and keep every line moving.",
  },
  {
    icon: "◷",
    title: "Planning & MRP scheduling",
    copy: "Explode demand across open sales orders, reorder levels and raw-material supply to eliminate shortages.",
  },
  {
    icon: "⬡",
    title: "Inventory & materials",
    copy: "Multi-warehouse bins, FIFO/weighted-average valuation, batch/expiry tracking, serials and stock transfers.",
  },
  {
    icon: "◇",
    title: "Quality management",
    copy: "Enforce inspection checkpoints, batch traceability, non-conformance holds and corrective actions end to end.",
  },
  {
    icon: "⇄",
    title: "Supply chain & job work",
    copy: "Connect requisitions, supplier quotations, 3-way matched PO/GRN billing, landed costs and subcontracting (ITC-04).",
  },
  {
    icon: "⌁",
    title: "Finance, GST & costing",
    copy: "Double-entry GL, cost-centre & project P&L, multi-currency forex, GST/TDS compliance and group consolidation.",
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
    tag: "DISTRIBUTION",
    title: "Multi-Branch Enterprises",
    copy: "Inter-branch transfers, tiered price lists, retail POS billing and multi-company financial consolidation.",
  },
];

const FOCUS_OPTIONS = [
  "Manufacturing ERP (Full Suite)",
  "Production Management & MRP",
  "Inventory & Warehouse Management",
  "Quality Management (QMS)",
  "Supply Chain & Job Work",
  "Finance, GST & Costing",
  "AI & Operational Automation",
];

export function VornloLanding() {
  const { me, ready } = useAuth();
  const [menuOpen, setMenuOpen] = useState(false);

  const [fullName, setFullName] = useState("");
  const [workEmail, setWorkEmail] = useState("");
  const [companyName, setCompanyName] = useState("");
  const [focusArea, setFocusArea] = useState(FOCUS_OPTIONS[0]);
  const [notes, setNotes] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [outcome, setOutcome] = useState<DemoRequestOutcome | null>(null);

  const workspaceHref = ready && me
    ? me.companies.length === 1
      ? `/c/${me.companies[0].id}/dashboard`
      : "/companies"
    : null;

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
          <a href="#solutions" onClick={() => setMenuOpen(false)}>Solutions</a>
          <a href="#platform" onClick={() => setMenuOpen(false)}>Platform</a>
          <a href="#industries" onClick={() => setMenuOpen(false)}>Industries</a>
          <a href="#insights" onClick={() => setMenuOpen(false)}>AI &amp; Automation</a>
          <a href="#request-demo" onClick={() => setMenuOpen(false)}>Request a Demo</a>
          <div className={s.mobileNavActions}>
            {workspaceHref ? (
              <Link className={`${s.button} ${s.buttonGold} ${s.buttonSmall}`} href={workspaceHref} onClick={() => setMenuOpen(false)}>
                Open workspace →
              </Link>
            ) : (
              <Link className={`${s.button} ${s.buttonOutline} ${s.buttonSmall}`} href="/login" onClick={() => setMenuOpen(false)}>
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
            Request a demo <span aria-hidden="true">↗</span>
          </a>
        </div>
      </header>

      <main>
        {/* Hero — Manufacturing ERP */}
        <section className={s.hero} id="company">
          <div className={s.heroGrid} aria-hidden="true" />
          <div className={s.heroContent}>
            <div className={s.eyebrow}>
              <span className={s.eyebrowLine} /> MANUFACTURING ERP PLATFORM
            </div>
            <h1>
              Make every<br />operation <span>smarter.</span>
            </h1>
            <p className={s.heroCopy}>
              One connected platform for manufacturing, production planning, inventory, quality, supply chain and
              finance — engineered with intelligent automation.
            </p>
            <div className={s.heroActions}>
              <a className={`${s.button} ${s.buttonGold}`} href="#request-demo">
                Book a product demo <span aria-hidden="true">→</span>
              </a>
              <Link className={`${s.button} ${s.buttonGlass}`} href={workspaceHref ?? "/login"}>
                <span className={s.play} aria-hidden="true">▶</span> {workspaceHref ? "Open ERP workspace" : "Sign in to workspace"}
              </Link>
            </div>
            <div className={s.heroProof}>
              <div className={s.heroProofItem}>
                <span className={s.proofIcon} aria-hidden="true">✦</span>
                <span>
                  <b>AI-assisted</b>
                  <small>decision-making</small>
                </span>
              </div>
              <div className={s.heroProofItem}>
                <span className={s.proofIcon} aria-hidden="true">▥</span>
                <span>
                  <b>Connected</b>
                  <small>factory operations</small>
                </span>
              </div>
              <div className={s.heroProofItem}>
                <span className={s.proofIcon} aria-hidden="true">◎</span>
                <span>
                  <b>Built to scale</b>
                  <small>across plants &amp; companies</small>
                </span>
              </div>
            </div>
          </div>

          <div className={s.floatingPanel} aria-label="Illustrative VORNLO manufacturing dashboard">
            <div className={s.panelTop}>
              <Image src={vornloLogo} alt="" className={s.miniLogo} aria-hidden="true" unoptimized />
              <div>
                <b>VORNLO</b>
                <small>OPERATIONS COMMAND</small>
              </div>
              <span className={s.live}>
                <i className={s.liveDot} /> LIVE VIEW
              </span>
            </div>
            <div className={s.metrics}>
              <div className={s.metric}>
                <small>Production output</small>
                <strong>98.4%</strong>
                <span className={s.up}>↗ On target</span>
              </div>
              <div className={s.metric}>
                <small>Equipment efficiency</small>
                <strong>91.2%</strong>
                <span className={s.up}>↗ +8.6%</span>
              </div>
              <div className={s.metric}>
                <small>Quality pass rate</small>
                <strong>99.6%</strong>
                <span className={s.up}>↗ Stable</span>
              </div>
            </div>
            <div className={s.chartWrap}>
              <div className={s.chartLabel}>
                <span>Production performance</span>
                <small>LAST 7 DAYS</small>
              </div>
              <svg viewBox="0 0 420 100" className={s.chart} role="img" aria-label="Illustrative upward production performance chart">
                <defs>
                  <linearGradient id="vornloChartFill" x1="0" x2="0" y1="0" y2="1">
                    <stop offset="0" stopColor="#35c9ff" stopOpacity="0.35" />
                    <stop offset="1" stopColor="#35c9ff" stopOpacity="0" />
                  </linearGradient>
                </defs>
                <path
                  d="M0 82 L48 68 L95 73 L142 44 L190 56 L237 31 L284 41 L332 15 L378 23 L420 5 L420 100 L0 100Z"
                  fill="url(#vornloChartFill)"
                />
                <path
                  d="M0 82 L48 68 L95 73 L142 44 L190 56 L237 31 L284 41 L332 15 L378 23 L420 5"
                  fill="none"
                  stroke="#39c8ff"
                  strokeWidth="3"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                />
              </svg>
            </div>
            <div className={s.panelFoot}>
              <span className={s.panelFootConnected}>● Plant systems connected</span>
              <span>Illustrative telemetry</span>
            </div>
          </div>

          <div className={s.heroBottomline}>
            <span>ENGINEERED FOR THE FACTORY FLOOR. DESIGNED FOR THE BOARDROOM.</span>
            <span>
              ERP <b>·</b> AI <b>·</b> MES <b>·</b> SCM <b>·</b> QMS
            </span>
          </div>
        </section>

        {/* Trust strip */}
        <section className={s.trustStrip} aria-label="Core ERP pillars">
          <span className={s.trustLead}>ONE PLATFORM. EVERY PROCESS.</span>
          <div className={s.trustItems}>
            <span>PRODUCTION</span>
            <span>PLANNING</span>
            <span>INVENTORY</span>
            <span>QUALITY</span>
            <span>SUPPLY CHAIN</span>
            <span>FINANCE</span>
          </div>
        </section>

        {/* Solutions & Core Modules */}
        <section className={`${s.section} ${s.solutionsSection}`} id="solutions">
          <div className={s.sectionIntro}>
            <div className={`${s.eyebrow} ${s.eyebrowLight}`}>
              <span className={s.eyebrowLine} /> THE VORNLO PLATFORM
            </div>
            <h2>
              From shop floor<br />to <span>smart factory.</span>
            </h2>
            <p>
              Bring your people, production lines, inventory, quality controls and financial ledgers together. Make
              faster decisions with one auditable view of your manufacturing business.
            </p>
            <a className={s.textLink} href="#request-demo">
              Explore all solutions <span aria-hidden="true">→</span>
            </a>
          </div>
          <div className={s.solutionGrid} id="platform">
            {SOLUTIONS.map((item) => (
              <article key={item.title} className={s.solutionCard}>
                <span className={s.cardIcon} aria-hidden="true">{item.icon}</span>
                <h3>{item.title}</h3>
                <p>{item.copy}</p>
                <span className={s.cardArrow} aria-hidden="true">↗</span>
              </article>
            ))}
          </div>
        </section>

        {/* Industries */}
        <section className={s.industriesSection} id="industries">
          <div className={s.industriesHead}>
            <div>
              <div className={`${s.eyebrow} ${s.eyebrowLight}`}>
                <span className={s.eyebrowLine} /> BUILT FOR REAL PLANTS
              </div>
              <h2>
                Tailored for modern <span>manufacturing sectors.</span>
              </h2>
            </div>
            <p>
              Whether you run discrete assembly lines, subcontracted job work or batch-controlled warehouses, VORNLO
              scales across branches and legal entities.
            </p>
          </div>
          <div className={s.industryGrid}>
            {INDUSTRIES.map((ind) => (
              <article key={ind.title} className={s.industryCard}>
                <span className={s.industryTag}>{ind.tag}</span>
                <h3>{ind.title}</h3>
                <p>{ind.copy}</p>
              </article>
            ))}
          </div>
        </section>

        {/* AI & Automation */}
        <section className={s.aiBand} id="insights">
          <div className={s.aiOrb} aria-hidden="true">
            <span>V</span>
            <i />
            <i className={s.aiOrbRing2} />
          </div>
          <div>
            <div className={s.eyebrow}>
              <span className={s.eyebrowLine} /> AI &amp; AUTOMATION
            </div>
            <h2>
              Less guesswork.<br />
              <span>More forward motion.</span>
            </h2>
            <p>
              Turn shop-floor, inventory and ledger data into actionable signals for plant managers and finance leaders
              — with automated MRP shortages, approval workflows and reconciliation controls.
            </p>
          </div>
          <div className={s.aiPoints}>
            <div className={s.aiPoint}>
              <b>01</b>
              <span>Spot production &amp; material bottlenecks sooner</span>
            </div>
            <div className={s.aiPoint}>
              <b>02</b>
              <span>Automate MRP planning, costing and tax compliance</span>
            </div>
            <div className={s.aiPoint}>
              <b>03</b>
              <span>See plant, branch and group performance in context</span>
            </div>
          </div>
        </section>

        {/* Request a Demo */}
        <section className={s.demoSection} id="request-demo">
          <div className={s.demoIntro}>
            <div className={`${s.eyebrow} ${s.eyebrowLight}`}>
              <span className={s.eyebrowLine} /> REQUEST A DEMO
            </div>
            <h2>
              Build a more connected<br />
              <span>manufacturing business.</span>
            </h2>
            <p>
              See how VORNLO Manufacturing ERP fits your BOMs, warehouses, quality gates, GST/finance compliance and
              multi-plant growth plans.
            </p>
            <ul className={s.demoBullets}>
              <li>
                <span className={s.demoCheck} aria-hidden="true">✓</span> Live walkthrough of Production, MRP, Inventory &amp; Finance
              </li>
              <li>
                <span className={s.demoCheck} aria-hidden="true">✓</span> Tailored to your industry, plants and migration timeline
              </li>
              <li>
                <span className={s.demoCheck} aria-hidden="true">✓</span> Deployment options for cloud or private self-hosted servers
              </li>
            </ul>
          </div>

          <div className={s.demoCard}>
            <form onSubmit={onSubmitDemo} noValidate>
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
        <Link className={s.brand} href="/">
          <span className={s.brandLogoWrap}>
            <Image src={vornloLogo} alt="VORNLO logo" className={s.brandLogoImg} unoptimized priority />
          </span>
          <span className={s.brandWord}>
            VORNLO<span className={s.reg}>®</span>
          </span>
        </Link>
        <p>Manufacturing technologies for a smarter tomorrow.</p>
        <div className={s.footerLinks}>
          <a href="#solutions">Solutions</a>
          <a href="#platform">Platform</a>
          <a href="#industries">Industries</a>
          <a href="#insights">AI &amp; Automation</a>
          <Link href="/login">Sign in</Link>
          <a href="#request-demo">Request a demo</a>
        </div>
        <small>© {year} VORNLO Manufacturing Technologies. All rights reserved.</small>
      </footer>
    </div>
  );
}
