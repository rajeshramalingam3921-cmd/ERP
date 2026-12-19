import { readFile } from "node:fs/promises";
import { expect, test, type Page } from "@playwright/test";

// Requires a stack started with a bootstrap admin (E2E_ADMIN_EMAIL / E2E_ADMIN_PASSWORD) on an EMPTY test database.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

async function login(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
}

test.describe.serial("Phase 1 accounting flow", () => {
  const code = process.env.E2E_COMPANY_CODE ?? "E2EDEMO";

  test("admin creates a company and posts a balanced journal", async ({ page }) => {
    await login(page);
    await expect(page.getByRole("heading", { name: "Select a company" })).toBeVisible();
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E Traders ${code}`);
    await page.getByLabel("Require a second person").uncheck();
    await page.getByRole("button", { name: "Create company" }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

    // New journal: capital introduced into bank.
    await nav(page, "Journals").click();
    await page.getByRole("button", { name: "New journal" }).click();
    await page.getByLabel("Narration").fill("Owner's capital introduced");
    await page.getByLabel("Line 1 account").selectOption({ label: "1121 · Primary Bank Account" });
    await page.getByLabel("Line 1 debit").fill("250000");
    await page.getByLabel("Line 2 account").selectOption({ label: "3100 · Share Capital / Owner's Capital" });
    await page.getByLabel("Line 2 credit").fill("249000");
    await expect(page.getByText("Difference 1,000.00")).toBeVisible();
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.locator(".alert-error")).toContainText("differ");
    await page.getByLabel("Line 2 credit").fill("250000");
    await expect(page.getByText("✓ Balanced")).toBeVisible();
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: "Draft journal" })).toBeVisible();

    await page.getByRole("button", { name: "Post", exact: true }).click();
    await expect(page.getByText("Journal posted to the ledger.")).toBeVisible();
    await expect(page.getByRole("heading", { name: /^JV\/HO\// })).toBeVisible();

    // A second journal: rent expense paid from bank.
    await page.goto(page.url().replace(/journals\/.*/, "journals/new"));
    await page.getByLabel("Narration").fill("Office rent");
    await page.getByLabel("Line 1 account").selectOption({ label: "5400 · Rent" });
    await page.getByLabel("Line 1 debit").fill("35000.50");
    await page.getByLabel("Line 2 account").selectOption({ label: "1121 · Primary Bank Account" });
    await page.getByRole("button", { name: "Balance the entry" }).click();
    await page.keyboard.press("Control+s");
    await page.getByRole("button", { name: "Post", exact: true }).click();
    await expect(page.getByText("Journal posted to the ledger.")).toBeVisible();
  });

  test("reports reflect posted entries and reconcile", async ({ page }) => {
    await login(page);
    await page.getByRole("link", { name: new RegExp(code) }).click();
    await expect(page.getByText("−₹35,000.50")).toBeVisible();
    if (shots) await page.screenshot({ path: `${shots}/dashboard.png`, fullPage: true });

    await nav(page, "Trial balance").click();
    await expect(page.getByText("✓ Balanced")).toBeVisible();
    await expect(page.locator("tfoot")).toContainText("2,85,000.50");
    if (shots) await page.screenshot({ path: `${shots}/trial-balance.png`, fullPage: true });

    // Excel and PDF are built by the server from the same rows as the screen.
    for (const [label, ext, magic] of [["Export Excel", "xlsx", "PK"], ["Export PDF", "pdf", "%PDF-"]] as const) {
      const pending = page.waitForEvent("download");
      await page.getByRole("button", { name: label }).click();
      const file = await pending;
      expect(file.suggestedFilename()).toMatch(new RegExp(`^trial-balance_\\d{8}_\\d{8}\\.${ext}$`));
      const bytes = await readFile((await file.path())!);
      expect(bytes.subarray(0, magic.length).toString("latin1")).toBe(magic);
      if (shots && ext === "pdf") await file.saveAs(`${shots}/trial-balance.pdf`);
    }

    await nav(page, "Balance sheet").click();
    await expect(page.getByText("✓ Assets = Liabilities + Equity")).toBeVisible();

    // Drill down from the trial balance into the bank ledger and back to the source journal.
    await nav(page, "Trial balance").click();
    await page.getByRole("link", { name: "Primary Bank Account" }).click();
    await expect(page.getByRole("heading", { name: "General ledger" })).toBeVisible();
    await expect(page.locator("tfoot")).toContainText("2,14,999.50 Dr");
    await page.locator("tbody a").first().click();
    await expect(page.getByText("Owner's capital introduced")).toBeVisible();
  });

  test("posted journal can be reversed but not edited", async ({ page }) => {
    await login(page);
    await page.getByRole("link", { name: new RegExp(code) }).click();
    await nav(page, "Journals").click();
    await page.getByRole("link", { name: /JV\/HO\/.*000002/ }).click();
    await expect(page.getByRole("button", { name: "Edit" })).toHaveCount(0);
    await page.getByRole("button", { name: "Reverse" }).click();
    await page.getByLabel("Reason").fill("Booked to wrong period");
    await page.getByRole("button", { name: "Post reversal" }).click();
    await expect(page.getByText(/Reversal JV\/HO\/.*000003 posted/)).toBeVisible();
    await expect(page.locator(".page-header .badge")).toHaveText("Reversed");
  });

  test("mobile navigation works @mobile", async ({ page }) => {
    await login(page);
    await page.getByRole("link", { name: new RegExp(code) }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
    await page.getByRole("button", { name: "Open menu" }).click();
    await nav(page, "Chart of accounts").click();
    await expect(page.getByRole("heading", { name: "Chart of accounts" })).toBeVisible();
    await expect(page.locator("aside")).not.toBeInViewport(); // drawer closes after navigating
    if (shots) await page.screenshot({ path: `${shots}/mobile-accounts.png` });
  });
});
