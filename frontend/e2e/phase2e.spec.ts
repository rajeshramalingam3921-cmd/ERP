import { expect, test, type Page } from "@playwright/test";

// 1.12 KPI dashboard, 3.8 Service entry sheets and 7.3 Operation clock through the numbered menu. Maker-checker on service entries,
// the receipt posting and the clock's confirmation are covered against the API in Phase2ETests.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `PE${Date.now().toString(36).toUpperCase()}`;
const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

test("KPI dashboard, service entry sheet and operation clock", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`Ph2E Works ${code}`);
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

  // 1.12: the starting board, then a chosen board in the chosen order.
  await nav(page, "My KPI dashboard").click();
  await expect(page.getByRole("heading", { name: "My KPI Dashboard" })).toBeVisible();
  await expect(page.getByText("This is the starting board.")).toBeVisible();
  await page.getByRole("button", { name: "Choose KPIs" }).click();
  const chooser = page.getByRole("dialog");
  await chooser.getByLabel("Sales Invoice value").check();
  await chooser.getByLabel("Finance Total assets").check();
  await chooser.getByRole("button", { name: "Move Finance: Total assets up" }).click();
  await chooser.getByRole("button", { name: "Save board" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByText("This is the starting board.")).toHaveCount(0);
  const cards = page.locator("[aria-label='My KPIs'] .kpi-card");
  await expect(cards).toHaveCount(2);
  await expect(cards.first()).toContainText("Total assets");
  await expect(cards.nth(1)).toContainText("Invoice value");
  if (shots) await page.screenshot({ path: `${shots}/kpi-dashboard.png`, fullPage: true });

  // 3.8: with no service purchase order the form says so.
  await nav(page, "Service entry sheets").click();
  await expect(page.getByRole("heading", { name: "Service Entry Sheets" })).toBeVisible();
  await expect(page.getByText("No service entry sheets.")).toBeVisible();
  await page.getByRole("button", { name: "New service entry" }).click();
  await expect(page.getByText("No approved purchase order has open service lines.")).toBeVisible();
  await page.getByRole("dialog").getByRole("button", { name: "Save draft" }).click();
  await expect(page.getByText("Choose the purchase order.")).toBeVisible();
  await page.getByRole("dialog").getByRole("button", { name: "Close" }).last().click();

  // 7.3: the clock page states where times come from; with no released order there is nothing to start.
  await nav(page, "Operation clock").click();
  await expect(page.getByRole("heading", { name: "Operation Clock" })).toBeVisible();
  await expect(page.getByText("No machine is connected")).toBeVisible();
  await expect(page.getByText("No clock is running.")).toBeVisible();
  await page.getByRole("button", { name: "Start clock" }).click();
  await expect(page.getByText("No released production order is open")).toBeVisible();
  await page.getByRole("dialog").getByRole("button", { name: "Start now" }).click();
  await expect(page.getByText("Choose the production order.")).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/operation-clock.png`, fullPage: true });
});
