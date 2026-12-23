import { expect, test } from "@playwright/test";

// A second link clicked while the first page is still loading must win: address, breadcrumb and page have to agree (src/components/Link.tsx).
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;

test("the last of two quick clicks decides the page", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  const code = `QC${Date.now().toString(36).toUpperCase()}`;
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`Quick clicks ${code}`);
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

  // A slow connection: every page takes 300 ms to arrive.
  await page.route((u) => u.searchParams.has("_rsc"), async (route) => { await new Promise((r) => setTimeout(r, 300)); await route.continue(); });
  const menu = page.locator("aside");
  const twoClicks = async (first: string, second: string) => {
    await menu.getByRole("link", { name: first, exact: true }).first().click();
    await page.waitForTimeout(100);
    await menu.getByRole("link", { name: second, exact: true }).first().click();
  };
  await twoClicks("Journals", "Trial balance");
  await expect(page.getByRole("heading", { name: "Trial balance" })).toBeVisible();
  await page.waitForTimeout(1000); // the late answer for the first page must not replace it
  await expect(page.getByRole("heading", { name: "Trial balance" })).toBeVisible();
  await twoClicks("Chart of accounts", "General ledger");
  await expect(page.getByRole("heading", { name: "General ledger" })).toBeVisible();
  await expect(page).toHaveURL(/\/reports\/ledger/);
});
