import { readFile } from "node:fs/promises";
import { expect, test, type Browser, type Page } from "@playwright/test";

// Phase 6 people and fixed-asset flows through the UI. Requires the same stack and admin as accounting.spec.ts.
// Pay and depreciation figures here are test data entered by the test, not statutory values.
// Payroll, asset transactions and depreciation need a second person to approve, so the spec adds an approver user.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `HRA${Date.now().toString(36).toUpperCase()}`;
const approverEmail = `approver-${code.toLowerCase()}@e2e.test`;
const approverPassword = "Approver-Pass-2026";

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });
const now = new Date();
const ym = `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, "0")}`;
const monthStart = `${ym}-01`;
const monthEnd = `${ym}-${String(new Date(now.getFullYear(), now.getMonth() + 1, 0).getDate()).padStart(2, "0")}`;

async function login(page: Page, user = email, pass = password) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(user);
  await page.getByLabel("Password", { exact: true }).fill(pass);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
}

async function asApprover(browser: Browser, path: string) {
  const ctx = await browser.newContext({ viewport: { width: 1360, height: 900 } });
  const page = await ctx.newPage();
  await login(page, approverEmail, approverPassword);
  await page.goto(path);
  return { page, close: () => ctx.close() };
}

test.describe.serial("Phase 6 people and assets", () => {
  test("payroll and fixed assets with a second approver", async ({ page, browser }) => {
    test.setTimeout(180_000);
    await login(page);
    await page.goto("/companies");
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E People ${code}`);
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByLabel("Require a second person").uncheck();
    await page.getByRole("button", { name: "Create company" }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
    const companyPath = new URL(page.url()).pathname.replace(/\/dashboard$/, "");

    // A second user who approves payroll and asset transactions.
    await nav(page, "Users & roles").click();
    await page.getByRole("button", { name: "Add user" }).click();
    await page.getByLabel("Full name").fill("Second Approver");
    await page.getByLabel("Email").fill(approverEmail);
    await page.getByLabel("Initial password").fill(approverPassword);
    await page.getByRole("combobox", { name: "Role", exact: true }).first().selectOption({ label: "Payroll approver" });
    await page.getByRole("button", { name: "+ Add role" }).click();
    await page.getByRole("combobox", { name: "Role", exact: true }).nth(1).selectOption({ label: "Asset approver" });
    await page.getByRole("dialog").getByRole("button", { name: "Add user" }).click();
    await expect(page.getByRole("cell", { name: approverEmail })).toBeVisible();

    // ---- Payroll setup: ledgers and a basic pay component.
    await nav(page, "Payroll").click();
    await expect(page.getByRole("heading", { name: "Payroll", exact: true })).toBeVisible();
    await page.getByRole("tab", { name: "Settings" }).click();
    await page.getByRole("combobox", { name: "Salaries payable ledger" }).selectOption({ label: "2140 · Salaries Payable" });
    await page.getByRole("combobox", { name: "Employee advances ledger" }).selectOption({ label: "1150 · Advances and Prepayments" });
    await page.getByRole("button", { name: "Save payroll settings" }).click();
    await expect(page.getByText("Payroll settings saved.")).toBeVisible();
    await page.getByRole("tab", { name: "Pay components" }).click();
    await page.getByRole("button", { name: "New component" }).click();
    await page.getByLabel("Component code").fill("BASIC");
    await page.getByLabel("Component name").fill("Basic pay");
    await page.getByRole("combobox", { name: "Expense ledger" }).selectOption({ label: "5300 · Salaries and Wages" });
    await page.getByRole("button", { name: "Save", exact: true }).click();
    await expect(page.getByRole("cell", { name: "Basic pay" })).toBeVisible();

    // ---- Employee joining at the start of this month, with a salary structure.
    await nav(page, "Employees").click();
    await page.getByRole("button", { name: "New employee" }).click();
    await page.getByLabel("Employee code").fill("E1");
    await page.getByLabel("Full name").fill("Asha Raman");
    await page.getByLabel("Date of joining").fill(monthStart);
    await page.getByRole("button", { name: "Create employee" }).click();
    await expect(page.getByRole("heading", { name: "E1 · Asha Raman" })).toBeVisible();
    await page.getByRole("tab", { name: "Salary" }).click();
    await page.getByRole("button", { name: "New revision" }).click();
    await page.getByLabel("Effective from").fill(ym);
    await page.getByLabel("Include BASIC").check();
    await page.getByLabel("BASIC amount").fill("30000");
    await page.getByRole("button", { name: "Save revision" }).click();
    await expect(page.getByText("Salary revision saved.")).toBeVisible();
    await expect(page.getByRole("cell", { name: "30,000.00" }).first()).toBeVisible();

    // ---- Lock attendance and prepare payroll for this month.
    await nav(page, "Leave & attendance").click();
    await page.getByRole("tab", { name: "Monthly attendance" }).click();
    await page.getByLabel("Month").fill(ym);
    await expect(page.getByRole("cell", { name: "E1 · Asha Raman" })).toBeVisible();
    await page.getByRole("button", { name: "Lock month" }).click();
    await expect(page.getByText("locked for payroll")).toBeVisible();

    await nav(page, "Payroll").click();
    await expect(page.getByRole("button", { name: "Prepare payroll" })).toBeVisible();
    await page.getByLabel("Month").fill(ym);
    await page.getByRole("button", { name: "Prepare payroll" }).click();
    await expect(page.getByRole("heading", { name: /^Payroll — / })).toBeVisible();
    await expect(page.getByRole("cell", { name: "E1 · Asha Raman" })).toBeVisible();
    await page.getByRole("button", { name: "Submit for approval" }).click();
    await expect(page.getByText("Awaiting approval by another user.")).toBeVisible();
    // The preparer cannot approve their own payroll.
    await expect(page.getByRole("button", { name: "Approve & post" })).toHaveCount(0);
    const runPath = new URL(page.url()).pathname;

    const a1 = await asApprover(browser, runPath);
    await a1.page.getByRole("button", { name: "Approve & post" }).click();
    await expect(a1.page.getByText("Approved and posted to the ledger.")).toBeVisible();
    await a1.close();

    await page.reload();
    await expect(page.locator(".page-header .badge").first()).toHaveText("Approved");
    await page.getByRole("button", { name: "Record payment" }).click();
    await page.getByRole("combobox", { name: "Paid from" }).selectOption({ label: "1121 · Primary Bank Account" });
    await page.getByRole("button", { name: "Pay 30,000.00" }).click();
    await expect(page.getByText("Salary payment posted.")).toBeVisible();
    await page.getByRole("button", { name: "Payslip" }).click();
    await expect(page.getByText("Net pay: 30,000.00")).toBeVisible();
    if (shots) await page.screenshot({ path: `${shots}/payslip.png`, fullPage: true });
    const slipPdf = page.waitForEvent("download");
    await page.getByRole("dialog").getByRole("button", { name: "Download PDF" }).click();
    const slip = await slipPdf;
    expect(slip.suggestedFilename()).toMatch(/^payslip_.+_\d{6}\.pdf$/);
    expect((await readFile((await slip.path())!)).subarray(0, 5).toString("latin1")).toBe("%PDF-");
    if (shots) await slip.saveAs(`${shots}/payslip.pdf`);
    await page.getByRole("dialog").getByRole("button", { name: "Close" }).last().click();

    // ---- Fixed assets: a category, an asset capitalised this month, and depreciation.
    await nav(page, "Assets").click();
    await page.getByRole("tab", { name: "Categories" }).click();
    await page.getByRole("button", { name: "New category" }).click();
    await page.getByLabel("Category code").fill("PLANT");
    await page.getByLabel("Category name").fill("Plant and machinery");
    await page.getByRole("combobox", { name: "Asset ledger" }).selectOption({ label: "1210 · Property, Plant and Equipment" });
    await page.getByRole("combobox", { name: "Accumulated depreciation ledger" }).selectOption({ label: "1220 · Accumulated Depreciation" });
    await page.getByRole("combobox", { name: "Depreciation expense ledger" }).selectOption({ label: "5600 · Depreciation" });
    await page.getByRole("combobox", { name: "Gain on disposal ledger" }).selectOption({ label: "4300 · Other Income" });
    await page.getByRole("combobox", { name: "Loss on disposal ledger" }).selectOption({ label: "5800 · Office and Administrative Expenses" });
    await page.getByLabel("Useful life (months)").fill("60");
    await page.getByRole("button", { name: "Save", exact: true }).click();
    await expect(page.getByRole("cell", { name: "Plant and machinery" })).toBeVisible();

    await page.getByRole("tab", { name: "Assets", exact: true }).click();
    await page.getByRole("button", { name: "Register asset" }).click();
    await page.getByLabel("Asset category").selectOption({ label: "PLANT · Plant and machinery" });
    await page.getByLabel("Asset code").fill("PL-1");
    await page.getByLabel("Asset name").fill("Lathe");
    await page.getByLabel("Acquired on").fill(monthStart);
    await page.getByRole("button", { name: "Register", exact: true }).click();
    await expect(page.getByRole("heading", { name: "PL-1 · Lathe" })).toBeVisible();
    await page.getByRole("button", { name: "Capitalise" }).click();
    await page.getByLabel("Date put to use").fill(monthStart);
    await page.getByRole("textbox", { name: "Cost", exact: true }).fill("120000");
    await page.getByRole("combobox", { name: "Credit ledger" }).selectOption({ label: "1121 · Primary Bank Account" });
    await page.getByRole("button", { name: "Submit for approval" }).click();
    await expect(page.getByText("Request saved; another user approves it.")).toBeVisible();
    const assetPath = new URL(page.url()).pathname;

    const a2 = await asApprover(browser, assetPath);
    await a2.page.getByRole("button", { name: "Approve & post" }).click();
    await expect(a2.page.getByText("Capitalisation approved and posted.")).toBeVisible();
    await expect(a2.page.locator(".page-header .badge").first()).toHaveText("In use");
    await a2.close();

    await nav(page, "Depreciation").click();
    await expect(page.getByRole("button", { name: "Prepare depreciation" })).toBeVisible();
    await page.getByLabel("Depreciate up to").fill(ym);
    await page.getByRole("button", { name: "Prepare depreciation" }).click();
    await expect(page.getByText(/Depreciation prepared for/)).toBeVisible();
    await expect(page.getByRole("cell", { name: "2,000.00" }).first()).toBeVisible();

    const a3 = await asApprover(browser, `${companyPath}/depreciation`);
    await a3.page.getByRole("row").filter({ hasText: "Draft" }).getByRole("button").first().click();
    await a3.page.getByRole("button", { name: "Post", exact: true }).click();
    await expect(a3.page.getByText("Depreciation posted.")).toBeVisible();
    await a3.close();

    await nav(page, "Asset reports").click();
    await expect(page.getByRole("heading", { name: "Asset reports" })).toBeVisible();
    await page.getByLabel("As at").fill(monthEnd);
    await expect(page.getByRole("cell", { name: "PL-1" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "1,18,000.00" }).first()).toBeVisible();
    if (shots) await page.screenshot({ path: `${shots}/asset-register.png`, fullPage: true });

    // The ledger reflects payroll and depreciation: 120,000 cost less 2,000 depreciation; bank paid 30,000 salary and 120,000 for the asset.
    await nav(page, "Trial balance").click();
    await expect(page.getByRole("row").filter({ hasText: "Depreciation" }).filter({ hasText: "5600" }).getByRole("cell", { name: "2,000.00" }).first()).toBeVisible();
    await expect(page.getByRole("row").filter({ hasText: "Primary Bank Account" }).getByRole("cell", { name: "1,50,000.00" }).first()).toBeVisible();
  });
});
