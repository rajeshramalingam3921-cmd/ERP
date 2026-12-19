import { expect, test, type Page } from "@playwright/test";

// Phase 7 budgets through the UI: prepared by the administrator, approved by a second user, compared with the ledger.
// Amounts are test data. Requires the same stack and admin as accounting.spec.ts.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `BUD${Date.now().toString(36).toUpperCase()}`;
const approverEmail = `budget-approver-${code.toLowerCase()}@e2e.test`;
const approverPassword = "Approver-Pass-2026";

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

async function login(page: Page, user = email, pass = password) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(user);
  await page.getByLabel("Password", { exact: true }).fill(pass);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
}

test.describe.serial("Phase 7 budgets", () => {
  test("budget prepared, approved by another user and compared with actuals", async ({ page, browser }) => {
    test.setTimeout(120_000);
    await login(page);
    await page.goto("/companies");
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E Budget ${code}`);
    await page.getByLabel("Require a second person").uncheck();
    await page.getByRole("button", { name: "Create company" }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

    await nav(page, "Users & roles").click();
    await page.getByRole("button", { name: "Add user" }).click();
    await page.getByLabel("Full name").fill("Budget Approver");
    await page.getByLabel("Email").fill(approverEmail);
    await page.getByLabel("Initial password").fill(approverPassword);
    await page.getByRole("combobox", { name: "Role", exact: true }).first().selectOption({ label: "Approver" });
    await page.getByRole("dialog").getByRole("button", { name: "Add user" }).click();
    await expect(page.getByRole("cell", { name: approverEmail })).toBeVisible();

    // A rent payment this month: the actual to compare.
    await nav(page, "Journals").click();
    await page.getByRole("button", { name: "New journal" }).click();
    await page.getByLabel("Narration").fill("Office rent");
    await page.getByLabel("Line 1 account").selectOption({ label: "5400 · Rent" });
    await page.getByLabel("Line 1 debit").fill("30000");
    await page.getByLabel("Line 2 account").selectOption({ label: "1121 · Primary Bank Account" });
    await page.getByRole("button", { name: "Balance the entry" }).click();
    await page.getByRole("button", { name: "Save draft" }).click();
    await page.getByRole("button", { name: "Post", exact: true }).click();
    await expect(page.getByText("Journal posted to the ledger.")).toBeVisible();

    // Prepare the budget: sales 1,20,000 and rent 24,000 for the year, spread evenly.
    await nav(page, "Budgets").click();
    await page.getByRole("button", { name: "New budget" }).click();
    await page.getByLabel("Budget name").fill("Operating plan");
    await page.getByRole("button", { name: "Create budget" }).click();
    await expect(page.getByRole("heading", { name: /^Operating plan · / })).toBeVisible();
    await page.getByLabel("Add ledger").selectOption({ label: "4100 · Sales Revenue (Income)" });
    await page.getByRole("button", { name: "Add", exact: true }).click();
    await page.getByLabel("4100 yearly amount").fill("120000");
    await page.getByRole("row").filter({ hasText: "4100 · Sales Revenue" }).getByRole("button", { name: "Spread" }).click();
    await page.getByLabel("Add ledger").selectOption({ label: "5400 · Rent (Expense)" });
    await page.getByRole("button", { name: "Add", exact: true }).click();
    await page.getByLabel("5400 yearly amount").fill("24000");
    await page.getByRole("row").filter({ hasText: "5400 · Rent" }).getByRole("button", { name: "Spread" }).click();
    await expect(page.getByRole("row").filter({ hasText: "Total income" })).toContainText("1,20,000.00");
    await page.getByRole("button", { name: "Save", exact: true }).click();
    await expect(page.getByText("Budget saved.")).toBeVisible();
    await page.getByRole("button", { name: "Submit for approval" }).click();
    await expect(page.getByText("Submitted for approval.")).toBeVisible();
    await expect(page.getByText("Another user with budget approval rights approves this budget.")).toBeVisible();
    await expect(page.getByRole("button", { name: "Approve" })).toHaveCount(0);
    const budgetPath = new URL(page.url()).pathname;

    const ctx = await browser.newContext({ viewport: { width: 1360, height: 900 } });
    const ap = await ctx.newPage();
    await login(ap, approverEmail, approverPassword);
    await ap.goto(budgetPath);
    await ap.getByRole("button", { name: "Approve" }).click();
    await expect(ap.getByText("Budget approved.")).toBeVisible();
    await ctx.close();

    // Budget versus actual for the year: rent is over budget by 6,000.
    await nav(page, "Budget vs actual").click();
    await expect(page.getByRole("heading", { name: "Budget vs actual" })).toBeVisible();
    await expect(page.getByText("The approved company-wide budget.")).toBeVisible();
    const rent = page.getByRole("row").filter({ hasText: "5400 · Rent" });
    await expect(rent).toContainText("24,000.00");
    await expect(rent).toContainText("30,000.00");
    await expect(rent).toContainText("6,000.00");
    await expect(rent).toContainText("Adverse");
    await expect(page.locator("tfoot")).toContainText("96,000.00");
    if (shots) await page.screenshot({ path: `${shots}/budget-vs-actual.png`, fullPage: true });

    await nav(page, "Dashboard").click();
    await expect(page.getByRole("heading", { name: /^Budget vs actual · / })).toBeVisible();
  });
});
