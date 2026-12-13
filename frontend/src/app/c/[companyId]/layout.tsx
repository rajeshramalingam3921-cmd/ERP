"use client";
import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import { useParams, usePathname, useRouter } from "next/navigation";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { CompanyContext, type CompanyCtx } from "@/lib/company";
import type { Account, Branch, Company, CostCentre } from "@/lib/types";
import { Alert, Loading } from "@/components/ui";
import { NotificationBell } from "@/components/NotificationBell";
import { CommandPalette, type CommandEntry } from "@/components/CommandPalette";

type NavItem = { href: string; label: string; icon: string; perm?: string | string[] };
const NAV: { section: string; items: NavItem[] }[] = [
  { section: "Overview", items: [{ href: "dashboard", label: "Dashboard", icon: "◧" }, { href: "notifications", label: "Notifications", icon: "◔" }] },
  { section: "Accounting", items: [
    { href: "journals", label: "Journals", icon: "≡", perm: "journal.view" },
    { href: "accounts", label: "Chart of accounts", icon: "⊞", perm: "accounts.view" },
    { href: "budgets", label: "Budgets", icon: "◫", perm: "budget.view" },
    { href: "year-end", label: "Year-end closing", icon: "⊣", perm: ["fy.manage", "journal.approve"] },
    { href: "bank", label: "Bank reconciliation", icon: "⇌", perm: "bank.view" },
    { href: "contra-vouchers", label: "Contra vouchers", icon: "⇆", perm: ["payments.create", "payments.approve", "bank.view"] },
    { href: "currencies", label: "Multi-currency & Forex", icon: "¤", perm: "company.view" },
  ] },
  { section: "Purchasing", items: [
    { href: "suppliers", label: "Suppliers", icon: "⌂", perm: "suppliers.view" },
    { href: "purchase-requisitions", label: "Requisitions", icon: "✎", perm: "purchase.view" },
    { href: "supplier-quotations", label: "Supplier quotations", icon: "✉", perm: "purchase.view" },
    { href: "purchase-orders", label: "Purchase orders", icon: "▣", perm: "purchase.view" },
    { href: "goods-receipts", label: "Goods receipts", icon: "⇲", perm: "purchase.view" },
    { href: "supplier-invoices", label: "Supplier invoices", icon: "▢", perm: "purchase.view" },
    { href: "supplier-payments", label: "Supplier payments", icon: "⇱", perm: "purchase.view" },
    { href: "supplier-debit-notes", label: "Debit notes & returns", icon: "±", perm: "purchase.view" },
  ] },
  { section: "Sales", items: [
    { href: "pos", label: "Retail POS", icon: "▤", perm: ["sales.invoice", "receipts.create"] },
    { href: "crm", label: "CRM leads", icon: "★", perm: "sales.view" },
    { href: "service-tickets", label: "Service & AMC", icon: "⚒", perm: "sales.view" },
    { href: "customers", label: "Customers", icon: "☺", perm: "customers.view" },
    { href: "price-lists", label: "Price lists", icon: "₹", perm: ["sales.view", "purchase.view"] },
    { href: "quotations", label: "Quotations", icon: "✉", perm: "sales.view" },
    { href: "sales-orders", label: "Sales orders", icon: "▣", perm: "sales.view" },
    { href: "deliveries", label: "Deliveries", icon: "⇱", perm: "sales.view" },
    { href: "sales-invoices", label: "Sales invoices", icon: "▢", perm: "sales.view" },
    { href: "customer-receipts", label: "Receipts", icon: "⇲", perm: "sales.view" },
    { href: "customer-notes", label: "Credit & debit notes", icon: "±", perm: "sales.view" },
    { href: "customer-refunds", label: "Refunds", icon: "↩", perm: "sales.view" },
  ] },
  { section: "Inventory", items: [
    { href: "items", label: "Items & warehouses", icon: "▦", perm: "inventory.view" },
    { href: "warehouse-bins", label: "Warehouse bins", icon: "◰", perm: "inventory.view" },
    { href: "stock-adjustments", label: "Stock adjustments", icon: "±", perm: "inventory.view" },
    { href: "stock-transfers", label: "Stock transfers", icon: "⇄", perm: "inventory.view" },
    { href: "inventory/stock-summary", label: "Stock valuation", icon: "₹", perm: "inventory.view" },
    { href: "inventory/movements", label: "Movement ledger", icon: "▤", perm: "inventory.view" },
    { href: "inventory/availability", label: "Availability", icon: "◉", perm: "inventory.view" },
    { href: "inventory/slow-moving", label: "Slow-moving stock", icon: "⧗", perm: "inventory.view" },
    { href: "inventory/batch-expiry", label: "Batch expiry", icon: "⌛", perm: "inventory.view" },
    { href: "inventory/in-transit", label: "Goods in transit", icon: "⇢", perm: "inventory.view" },
    { href: "inventory/serials", label: "Serial numbers", icon: "#", perm: "inventory.view" },
    { href: "landed-costs", label: "Landed cost", icon: "⛟", perm: "inventory.view" },
  ] },
  { section: "Manufacturing", items: [
    { href: "boms", label: "Bills of materials", icon: "❖", perm: "inventory.view" },
    { href: "production-orders", label: "Production orders", icon: "⚙", perm: "inventory.view" },
    { href: "mrp", label: "MRP planning", icon: "∑", perm: "inventory.view" },
    { href: "job-work", label: "Job work & ITC-04", icon: "⇄", perm: "inventory.view" },
    { href: "projects", label: "Projects & costing", icon: "◫", perm: "reports.view" },
  ] },
  { section: "Tax", items: [
    { href: "tax", label: "Tax setup", icon: "%", perm: "tax.view" },
    { href: "tds-challans", label: "TDS challans", icon: "⇱", perm: ["tax.view", "tds.deposit"] },
    { href: "reports/tax", label: "GST & TDS reports", icon: "☰", perm: "tax.view" },
    { href: "reports/gst-compliance", label: "GST returns & 2B", icon: "✓", perm: "tax.view" },
  ] },
  { section: "People", items: [
    { href: "employees", label: "Employees", icon: "☻", perm: "hr.view" },
    { href: "attendance", label: "Leave & attendance", icon: "◷", perm: "hr.view" },
    { href: "payroll", label: "Payroll", icon: "₹", perm: "payroll.view" },
    { href: "provisions", label: "Provisions", icon: "Σ", perm: "payroll.view" },
    { href: "final-settlements", label: "Full & final", icon: "⇥", perm: "payroll.view" },
  ] },
  { section: "Fixed assets", items: [
    { href: "assets", label: "Assets", icon: "⌂", perm: "assets.view" },
    { href: "depreciation", label: "Depreciation", icon: "↘", perm: "assets.view" },
    { href: "reports/assets", label: "Asset reports", icon: "☰", perm: "assets.view" },
  ] },
  { section: "Reports", items: [
    { href: "reports/trial-balance", label: "Trial balance", icon: "⚖", perm: "reports.view" },
    { href: "reports/ledger", label: "General ledger", icon: "▤", perm: "reports.view" },
    { href: "reports/profit-and-loss", label: "Profit & loss", icon: "↗", perm: "reports.view" },
    { href: "reports/cost-centres", label: "Cost centre P&L", icon: "◎", perm: "reports.view" },
    { href: "reports/consolidation", label: "Group consolidation", icon: "⊞", perm: "reports.view" },
    { href: "reports/balance-sheet", label: "Balance sheet", icon: "▥", perm: "reports.view" },
    { href: "reports/cash-flow", label: "Cash flow", icon: "⇅", perm: "reports.view" },
    { href: "reports/budget-vs-actual", label: "Budget vs actual", icon: "◩", perm: "budget.view" },
    { href: "reports/supplier-aging", label: "Payables aging", icon: "⧗", perm: "purchase.view" },
    { href: "reports/supplier-ledger", label: "Supplier ledger", icon: "▤", perm: "purchase.view" },
    { href: "reports/grni", label: "Received not invoiced", icon: "⇄", perm: "purchase.view" },
    { href: "reports/po-variance", label: "PO variance", icon: "≠", perm: "purchase.view" },
    { href: "reports/customer-aging", label: "Receivables aging", icon: "⧗", perm: "sales.view" },
    { href: "reports/customer-ledger", label: "Customer ledger", icon: "▤", perm: "sales.view" },
    { href: "reports/sales-register", label: "Sales register", icon: "☰", perm: "sales.view" },
    { href: "reports/pending-orders", label: "Pending orders", icon: "⧖", perm: "sales.view" },
    { href: "reports/interest-calculation", label: "Overdue interest", icon: "%", perm: "sales.view" },
  ] },
  { section: "Administration", items: [
    { href: "settings", label: "Company setup", icon: "⚙", perm: "company.view" },
    { href: "workflows", label: "Approval workflows", icon: "⇶", perm: "company.view" },
    { href: "import", label: "Bulk CSV import", icon: "⇪", perm: ["items.manage", "customers.manage", "suppliers.manage", "accounts.manage"] },
    { href: "tally-xml", label: "Tally XML exchange", icon: "⇆", perm: ["reports.view", "items.manage", "customers.manage"] },
    { href: "users", label: "Users & roles", icon: "👥", perm: "users.view" },
    { href: "audit", label: "Audit log", icon: "⌚", perm: "audit.view" },
  ] },
];

