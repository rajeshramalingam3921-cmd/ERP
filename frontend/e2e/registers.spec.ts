import { expect, test, type Page } from "@playwright/test";

// 5.8 Customer returns register, 9.6 Spare parts register and 9.9 Maintenance reports: reachable from the numbered menu and
// showing empty states (not invented figures) for a new company. Figures are checked against posted records in RegisterTests.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `RG${Date.now().toString(36).toUpperCase()}`;
const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

test("registers: customer returns, spare parts and maintenance reports", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`Register Works ${code}`);
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

  await nav(page, "Customer returns register").click();
  await expect(page.getByRole("heading", { name: "Customer returns register" })).toBeVisible();
  await expect(page.getByText("No sales returns in this period.")).toBeVisible();
  await expect(page.getByText("Value before tax")).toBeVisible();
  await expect(page.getByText("0 posted · 0 pending")).toBeVisible();
  await expect(page.getByRole("link", { name: "Record a return (credit note)" })).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/customer-returns.png`, fullPage: true });

  await nav(page, "Spare parts register").click();
  await expect(page.getByRole("heading", { name: "Spare parts register" })).toBeVisible();
  await expect(page.getByText("No spares were issued to work orders in this period.")).toBeVisible();

  await nav(page, "Maintenance reports").click();
  await expect(page.getByRole("heading", { name: "Maintenance reports" })).toBeVisible();
  await expect(page.getByText("No completed work orders in this period.")).toBeVisible();
  await expect(page.getByRole("table", { name: "Maintenance by month" }).getByRole("row")).not.toHaveCount(1);
  await page.getByLabel("Type").selectOption("Breakdown");
  await expect(page.getByText("No completed work orders in this period.")).toBeVisible();
});
