"use client";
import Link from "@/components/Link";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useParams, usePathname, useRouter, useSearchParams } from "next/navigation";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { CompanyContext, type CompanyCtx } from "@/lib/company";
import type { Account, Branch, Company, CostCentre, FinancialYear } from "@/lib/types";
import { disabledSet, locate, visibleModules } from "@/lib/modules";
import { setDisplaySettings, todayIso, type DisplaySettings } from "@/lib/format";
import { useI18n } from "@/lib/i18n";
import { Alert, Loading } from "@/components/ui";
import { NotificationBell } from "@/components/NotificationBell";
import { CommandPalette, type CommandEntry } from "@/components/CommandPalette";
import { UserMenu } from "@/components/UserMenu";

const COLLAPSED_KEY = "vornlo-sidebar-collapsed";
const CLOSED_GROUPS_KEY = "vornlo-nav-closed";

function readClosedGroups(): string[] {
  try { const v = JSON.parse(localStorage.getItem(CLOSED_GROUPS_KEY) ?? "[]"); return Array.isArray(v) ? v.filter((x) => typeof x === "string") : []; }
  catch { return []; }
}

export default function CompanyLayout({ children }: { children: React.ReactNode }) {
  const { companyId } = useParams<{ companyId: string }>();
  const { me, ready, logout } = useAuth();
  const { t, setCompanyLanguage } = useI18n();
  const router = useRouter();
  const pathname = usePathname();
  const searchParams = useSearchParams();
  const [ctx, setCtx] = useState<CompanyCtx | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [menuOpen, setMenuOpen] = useState(false);
  const [opened, setOpened] = useState(0);
  const typed = useRef(false);
  const [collapsed, setCollapsed] = useState(false);
  const [closedGroups, setClosedGroups] = useState<string[]>([]);
  const [filter, setFilter] = useState("");
  const [financialYears, setFinancialYears] = useState<FinancialYear[]>([]);
  const [activeYearId, setActiveYearIdState] = useState<string | null>(null);
  const [activeBranchId, setActiveBranchIdState] = useState<string | null>(null);

  const membership = me?.companies.find((c) => c.id === companyId);
  const base = `/api/v1/companies/${companyId}`;

  const setActiveYearId = useCallback((id: string) => {
    setActiveYearIdState(id);
    try { localStorage.setItem(`vornlo-fy-${companyId}`, id); } catch { /* ignore */ }
  }, [companyId]);

  const setActiveBranchId = useCallback((id: string | null) => {
    const clean = id || null;
    setActiveBranchIdState(clean);
    try {
      if (clean) localStorage.setItem(`vornlo-branch-${companyId}`, clean);
      else localStorage.removeItem(`vornlo-branch-${companyId}`);
    } catch { /* ignore */ }
  }, [companyId]);

  const load = useCallback(async () => {
    if (!membership) return;
    try {
      const has = (p: string) => membership.permissions.includes(p);
      const [company, branches, accounts, costCentres, display] = await Promise.all([
        api<Company>(base),
        api<Branch[]>(`${base}/branches`),
        has("accounts.view") ? api<Account[]>(`${base}/accounts`) : Promise.resolve([] as Account[]),
        has("accounts.view") ? api<CostCentre[]>(`${base}/cost-centres`) : Promise.resolve([] as CostCentre[]),
        // Display settings; the built-in Indian defaults are used when they cannot be read.
        has("company.view") ? api<DisplaySettings & { language?: string }>(`${base}/admin/localization`).catch(() => null) : Promise.resolve(null),
      ]);
      setDisplaySettings(display);
      setCompanyLanguage(display?.language ?? "en");
      try {
        const storedBranch = localStorage.getItem(`vornlo-branch-${companyId}`);
        setActiveBranchIdState(storedBranch && branches.some((b) => b.id === storedBranch) ? storedBranch : null);
      } catch { setActiveBranchIdState(null); }
      setCtx({
        id: companyId, company, membership, branches, accounts, costCentres,
        financialYears: [], activeYear: null, setActiveYearId, activeBranchId: null, setActiveBranchId,
        has, base, path: `/c/${companyId}`, reloadMasters: load,
      });
    } catch (e) { setError(e instanceof Error ? e.message : ""); }
  }, [base, companyId, membership, setCompanyLanguage, setActiveYearId, setActiveBranchId]);

  // Financial years for the top-bar selector. It is context only;
  // every posting is still dated and validated against open periods by the API.
  useEffect(() => {
    if (!membership?.permissions.includes("company.view")) { setFinancialYears([]); setActiveYearIdState(null); return; }
    let live = true;
    api<FinancialYear[]>(`${base}/financial-years`).then((ys) => {
      if (!live) return;
      setFinancialYears(ys);
      const today = todayIso();
      let stored: string | null = null;
      try { stored = localStorage.getItem(`vornlo-fy-${companyId}`); } catch { /* ignore */ }
      const chosen = ys.find((y) => y.id === stored) ?? ys.find((y) => y.startDate <= today && today <= y.endDate) ?? ys[0] ?? null;
      setActiveYearIdState(chosen?.id ?? null);
    }).catch(() => { if (live) { setFinancialYears([]); setActiveYearIdState(null); } });
    return () => { live = false; };
  }, [base, companyId, membership]);

  useEffect(() => { if (ready && !me) router.replace("/login"); }, [ready, me, router]);
  useEffect(() => { void load(); }, [load]);
  useEffect(() => { setMenuOpen(false); typed.current = false; }, [pathname]);
  useEffect(() => {
    setCollapsed(localStorage.getItem(COLLAPSED_KEY) === "1");
    setClosedGroups(readClosedGroups());
  }, []);

  const year = useMemo(() => financialYears.find((y) => y.id === activeYearId) ?? financialYears[0] ?? null, [financialYears, activeYearId]);
  const fullCtx = useMemo<CompanyCtx | null>(
    () => (ctx ? { ...ctx, financialYears, activeYear: year, setActiveYearId, activeBranchId, setActiveBranchId } : null),
    [ctx, financialYears, year, setActiveYearId, activeBranchId, setActiveBranchId]
  );

  const modules = useMemo(
    () => (membership ? visibleModules((p) => membership.permissions.includes(p), disabledSet(ctx?.company.disabledModules)) : []),
    [membership, ctx]
  );

  // The menu entry of the page that is open opens that page again, with what other people have changed meanwhile. What has been typed into it is not thrown away.
  const openAgain = (e: React.MouseEvent, href: string) => {
    if (pathname !== `/c/${companyId}/${href.split("?")[0]}` || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    setMenuOpen(false);
    if (!typed.current) setOpened((n) => n + 1);
  };
  // A filter is chosen again quickly, and what was typed into a dialog went with it.
  const onTyped = (e: React.FormEvent) => { if (!(e.target as Element).closest(".filters, .toolbar, dialog")) typed.current = true; };
  const toggleCollapsed = () => {
    setCollapsed((c) => { localStorage.setItem(COLLAPSED_KEY, c ? "0" : "1"); return !c; });
  };
  const toggleGroup = (code: string) => {
    setClosedGroups((g) => {
      const next = g.includes(code) ? g.filter((x) => x !== code) : [...g, code];
      localStorage.setItem(CLOSED_GROUPS_KEY, JSON.stringify(next));
      return next;
    });
  };

  if (!ready || !me) return <Loading />;
  if (!membership) return <main className="content"><Alert>{t("You do not have access to this company.")} <Link href="/companies">{t("Choose another company")}</Link></Alert></main>;
  if (error !== null) return <main className="content"><Alert>{error || t("Failed to load company.")} <button type="button" className="btn btn-secondary" onClick={() => { setError(null); void load(); }}>{t("Retry")}</button></Alert></main>;
  if (!fullCtx) return <Loading label={t("Loading company…")} />;

  const current = pathname.replace(`/c/${companyId}/`, "");
  const here = locate(current);
  const q = filter.trim().toLowerCase();
  const navEntries: CommandEntry[] = modules.flatMap((m) => m.sections.flatMap((s) =>
    s.items.filter((i) => !i.alias).map((i) => ({ id: `nav-${i.href}`, section: t(m.name), label: t(i.label), href: i.href, perm: i.perm,
      keywords: `${m.code} ${s.num} ${s.label} ${t(s.label)} ${i.label} ${i.keywords ?? ""}` }))
  ));

  return (
    <CompanyContext.Provider value={fullCtx}>
      <div className={`shell ${collapsed ? "shell-collapsed" : ""}`}>
        <a className="skip-link" href="#main">{t("Skip to content")}</a>
        {menuOpen && <div className="scrim" onClick={() => setMenuOpen(false)} />}
        <aside className={`sidebar ${menuOpen ? "open" : ""}`} aria-label={t("Main navigation")}>
          <div className="brand">
            <span className="brand-mark">V</span><span className="brand-name">Vornlo</span>
            <button className="icon-btn sidebar-collapse hide-sm" onClick={toggleCollapsed}
              aria-label={t(collapsed ? "Expand sidebar" : "Collapse sidebar")} aria-pressed={collapsed} title={t(collapsed ? "Expand sidebar" : "Collapse sidebar")}>
              {collapsed ? "»" : "«"}
            </button>
          </div>
          <div className="nav-filter">
            <label className="sr-only" htmlFor="nav-filter">{t("Filter menu")}</label>
            <input id="nav-filter" type="search" placeholder={t("Filter menu…")} value={filter} onChange={(e) => setFilter(e.target.value)} autoComplete="off" />
          </div>
          <nav className="nav">
            {modules.map((m) => {
              const match = (i: { label: string; keywords?: string }, sectionLabel: string) =>
                `${i.label} ${t(i.label)} ${sectionLabel} ${t(sectionLabel)} ${m.name} ${t(m.name)} ${m.code} ${i.keywords ?? ""}`.toLowerCase().includes(q);
              const sections = m.sections
                .map((s) => ({ ...s, items: q ? s.items.filter((i) => match(i, s.label)) : s.items }))
                .filter((s) => s.items.length > 0 || (!q && !collapsed && (s.planned?.length ?? 0) > 0));
              if (!sections.some((s) => s.items.length > 0)) return null;
              const open = q !== "" || collapsed || !closedGroups.includes(m.code) || here?.module.code === m.code;
              const groupId = `nav-group-${m.code.replace(/\W/g, "")}`;
              return (
                <div key={m.code} className="nav-group">
                  <button type="button" className="nav-section" aria-expanded={open} aria-controls={groupId} onClick={() => toggleGroup(m.code)}>
                    <span className="nav-code" aria-hidden>{m.code}</span><span className="nav-section-name">{t(m.name)}</span>
                    <span className="nav-caret" aria-hidden>{open ? "▾" : "▸"}</span>
                  </button>
                  {open && (
                    <div id={groupId}>
                      {sections.map((s) => (
                        <div key={s.num || "overview"} className={s.num && s.items.length !== 1 ? "nav-sub" : undefined}>
                          {s.num && !collapsed && s.items.length !== 1 && (
                            <div className={`nav-sub-title ${s.items.length === 0 ? "nav-sub-planned" : ""}`}>
                              {t(s.label)}
                              {s.items.length === 0 && <span className="nav-planned-tag">{t("Planned")}</span>}
                            </div>
                          )}
                          {s.items.map((i) => {
                            const reportCat = current === "reports" ? searchParams.get("cat") : null;
                            const active = reportCat ? i.href === `reports?cat=${reportCat}` : here?.item === i;
                            return (
                              <Link key={i.href} href={`/c/${companyId}/${i.href}`} className={active ? "active" : ""} onClick={(e) => openAgain(e, i.href)}
                                aria-current={active ? "page" : undefined} title={collapsed ? t(i.label) : undefined}>
                                <span aria-hidden className="nav-icon">{i.icon}</span><span className="nav-label">{t(i.label)}</span>
                              </Link>
                            );
                          })}
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              );
            })}
            {q && !modules.some((m) => m.sections.some((s) => s.items.some((i) => `${i.label} ${t(i.label)} ${s.label} ${t(s.label)} ${m.name} ${t(m.name)} ${m.code} ${i.keywords ?? ""}`.toLowerCase().includes(q)))) && (
              <p className="muted small" style={{ padding: "8px 10px" }}>{t("No menu items match “{filter}”.", { filter })}</p>
            )}
          </nav>
        </aside>
        <div className="main">
          <header className="topbar">
            <button className="icon-btn menu-toggle" onClick={() => setMenuOpen(true)} aria-label={t("Open menu")}>☰</button>
            <div className="company-switch">
              <label className="sr-only" htmlFor="company-select">{t("Company")}</label>
              <select id="company-select" dir="auto" value={companyId} onChange={(e) => router.push(`/c/${e.target.value}/dashboard`)}>
                {me.companies.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
              </select>
            </div>
            {year && (
              financialYears.length > 1 ? (
                <select id="fy-select" aria-label={t("Financial year")} className={`context-chip context-select hide-sm ${year.status === "Closed" ? "context-chip-warn" : ""}`}
                  value={year.id} onChange={(e) => setActiveYearId(e.target.value)}
                  title={t("Financial year {from} to {to}", { from: year.startDate, to: year.endDate })}>
                  {financialYears.map((y) => <option key={y.id} value={y.id}>{t("FY")} {y.code}{y.status === "Closed" ? ` · ${t("closed")}` : ""}</option>)}
                </select>
              ) : (
                <span className={`context-chip hide-sm ${year.status === "Closed" ? "context-chip-warn" : ""}`} title={t("Financial year {from} to {to}", { from: year.startDate, to: year.endDate })}>
                  {t("FY")} {year.code}{year.status === "Closed" ? ` · ${t("closed")}` : ""}
                </span>
              )
            )}
            {fullCtx.branches.length > 1 && (
              <select id="branch-select" aria-label={t("Branch")} className="context-chip context-select hide-md"
                value={activeBranchId ?? ""} onChange={(e) => setActiveBranchId(e.target.value || null)}>
                <option value="">{fullCtx.membership.allBranches ? t("All branches") : t("My branches")}</option>
                {fullCtx.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
              </select>
            )}
            <div className="spacer" />
            <Link href={`/c/${companyId}/modules`} className="icon-btn hide-sm" aria-label={t("All modules")} title={t("All modules")}>▦</Link>
            <CommandPalette navItems={navEntries} />
            <NotificationBell />
            <UserMenu name={me.user.fullName} onSignOut={() => void logout()} />
          </header>
          {here && here.item.href !== "dashboard" && (
            <nav className="breadcrumbs" aria-label={t("Breadcrumb")}>
              <ol>
                <li><Link href={`/c/${companyId}/dashboard`}>{fullCtx.company.name}</Link></li>
                <li><Link href={`/c/${companyId}/modules#${here.module.code.replace(/\W/g, "")}`}>{t(here.module.name)}</Link></li>
                {here.section.num && here.section.items.length > 1 && <li><span>{t(here.section.label)}</span></li>}
                <li>{current === here.item.href ? <span aria-current="page">{t(here.item.label)}</span> : <Link href={`/c/${companyId}/${here.item.href}`}>{t(here.item.label)}</Link>}</li>
                {current !== here.item.href && <li><span aria-current="page">{current.endsWith("/new") ? t("New") : t("Details")}</span></li>}
              </ol>
            </nav>
          )}
          <main className="content" id="main" key={opened} onInput={onTyped}>{children}</main>
        </div>
      </div>
    </CompanyContext.Provider>
  );
}
