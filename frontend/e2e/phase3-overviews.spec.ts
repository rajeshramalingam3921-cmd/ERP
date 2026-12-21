import { expect, test, type Page } from "@playwright/test";

// HRMS, CRM and project dashboards through the menu. Their figures (headcount, attrition, win rate, follow-ups, timeline progress and
// at-risk rules) are checked against the API in Phase3OverviewTests; here a new company shows honest empty states.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `P3${Date.now().toString(36).toUpperCase()}`;
const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

test("HRMS, CRM and project dashboards", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`Dash Works ${code}`);
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

  await nav(page, "HRMS dashboard").click();
  await expect(page.getByRole("heading", { name: "HRMS Dashboard" })).toBeVisible();
  await expect(page.locator(".kpi-card").filter({ has: page.locator(".stat-label", { hasText: /^Headcount$/ }) })).toContainText("0");
  await expect(page.getByText("Not marked yet")).toBeVisible();
  await expect(page.getByText("No joiners or exits in this month.")).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/hr-overview.png`, fullPage: true });

  await nav(page, "CRM dashboard").click();
  await expect(page.getByRole("heading", { name: "CRM Dashboard" })).toBeVisible();
  await expect(page.getByText("No follow-ups due.")).toBeVisible();
  await expect(page.getByText("No leads yet.")).toBeVisible();

  await nav(page, "Project dashboard").click();
  await expect(page.getByRole("heading", { name: "Project Dashboard" })).toBeVisible();
  await expect(page.getByText("No planned, active or on-hold projects.")).toBeVisible();
  await expect(page.locator(".stat").filter({ hasText: "At risk" })).toContainText("0");
});
