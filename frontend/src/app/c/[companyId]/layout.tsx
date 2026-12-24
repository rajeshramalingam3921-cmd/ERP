"use client";
import Link from "@/components/Link";
import { useCallback, useEffect, useMemo, useState } from "react";
import { useParams, usePathname, useRouter } from "next/navigation";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { CompanyContext, type CompanyCtx } from "@/lib/company";
import type { Account, Branch, Company, CostCentre, FinancialYear } from "@/lib/types";
import { disabledSet, locate, visibleModules } from "@/lib/modules";
import { setDisplaySettings, type DisplaySettings } from "@/lib/format";
import { LanguageSelect, useI18n } from "@/lib/i18n";
import { Alert, Loading } from "@/components/ui";
import { NotificationBell } from "@/components/NotificationBell";
import { CommandPalette, type CommandEntry } from "@/components/CommandPalette";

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
  const [ctx, setCtx] = useState<CompanyCtx | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [menuOpen, setMenuOpen] = useState(false);
  const [collapsed, setCollapsed] = useState(false);
  const [closedGroups, setClosedGroups] = useState<string[]>([]);
  const [filter, setFilter] = useState("");
  const [theme, setTheme] = useState<string>("system");
  const [year, setYear] = useState<FinancialYear | null>(null);

  const membership = me?.companies.find((c) => c.id === companyId);
  const base = `/api/v1/companies/${companyId}`;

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
      setCtx({ id: companyId, company, membership, branches, accounts, costCentres, has, base, path: `/c/${companyId}`, reloadMasters: load });
    } catch (e) { setError(e instanceof Error ? e.message : ""); }
  }, [base, companyId, membership, setCompanyLanguage]);

  // The financial year shown in the top bar is the one that contains today. It is context only;
  // every posting is still dated and validated against open periods by the API.
  useEffect(() => {
    if (!membership?.permissions.includes("company.view")) { setYear(null); return; }
    let live = true;
    api<FinancialYear[]>(`${base}/financial-years`).then((ys) => {
      const today = new Date().toISOString().slice(0, 10);
      if (live) setYear(ys.find((y) => y.startDate <= today && today <= y.endDate) ?? null);
    }).catch(() => { if (live) setYear(null); });
    return () => { live = false; };
  }, [base, membership]);

  useEffect(() => { if (ready && !me) router.replace("/login"); }, [ready, me, router]);
  useEffect(() => { void load(); }, [load]);
  useEffect(() => { setMenuOpen(false); }, [pathname]);
  useEffect(() => {
    setTheme(localStorage.getItem("rajex-theme") ?? "system");
    setCollapsed(localStorage.getItem(COLLAPSED_KEY) === "1");
    setClosedGroups(readClosedGroups());
  }, []);

  const modules = useMemo(
    () => (membership ? visibleModules((p) => membership.permissions.includes(p), disabledSet(ctx?.company.disabledModules)) : []),
    [membership, ctx]
  );

  const changeTheme = (t: string) => {
    setTheme(t);
    if (t === "system") { localStorage.removeItem("rajex-theme"); delete document.documentElement.dataset.theme; }
    else { localStorage.setItem("rajex-theme", t); document.documentElement.dataset.theme = t; }
  };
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
  if (error !== null) return <main className="content"><Alert>{error || t("Failed to load company.")}</Alert></main>;
  if (!ctx) return <Loading label={t("Loading company…")} />;

  const current = pathname.replace(`/c/${companyId}/`, "");
  const here = locate(current);
  const q = filter.trim().toLowerCase();
  const navEntries: CommandEntry[] = modules.flatMap((m) => m.sections.flatMap((s) =>
    s.items.filter((i) => !i.alias).map((i) => ({ id: `nav-${i.href}`, section: t(m.name), label: t(i.label), href: i.href, perm: i.perm,
      keywords: `${m.code} ${s.num} ${s.label} ${t(s.label)} ${i.label} ${i.keywords ?? ""}` }))
  ));

  return (
    <CompanyContext.Provider value={ctx}>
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
                            const active = here?.item === i;
                            return (
                              <Link key={i.href} href={`/c/${companyId}/${i.href}`} className={active ? "active" : ""}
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
              <select id="company-select" value={companyId} onChange={(e) => router.push(`/c/${e.target.value}/dashboard`)}>
                {me.companies.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
              </select>
            </div>
            {year && (
              <span className={`context-chip hide-sm ${year.status === "Closed" ? "context-chip-warn" : ""}`} title={t("Financial year {from} to {to}", { from: year.startDate, to: year.endDate })}>
                {t("FY")} {year.code}{year.status === "Closed" ? ` · ${t("closed")}` : ""}
              </span>
            )}
            <div className="spacer" />
            <Link href={`/c/${companyId}/modules`} className="icon-btn hide-sm" aria-label={t("All modules")} title={t("All modules")}>▦</Link>
            <CommandPalette navItems={navEntries} />
            <NotificationBell />
            <LanguageSelect className="hide-sm" />
            <label className="sr-only" htmlFor="theme-select">{t("Theme")}</label>
            <select id="theme-select" className="hide-sm" style={{ width: "auto" }} value={theme} onChange={(e) => changeTheme(e.target.value)}>
              <option value="system">{t("System theme")}</option><option value="light">{t("Light")}</option><option value="dark">{t("Dark")}</option>
            </select>
            <Link className="muted hide-sm topbar-user" href="/account" title={t("Account and signed-in devices")}>{me.user.fullName}</Link>
            <button className="btn btn-ghost" onClick={() => void logout()}>{t("Sign out")}</button>
          </header>
          {here && here.item.href !== "dashboard" && (
            <nav className="breadcrumbs" aria-label={t("Breadcrumb")}>
              <ol>
                <li><Link href={`/c/${companyId}/dashboard`}>{ctx.company.name}</Link></li>
                <li><Link href={`/c/${companyId}/modules#${here.module.code.replace(/\W/g, "")}`}>{t(here.module.name)}</Link></li>
                {here.section.num && here.section.items.length > 1 && <li><span>{t(here.section.label)}</span></li>}
                <li>{current === here.item.href ? <span aria-current="page">{t(here.item.label)}</span> : <Link href={`/c/${companyId}/${here.item.href}`}>{t(here.item.label)}</Link>}</li>
                {current !== here.item.href && <li><span aria-current="page">{current.endsWith("/new") ? t("New") : t("Details")}</span></li>}
              </ol>
            </nav>
          )}
          <main className="content" id="main">{children}</main>
        </div>
      </div>
    </CompanyContext.Provider>
  );
}
