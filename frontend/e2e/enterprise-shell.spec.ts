import { expect, test, type Page } from "@playwright/test";

// The enterprise shell: module-grouped sidebar, menu filter, collapsible rail, financial-year context,
// breadcrumbs and the module launcher with honest Planned entries. Needs the bootstrap admin.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
// Unique per run so the spec can be re-run against the same database.
const code = `SH${Date.now().toString(36).toUpperCase()}`;

const sidebar = (page: Page) => page.getByRole("complementary", { name: "Main navigation" });

async function login(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
}

test("enterprise shell: module menu, filter, collapse, breadcrumbs and module launcher", async ({ page }) => {
  await login(page);
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`Shell Works ${code}`);
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

  // Functional-area groups with SAP-style codes; the current financial year is shown as context.
  await expect(sidebar(page).getByRole("button", { name: /Finance & Accounting/ })).toBeVisible();
  await expect(sidebar(page).getByRole("button", { name: /Procurement/ })).toBeVisible();
  await expect(page.locator(".context-chip")).toContainText(/^FY /);

  // A group can be folded away and comes back.
  const group = sidebar(page).getByRole("button", { name: /HRMS/ });
  await group.click();
  await expect(group).toHaveAttribute("aria-expanded", "false");
  await expect(sidebar(page).getByRole("link", { name: "Payroll", exact: true })).toHaveCount(0);
  await group.click();
  await expect(sidebar(page).getByRole("link", { name: "Payroll", exact: true })).toBeVisible();

  // Filtering the menu matches labels and keywords (GRN finds Goods receipts).
  await page.getByLabel("Filter menu").fill("grn");
  await expect(sidebar(page).getByRole("link", { name: "Goods receipts", exact: true })).toBeVisible();
  await expect(sidebar(page).getByRole("link", { name: "Journals", exact: true })).toHaveCount(0);
  await page.getByLabel("Filter menu").fill("zzzz-nothing");
  await expect(sidebar(page).getByText(/No menu items match/)).toBeVisible();
  await page.getByLabel("Filter menu").fill("");

  // Breadcrumbs show company › module › page.
  await sidebar(page).getByRole("link", { name: "Journals", exact: true }).click();
  const crumbs = page.getByRole("navigation", { name: "Breadcrumb" });
  await expect(crumbs).toContainText(`Shell Works ${code}`);
  await expect(crumbs.getByRole("link", { name: "Finance & Accounting" })).toBeVisible();
  await expect(crumbs.locator('[aria-current="page"]')).toHaveText("Journals");

  // Collapsing to an icon rail keeps every link reachable by name, and the choice survives a reload.
  await page.getByRole("button", { name: "Collapse sidebar" }).click();
  await expect(page.locator(".shell")).toHaveClass(/shell-collapsed/);
  await page.reload();
  await expect(page.locator(".shell")).toHaveClass(/shell-collapsed/);
  await sidebar(page).getByRole("link", { name: "Chart of accounts", exact: true }).click();
  await expect(page).toHaveURL(/\/accounts$/);
  await page.getByRole("button", { name: "Expand sidebar" }).click();
  await expect(page.locator(".shell")).not.toHaveClass(/shell-collapsed/);

  // Module launcher: live pages are links; planned capabilities are labelled and never links.
  await page.getByRole("link", { name: "All modules" }).first().click();
  await expect(page.getByRole("heading", { name: "All modules", exact: true })).toBeVisible();
  const quality = page.getByRole("region", { name: /Quality Management/ });
  // Built items are links; planned ones are listed as Planned and are not links.
  await expect(quality.getByRole("link", { name: "Inspection lots" })).toBeVisible();
  await expect(quality.getByText("Planned").first()).toBeVisible();
  await expect(quality.getByText("Sampling plans (AQL tables)")).toBeVisible();
  await expect(quality.getByRole("link", { name: /Sampling plans/ })).toHaveCount(0);
  const procurement = page.getByRole("region", { name: /Materials Management/ });
  await expect(procurement.getByRole("link", { name: "Purchase orders" })).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/enterprise-shell-modules.png`, fullPage: true });

  await page.getByLabel("Search modules").fill("payroll");
  await expect(page.getByRole("region", { name: "HRMS" }).getByRole("link", { name: "Payroll" })).toBeVisible();
  await expect(page.getByRole("region", { name: /Materials Management/ })).toHaveCount(0);
  await page.getByRole("region", { name: "HRMS" }).getByRole("link", { name: "Payroll" }).click();
  await expect(page).toHaveURL(/\/payroll$/);
});
