import { expect, test, type Page } from "@playwright/test";

// Phase 7 bank reconciliation through the UI: statement import, suggested matches, reconciliation statement. Amounts are test data.
// Requires the same stack and admin as accounting.spec.ts.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `BNK${Date.now().toString(36).toUpperCase()}`;

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

async function journal(page: Page, narration: string, date: string, debit: string, credit: string, amount: string) {
  await nav(page, "Journals").click();
  await page.getByRole("button", { name: "New journal" }).click();
  await page.getByLabel("Date", { exact: true }).fill(date);
  await page.getByLabel("Narration").fill(narration);
  await page.getByLabel("Line 1 account").selectOption({ label: debit });
  await page.getByLabel("Line 1 debit").fill(amount);
  await page.getByLabel("Line 2 account").selectOption({ label: credit });
  await page.getByRole("button", { name: "Balance the entry" }).click();
  await page.getByRole("button", { name: "Save draft" }).click();
  await page.getByRole("button", { name: "Post", exact: true }).click();
  await expect(page.getByText("Journal posted to the ledger.")).toBeVisible();
}

const statement = [
  "Date,Narration,Ref,Withdrawal,Deposit,Balance",
  "02/05/2026,Capital introduced,,,\"50,000.00\",\"50,000.00\"",
  "06/05/2026,CHQ 000412 rent,000412,\"12,000.00\",,\"38,000.00\"",
  "31/05/2026,Bank charges,,59.00,,\"37,941.00\"",
].join("\n");

test.describe.serial("Phase 7 bank reconciliation", () => {
  test("import a statement, accept suggested matches and reconcile", async ({ page }) => {
    test.setTimeout(120_000);
    await page.goto("/login");
    await page.getByLabel("Email").fill(email);
    await page.getByLabel("Password", { exact: true }).fill(password);
    await page.getByRole("button", { name: "Sign in" }).click();
    await page.waitForURL((u) => !u.pathname.startsWith("/login"));
    await page.goto("/companies");
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E Bank ${code}`);
    await page.getByLabel("Require a second person").uncheck();
    await page.getByRole("button", { name: "Create company" }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

    await journal(page, "Capital introduced", "2026-05-02", "1121 · Primary Bank Account", "3100 · Share Capital / Owner's Capital", "50000");
    await journal(page, "Rent for May", "2026-05-05", "5400 · Rent", "1121 · Primary Bank Account", "12000");
    await journal(page, "Electricity cheque", "2026-05-29", "5500 · Utilities", "1121 · Primary Bank Account", "3000");

    await nav(page, "Bank reconciliation").click();
    await expect(page.getByText(/No banking connection is configured/)).toBeVisible();
    await page.getByRole("link", { name: "1121 · Primary Bank Account" }).click();
    await page.getByRole("tab", { name: "Statements" }).click();
    await page.getByLabel("Statement file (CSV)").setInputFiles({ name: "may.csv", mimeType: "text/csv", buffer: Buffer.from(statement) });
    await expect(page.getByText("4 rows in the file.")).toBeVisible();
    await page.getByLabel("Reference column", { exact: true }).selectOption({ label: "3: Ref" });
    await page.getByLabel("Withdrawal column", { exact: true }).selectOption({ label: "4: Withdrawal" });
    await page.getByLabel("Deposit column", { exact: true }).selectOption({ label: "5: Deposit" });
    await page.getByLabel("Balance column", { exact: true }).selectOption({ label: "6: Balance" });
    await page.getByRole("button", { name: "Preview" }).click();
    await expect(page.getByText(/3 transactions, 02 May 2026 to 31 May 2026/)).toBeVisible();
    await page.getByRole("button", { name: "Import statement" }).click();
    await expect(page.getByText("Imported 3 lines, 02 May 2026 to 31 May 2026.")).toBeVisible();
    await expect(page.getByRole("row").filter({ hasText: "may.csv" })).toContainText("37,941.00");

    await page.getByRole("tab", { name: "Match" }).click();
    await page.getByRole("button", { name: "Suggest matches" }).click();
    await expect(page.getByRole("heading", { name: "Suggested matches (2)" })).toBeVisible();
    await page.getByRole("button", { name: "Accept all" }).click();
    await expect(page.getByText("2 suggested matches accepted.")).toBeVisible();
    await expect(page.getByRole("heading", { name: "Matched (2)" })).toBeVisible();
    if (shots) await page.screenshot({ path: `${shots}/bank-match.png`, fullPage: true });

    await page.getByRole("tab", { name: "Reconciliation statement" }).click();
    await page.getByLabel("Reconcile as of").fill("2026-05-31");
    await expect(page.getByText(/^Reconciled: the ledger and the bank statement agree/)).toBeVisible();
    await expect(page.getByRole("row").filter({ hasText: "Electricity cheque" })).toContainText("3,000.00");
    await expect(page.getByRole("row").filter({ hasText: "Bank charges" })).toContainText("59.00");
    await expect(page.getByRole("row").filter({ hasText: "Balance per bank statement" })).toContainText("37,941.00");
    if (shots) await page.screenshot({ path: `${shots}/bank-reconciliation.png`, fullPage: true });
  });
});
