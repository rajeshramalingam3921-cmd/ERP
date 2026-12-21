import { expect, test, type Page } from "@playwright/test";

// The 17-module numbered menu and the module overview dashboards. A new company has no transactions, so every overview must show
// zeros or empty states rather than invented figures. Needs the bootstrap admin.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `MO${Date.now().toString(36).toUpperCase()}`;
const sidebar = (page: Page) => page.getByRole("complementary", { name: "Main navigation" });

test("numbered module menu, report centre and module overviews show real (empty) figures", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`Overview Works ${code}`);
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

  // Modules are numbered 01–18 with numbered sections; every section is built now, so none is marked Planned.
  const nav = sidebar(page);
  await expect(nav.getByRole("button", { name: /Executive Dashboard/ })).toBeVisible();
  await expect(nav.getByRole("button", { name: /Administration/ })).toBeVisible();
  await expect(nav.getByRole("button", { name: /Document Management/ })).toBeVisible();
  await expect(nav.getByText("General Ledger (GL)")).toBeVisible();
  await expect(nav.getByRole("link", { name: "Capacity & scheduling" })).toBeVisible();
  await expect(nav.locator(".nav-sub-title", { hasText: "Service Procurement" })).toHaveCount(0);
  await expect(nav.locator(".nav-planned-tag")).toHaveCount(0);
  await expect(nav.getByRole("link", { name: "Service entry sheets", exact: true })).toBeVisible();
  await expect(nav.getByRole("link", { name: "Maintenance requests", exact: true })).toBeVisible();

  // Finance overview: KPI cards from the ledger, zero for empty books, and the period-close checklist.
  await nav.getByRole("link", { name: "Finance overview" }).click();
  await expect(page.getByRole("heading", { name: "Finance & Accounting" })).toBeVisible();
  await expect(page.locator(".kpi-card").filter({ hasText: "Total assets" })).toContainText("₹0.00");
  await expect(page.getByRole("region", { name: "Period close checklist" })).toContainText("Post all journals");
  const crumbs = page.getByRole("navigation", { name: "Breadcrumb" });
  await expect(crumbs).toContainText("Finance & Accounting");
  if (shots) await page.screenshot({ path: `${shots}/overview-finance.png`, fullPage: true });

  for (const [link, heading, panel] of [
    ["Procurement overview", "Materials Management (Procurement)", "Open purchase orders"],
    ["Inventory overview", "Inventory & Warehouse", "Low stock"],
    ["Sales overview", "Sales & Distribution", "Sales pipeline (month)"],
    ["Manufacturing overview", "Production Planning (PP)", "Material shortages for open orders"],
  ] as const) {
    await nav.getByRole("link", { name: link }).click();
    await expect(page.getByRole("heading", { name: heading, exact: true })).toBeVisible();
    await expect(page.getByRole("region", { name: new RegExp(`^${panel.replace(/[()]/g, "\\$&")}`) })).toBeVisible();
    await expect(page.locator(".alert-error")).toHaveCount(0);
  }
  await expect(page.getByText("No production orders yet.")).toBeVisible();

  // The report centre lists reports by module.
  await nav.getByRole("link", { name: "Report centre" }).click();
  await expect(page.getByRole("heading", { name: "Report centre" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Trial balance" }).last()).toBeVisible();
  await page.getByLabel("Search reports").fill("aging");
  await expect(page.locator("main").getByRole("link", { name: "Receivables aging" })).toBeVisible();
  await expect(page.locator("main").getByRole("link", { name: "Trial balance" })).toHaveCount(0);
});
