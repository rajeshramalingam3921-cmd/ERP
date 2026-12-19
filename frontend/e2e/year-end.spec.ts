import { expect, test, type Page } from "@playwright/test";

// Phase 7 cash flow statement and year-end closing through the UI. Amounts are test data.
// Requires the same stack and admin as accounting.spec.ts.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `YE${Date.now().toString(36).toUpperCase()}`;

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

async function login(page: Page, user = email, pass = password) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(user);
  await page.getByLabel("Password", { exact: true }).fill(pass);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
}

async function journal(page: Page, narration: string, debit: string, credit: string, amount: string) {
  await nav(page, "Journals").click();
  await page.getByRole("button", { name: "New journal" }).click();
  await page.getByLabel("Narration").fill(narration);
  await page.getByLabel("Line 1 account").selectOption({ label: debit });
  await page.getByLabel("Line 1 debit").fill(amount);
  await page.getByLabel("Line 2 account").selectOption({ label: credit });
  await page.getByRole("button", { name: "Balance the entry" }).click();
  await page.getByRole("button", { name: "Save draft" }).click();
  await page.getByRole("button", { name: "Post", exact: true }).click();
  await expect(page.getByText("Journal posted to the ledger.")).toBeVisible();
}

test.describe.serial("Phase 7 cash flow and year-end", () => {
  test("cash flow reconciles and the year's profit is closed to retained earnings", async ({ page }) => {
    test.setTimeout(120_000);
    await login(page);
    await page.goto("/companies");
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E Year-end ${code}`);
    await page.getByLabel("Require a second person").uncheck();
    await page.getByRole("button", { name: "Create company" }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

    await journal(page, "Capital introduced", "1121 · Primary Bank Account", "3100 · Share Capital / Owner's Capital", "100000");
    await journal(page, "Cash sales", "1121 · Primary Bank Account", "4100 · Sales Revenue", "45000");
    await journal(page, "Office rent", "5400 · Rent", "1121 · Primary Bank Account", "15000");
    await journal(page, "Equipment", "1210 · Property, Plant and Equipment", "1121 · Primary Bank Account", "20000");

    await nav(page, "Cash flow").click();
    await expect(page.getByRole("heading", { name: "Cash flow statement" })).toBeVisible();
    await expect(page.getByText(/^Reconciled: both methods equal the change in cash and bank ledgers/)).toBeVisible();
    await expect(page.getByRole("row").filter({ hasText: "Net profit for the period" })).toContainText("30,000.00");
    await expect(page.getByRole("row").filter({ hasText: "Net cash from investing activities" })).toContainText("-20,000.00");
    await expect(page.getByRole("row").filter({ hasText: "Closing cash and bank" })).toContainText("1,10,000.00");
    if (shots) await page.screenshot({ path: `${shots}/cash-flow.png`, fullPage: true });

    await nav(page, "Year-end closing").click();
    await expect(page.getByRole("heading", { name: "Year-end closing" })).toBeVisible();
    await expect(page.getByRole("row").filter({ hasText: "4100 · Sales Revenue" })).toContainText("45,000.00");
    await expect(page.getByText("to 3200 · Retained Earnings")).toBeVisible();
    await page.getByRole("button", { name: "Post closing" }).click();
    await expect(page.getByText(/Closing posted: ₹30,000.00 transferred to 3200 · Retained Earnings/)).toBeVisible();
    await expect(page.getByText("Nothing left to close for this year.")).toBeVisible();
    await expect(page.getByRole("button", { name: "Post closing" })).toBeDisabled();
    if (shots) await page.screenshot({ path: `${shots}/year-end.png`, fullPage: true });

    // Profit and loss still shows the year's result; the trial balance shows it in retained earnings.
    await nav(page, "Profit & loss").click();
    await expect(page.getByText("₹30,000.00")).toBeVisible();

    // Reverse it with a reason.
    await nav(page, "Year-end closing").click();
    await page.getByRole("button", { name: "Reverse" }).click();
    await page.getByRole("dialog").getByRole("textbox").fill("Audit adjustment pending");
    await page.getByRole("dialog").getByRole("button", { name: "Reverse" }).click();
    await expect(page.getByText("Closing reversed.")).toBeVisible();
    await expect(page.getByText("Reversed: Audit adjustment pending")).toBeVisible();
    await expect(page.getByRole("button", { name: "Post closing" })).toBeEnabled();
  });
});