export default function CompanyLayout({ children }: { children: React.ReactNode }) {
  const { companyId } = useParams<{ companyId: string }>();
  const { me, ready, logout } = useAuth();
  const router = useRouter();
  const pathname = usePathname();
  const [ctx, setCtx] = useState<CompanyCtx | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [menuOpen, setMenuOpen] = useState(false);
  const [theme, setTheme] = useState<string>("system");

  const membership = me?.companies.find((c) => c.id === companyId);
  const base = `/api/v1/companies/${companyId}`;

  const load = useCallback(async () => {
    if (!membership) return;
    try {
      const has = (p: string) => membership.permissions.includes(p);
      const [company, branches, accounts, costCentres] = await Promise.all([
        api<Company>(base),
        api<Branch[]>(`${base}/branches`),
        has("accounts.view") ? api<Account[]>(`${base}/accounts`) : Promise.resolve([] as Account[]),
        has("accounts.view") ? api<CostCentre[]>(`${base}/cost-centres`) : Promise.resolve([] as CostCentre[]),
      ]);
      setCtx({ id: companyId, company, membership, branches, accounts, costCentres, has, base, path: `/c/${companyId}`, reloadMasters: load });
    } catch (e) { setError(e instanceof Error ? e.message : "Failed to load company."); }
  }, [base, companyId, membership]);

  useEffect(() => { if (ready && !me) router.replace("/login"); }, [ready, me, router]);
  useEffect(() => { void load(); }, [load]);
  useEffect(() => { setMenuOpen(false); }, [pathname]);
  useEffect(() => { setTheme(localStorage.getItem("rajex-theme") ?? "system"); }, []);

  const changeTheme = (t: string) => {
    setTheme(t);
    if (t === "system") { localStorage.removeItem("rajex-theme"); delete document.documentElement.dataset.theme; }
    else { localStorage.setItem("rajex-theme", t); document.documentElement.dataset.theme = t; }
  };

  if (!ready || !me) return <Loading />;
  if (!membership) return <main className="content"><Alert>You do not have access to this company. <Link href="/companies">Choose another company</Link>.</Alert></main>;
  if (error) return <main className="content"><Alert>{error}</Alert></main>;
  if (!ctx) return <Loading label="Loading company…" />;

  const current = pathname.replace(`/c/${companyId}/`, "");
  const navEntries: CommandEntry[] = NAV.flatMap((s) =>
    s.items.map((i) => ({ id: `nav-${i.href}`, section: s.section, label: i.label, href: i.href, perm: i.perm }))
  );
  return (
    <CompanyContext.Provider value={ctx}>
      <div className="shell">
        {menuOpen && <div className="scrim" onClick={() => setMenuOpen(false)} />}
        <aside className={`sidebar ${menuOpen ? "open" : ""}`} aria-label="Main navigation">
          <div className="brand"><span className="brand-mark">P</span>Pro ERP</div>
          <nav className="nav">
            {NAV.map((s) => {
              const items = s.items.filter((i) => !i.perm || (Array.isArray(i.perm) ? i.perm.some(ctx.has) : ctx.has(i.perm)));
              if (!items.length) return null;
              return (
                <div key={s.section}>
                  <div className="nav-section">{s.section}</div>
                  {items.map((i) => (
                    <Link key={i.href} href={`/c/${companyId}/${i.href}`} className={current === i.href || current.startsWith(i.href + "/") ? "active" : ""}
                      aria-current={current === i.href ? "page" : undefined}>
                      <span aria-hidden style={{ width: 18, textAlign: "center" }}>{i.icon}</span>{i.label}
                    </Link>
                  ))}
                </div>
              );
            })}
          </nav>
        </aside>
        <div className="main">
          <header className="topbar">
            <button className="icon-btn menu-toggle" onClick={() => setMenuOpen(true)} aria-label="Open menu">☰</button>
            <div className="company-switch">
              <label className="sr-only" htmlFor="company-select">Company</label>
              <select id="company-select" value={companyId} onChange={(e) => router.push(`/c/${e.target.value}/dashboard`)}>
                {me.companies.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
              </select>
            </div>
            <div className="spacer" />
            <CommandPalette navItems={navEntries} />
            <NotificationBell />
            <label className="sr-only" htmlFor="theme-select">Theme</label>
            <select id="theme-select" className="hide-sm" style={{ width: "auto" }} value={theme} onChange={(e) => changeTheme(e.target.value)}>
              <option value="system">System theme</option><option value="light">Light</option><option value="dark">Dark</option>
            </select>
            <Link className="muted hide-sm" href="/account" title="Account and signed-in devices">{me.user.fullName}</Link>
            <button className="btn btn-ghost" onClick={() => void logout()}>Sign out</button>
          </header>
          <main className="content" id="main">{children}</main>
        </div>
      </div>
    </CompanyContext.Provider>
  );
}
