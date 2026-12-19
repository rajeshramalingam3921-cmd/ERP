import { readFile } from "node:fs/promises";
import { expect, test, type APIRequestContext, type Browser, type Page } from "@playwright/test";

// Phase 9 reports and HR through the UI: report exports, general-ledger paging, a gratuity provision rule and run, the bank
// salary-transfer file, payslip e-mail (no e-mail provider in the test stack, so messages stay queued) and a full-and-final
// settlement. Requires the same stack and admin as accounting.spec.ts. Set-up data goes through the API; the features under
// test go through the screens. Rule values are test data entered by the test, not statutory values.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const code = `P9H${Date.now().toString(36).toUpperCase()}`;
const approverEmail = `approver-${code.toLowerCase()}@e2e.test`;
const approverPassword = "Approver-Pass-2026";

const pad = (n: number) => String(n).padStart(2, "0");
const iso = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
// Everything happens in the previous calendar month, inside the financial year that contains it.
const today = new Date();
const mStartD = new Date(today.getFullYear(), today.getMonth() - 1, 1);
const mEndD = new Date(today.getFullYear(), today.getMonth(), 0);
const mStart = iso(mStartD), mEnd = iso(mEndD);
const ym = mStart.slice(0, 7);
const fyStart = `${mStartD.getMonth() >= 3 ? mStartD.getFullYear() : mStartD.getFullYear() - 1}-04-01`;
const inr = (n: number) => new Intl.NumberFormat("en-IN", { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(n);
const joined = "2019-04-01";
// Completed years of service from the joining date to the end of the month (the as-of day counts).
const completedYears = (() => {
  const end = new Date(mEndD.getFullYear(), mEndD.getMonth(), mEndD.getDate() + 1);
  let y = end.getFullYear() - 2019;
  if (end < new Date(2019 + y, 3, 1)) y--;
  return y;
})();
// Test rule: monthly basic × 15 ÷ 26 × completed years, in paise.
const gratuity = (basic: number) => Math.round((basic * 15 * completedYears * 100) / 26) / 100;

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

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

type Json = Record<string, unknown> & { id: string };

/** A small API client with a bearer token, for set-up only. */
async function client(request: APIRequestContext, user: string, pass: string) {
  const r = await request.post("/api/v1/auth/login", { data: { email: user, password: pass } });
  expect(r.status()).toBe(200);
  const token = ((await r.json()) as { accessToken: string }).accessToken;
  const call = async <T = Json>(method: string, url: string, data?: unknown, headers: Record<string, string> = {}): Promise<T> => {
    const res = await request.fetch(url, { method, data, headers: { authorization: `Bearer ${token}`, ...headers } });
    if (res.status() >= 300) throw new Error(`${method} ${url} → ${res.status()}: ${await res.text()}`);
    return (res.status() === 204 ? null : await res.json()) as T;
  };
  return {
    get: <T = Json>(u: string) => call<T>("GET", u),
    post: <T = Json>(u: string, d: unknown = {}, h?: Record<string, string>) => call<T>("POST", u, d, h),
    put: <T = Json>(u: string, d: unknown) => call<T>("PUT", u, d),
  };
}

test.describe.serial("Phase 9 reports and HR", () => {
  test("exports, ledger paging, provisions, bank file, payslip e-mail and full-and-final settlement", async ({ page, browser, request }) => {
    test.setTimeout(240_000);

    // ---------------------------------------------------------------- set-up through the API
    const admin = await client(request, email, password);
    const company = await admin.post("/api/v1/companies", {
      code, name: `E2E Reports HR ${code}`, stateCode: "33", requireJournalApproval: false, firstFinancialYearStart: fyStart,
    });
    const base = `/api/v1/companies/${company.id}`;
    const cp = `/c/${company.id}`;
    const accounts = await admin.get<{ id: string; code: string }[]>(`${base}/accounts`);
    const acc = (c: string) => accounts.find((a) => a.code === c)!.id;
    const branches = await admin.get<{ id: string; isHeadOffice: boolean }[]>(`${base}/branches`);
    const ho = branches.find((b) => b.isHeadOffice)!.id;
    const roles = await admin.get<{ id: string; name: string }[]>(`${base}/roles`);
    await admin.post(`${base}/users`, {
      email: approverEmail, fullName: "Second Approver", initialPassword: approverPassword,
      roles: [{ roleId: roles.find((r) => r.name === "Payroll approver")!.id }],
    });
    const approver = await client(request, approverEmail, approverPassword);

    await admin.put(`${base}/payroll-settings`, { salaryPayableAccountId: acc("2140"), employeeAdvanceAccountId: acc("1150") });
    const provisionLedger = await admin.post(`${base}/accounts`, { code: "2170", name: "Gratuity provision", type: "Liability", subtype: "None", parentId: acc("2100"), isGroup: false });
    await admin.post(`${base}/accounts`, { code: "5310", name: "Gratuity expense", type: "Expense", subtype: "None", parentId: acc("5000"), isGroup: false });
    const e1 = await admin.post(`${base}/employees`, {
      branchId: ho, code: "E1", name: "Asha Rao", employmentType: "Permanent", dateOfJoining: joined, workEmail: "asha.rao@example.test",
      personal: { bankName: "Test Bank", bankAccountNumber: "001234567890", bankIfsc: "TEST0001234" },
    });
    const e2 = await admin.post(`${base}/employees`, { branchId: ho, code: "E2", name: "Bala K", employmentType: "Permanent", dateOfJoining: joined });
    const basic = await admin.post(`${base}/pay-components`, {
      code: "BASIC", name: "Basic pay", kind: "Earning", calculation: "Fixed", prorate: true, roundToRupee: true, displayOrder: 0, isActive: true,
      expenseAccountId: acc("5300"), payableAccountId: null, baseComponentIds: null, rates: null,
    });
    for (const [e, amount] of [[e1.id, 30000], [e2.id, 20000]] as const)
      await admin.post(`${base}/employees/${e}/salary`, { effectiveFrom: fyStart, lines: [{ componentId: basic.id, amount }] });

    // Payroll for the month: prepared by the admin, approved by the second user.
    await admin.post(`${base}/attendance/months/${mStart}/lock`);
    const run = await admin.post(`${base}/payroll-runs`, { month: mStart });
    await admin.post(`${base}/payroll-runs/${run.id}/submit`);
    await approver.post(`${base}/payroll-runs/${run.id}/approve`);

    // 101 small expense journals so the ledger needs two pages of 100.
    for (let i = 1; i <= 101; i++) {
      const j = await admin.post(`${base}/journals`, {
        branchId: ho, journalDate: mStart, narration: `Paging test ${i}`, type: "Manual",
        lines: [{ accountId: acc("5800"), debit: 10, credit: 0 }, { accountId: acc("1121"), debit: 0, credit: 10 }],
      });
      await admin.post(`${base}/journals/${j.id}/post`);
    }

    await login(page);

    // ---------------------------------------------------------------- exports of a print-only report
    await page.goto(`${cp}/inventory/availability`);
    await expect(page.getByRole("heading", { name: "Stock availability" })).toBeVisible();
    for (const [label, magic] of [["Export CSV", null], ["Export Excel", "PK"], ["Export PDF", "%PDF-"]] as const) {
      const dl = page.waitForEvent("download");
      await page.getByRole("button", { name: label }).click();
      const file = await (await dl).path();
      const head = (await readFile(file!)).subarray(0, 5).toString("latin1");
      if (magic) expect(head.startsWith(magic)).toBe(true);
    }

    // ---------------------------------------------------------------- ledger paging with the balance carried across pages
    await page.goto(`${cp}/reports/ledger?account=${acc("5800")}&from=${mStart}&to=${mEnd}`);
    await expect(page.getByRole("heading", { name: "General ledger" })).toBeVisible();
    await page.getByLabel("Lines per page").selectOption("100");
    await expect(page.getByText("Page 1 of 2 · 101 lines")).toBeVisible();
    await expect(page.getByRole("row").filter({ hasText: "Carried forward to page 2" })).toContainText("1,000.00 Dr");
    await page.getByRole("button", { name: "Next page" }).click();
    await expect(page.getByText("Page 2 of 2 · 101 lines")).toBeVisible();
    await expect(page.getByTestId("brought-forward")).toHaveText("1,000.00 Dr");
    await expect(page.getByRole("row").filter({ hasText: "Closing balance (whole period)" })).toContainText("1,010.00 Dr");
    // The download has every line, not just the page shown.
    const ledgerCsv = page.waitForEvent("download");
    await page.getByRole("button", { name: "Export CSV" }).click();
    const ledgerText = await readFile((await (await ledgerCsv).path())!, "utf8");
    expect(ledgerText.split("\n").filter((l) => l.includes("Paging test")).length).toBe(101);

    // ---------------------------------------------------------------- gratuity rule, report and provision run
    await page.goto(`${cp}/dashboard`);
    await nav(page, "Provisions").click();
    await expect(page.getByRole("heading", { name: "Gratuity & leave-encashment provisions" })).toBeVisible();
    await expect(page.getByText("Needs professional review.")).toBeVisible();
    await page.getByLabel("Days per year of service").fill("15");
    await page.getByLabel("Divisor (days in a month's wage)").fill("26");
    await page.getByLabel("Eligibility (years of service)").fill("5");
    await page.getByRole("combobox", { name: "Expense ledger (Dr)" }).selectOption({ label: "5310 · Gratuity expense" });
    await page.getByRole("combobox", { name: "Provision ledger (Cr)" }).selectOption({ label: "2170 · Gratuity provision" });
    await page.getByLabel("BASIC · Basic pay").check();
    await page.getByRole("button", { name: "Save rule" }).click();
    await expect(page.getByText("Rule saved.")).toBeVisible();
    await expect(page.getByTestId("rule-summary")).toBeVisible();

    await page.locator("label", { hasText: /^As of/ }).locator("input").fill(mEnd);
    const e1Row = page.getByRole("row").filter({ hasText: "E1 · Asha Rao" });
    await expect(e1Row).toContainText(inr(gratuity(30000)));
    await page.getByLabel("Run as of").fill(mEnd);
    await page.getByRole("button", { name: "Prepare provision run" }).click();
    await expect(page.getByRole("heading", { name: /^Gratuity provision — / })).toBeVisible();
    await expect(page.locator(".page-header .badge").first()).toHaveText("Draft");
    // The preparer cannot post their own run.
    await expect(page.getByRole("button", { name: "Approve & post" })).toHaveCount(0);
    const runPath = new URL(page.url()).pathname;
    const a1 = await asApprover(browser, runPath);
    await a1.page.getByRole("button", { name: "Approve & post" }).click();
    await expect(a1.page.getByText("Posted to the ledger.")).toBeVisible();
    await a1.close();
    await page.reload();
    await expect(page.locator(".page-header .badge").first()).toHaveText("Posted");
    await expect(page.getByRole("row").filter({ hasText: "Total" }).last()).toContainText(inr(gratuity(30000) + gratuity(20000)));

    // ---------------------------------------------------------------- bank transfer file and payslip e-mail on the run screen
    await page.goto(`${cp}/payroll/${run.id}`);
    const bank = page.getByTestId("bank-transfer");
    await expect(bank.getByRole("row").filter({ hasText: "E1 · Asha Rao" })).toContainText(`SAL${ym.replace("-", "")}-E1`);
    await expect(bank.getByText(/Left out of the file.*E2 Bala K/)).toBeVisible();
    await expect(bank.getByText(/bank's specification/)).toBeVisible();
    const bankCsv = page.waitForEvent("download");
    await bank.getByRole("button", { name: "Download CSV" }).click();
    const bankText = await readFile((await (await bankCsv).path())!, "utf8");
    expect(bankText).toContain(`001234567890,TEST0001234,30000.00,SAL${ym.replace("-", "")}-E1`);
    expect(bankText).not.toContain("E2");

    const mail = page.getByTestId("payslip-emails");
    await expect(mail.getByText("No e-mail provider is configured")).toBeVisible();
    await mail.getByRole("button", { name: "Send by e-mail" }).click();
    await expect(mail.getByText("Payslips queued for e-mail.")).toBeVisible();
    await expect(mail.getByTestId("email-E1")).toContainText("Queued");
    await expect(mail.getByTestId("email-E1")).toContainText("as***@example.test");
    await expect(mail.getByTestId("email-E2")).toContainText("No e-mail address");
    await expect(mail.getByRole("button", { name: "Send by e-mail" })).toBeDisabled();
    await page.reload();
    await expect(page.getByTestId("payslip-emails").getByTestId("email-E1")).toContainText("Queued");

    // ---------------------------------------------------------------- full-and-final settlement for E2
    await admin.post(`${base}/employees/${e2.id}/exit`, { exitDate: mEnd, reason: "Resignation" });
    await nav(page, "Full & final").click();
    await expect(page.getByRole("heading", { name: "Full & final settlements" })).toBeVisible();
    await page.getByRole("button", { name: "New settlement" }).click();
    await page.getByLabel("Exited employee").selectOption(e2.id);
    await expect(page.getByLabel("Salary days to pay")).toHaveValue("0"); // this month's payroll already paid the salary
    await page.getByLabel("Settlement date").fill(mEnd);
    await page.getByRole("button", { name: "Prepare settlement" }).click();
    await expect(page.getByRole("heading", { name: "Full & final — Bala K" })).toBeVisible();
    await expect(page.getByTestId("settlement-net")).toHaveText(inr(gratuity(20000)));
    await page.getByRole("button", { name: "Submit for approval" }).click();
    await expect(page.getByText("Awaiting approval by another user.")).toBeVisible();
    const settlementPath = new URL(page.url()).pathname;
    const a2 = await asApprover(browser, settlementPath);
    await a2.page.getByRole("button", { name: "Approve & post" }).click();
    await expect(a2.page.getByText("Approved and posted to the ledger.")).toBeVisible();
    await a2.close();
    await page.reload();
    await expect(page.locator(".page-header .badge").first()).toHaveText("Approved");
    // The gratuity is paid from the provision already held for E2.
    await expect(page.getByRole("row").filter({ hasText: "Gratuity" }).first()).toContainText(inr(gratuity(20000)));
    await page.getByRole("button", { name: "Record payment" }).click();
    await page.getByLabel("Payment date").fill(mEnd);
    await page.getByRole("combobox", { name: "Paid from" }).selectOption({ label: "1121 · Primary Bank Account" });
    await page.getByRole("button", { name: `Pay ${inr(gratuity(20000))}` }).click();
    await expect(page.getByText("Payment posted.")).toBeVisible();
    await expect(page.locator(".page-header .badge").first()).toHaveText("Paid");
    const pdf = page.waitForEvent("download");
    await page.getByRole("button", { name: "Statement PDF" }).click();
    expect((await readFile((await (await pdf).path())!)).subarray(0, 5).toString("latin1")).toBe("%PDF-");

    // A second settlement for the same exit is refused.
    await nav(page, "Full & final").click();
    await page.getByRole("button", { name: "New settlement" }).click();
    await page.getByLabel("Exited employee").selectOption(e2.id);
    await page.getByLabel("Settlement date").fill(mEnd);
    await page.getByRole("button", { name: "Prepare settlement" }).click();
    await expect(page.getByText(/already exists/)).toBeVisible();

    // The provision ledger is back to E1's share only: E2's provision was used by the settlement.
    const ledger = await admin.get<{ closingBalance: number }>(`${base}/reports/ledger/${provisionLedger.id}?from=${fyStart}&to=${mEnd}`);
    expect(ledger.closingBalance).toBeCloseTo(gratuity(30000), 2);
  });
});
