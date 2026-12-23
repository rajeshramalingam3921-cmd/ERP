import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.1: cash book shows day-wise receipts, payments and running balance, and flags negative cash.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;

async function newCompany(page: Page, code: string, name: string) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`${name} ${code}`);
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByLabel("Require a second person").uncheck();
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
  return page.url().match(/\/c\/([0-9a-f-]{36})/)![1];
}

async function apiClient(request: APIRequestContext, companyId: string, who = email, pass = password) {
  const login = await request.post("/api/v1/auth/login", { data: { email: who, password: pass } });
  expect(login.ok(), await login.text()).toBeTruthy();
  const token = (await login.json()).accessToken as string;
  const base = `/api/v1/companies/${companyId}`;
  return async (method: "GET" | "POST" | "PUT", path: string, data?: unknown) => {
    const r = await request.fetch(`${base}${path}`, { method, data, headers: { authorization: `Bearer ${token}` } });
    expect(r.ok(), `${method} ${path}: ${r.status()} ${await r.text()}`).toBeTruthy();
    return r.json();
  };
}

test("cash book: day totals, running balance, negative cash warning and bank book", async ({ page }) => {
  const code = `CB${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Cash book");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requireJournalApproval: false });
  const branchId = (await call("GET", "/branches"))[0].id;
  const acc: Record<string, string> = Object.fromEntries((await call("GET", "/accounts")).map((a: { code: string; id: string }) => [a.code, a.id]));
  const post = async (d: string, narration: string, lines: [string, number, number][]) => {
    const j = await call("POST", "/journals", { branchId, journalDate: d, narration, type: "Manual",
      lines: lines.map(([a, debit, credit]) => ({ accountId: acc[a], debit, credit })) });
    await call("POST", `/journals/${j.id}/post`);
  };
  await post("2026-04-01", "Capital in cash", [["1110", 10000, 0], ["3100", 0, 10000]]);
  await post("2026-04-02", "Office expense", [["5200", 1500, 0], ["1110", 0, 1500]]);
  await post("2026-04-03", "Deposit to bank", [["1121", 12000, 0], ["1110", 0, 12000]]);

  await page.goto(`/c/${companyId}/reports/cash-book?from=2026-04-01&to=2026-04-30&account=${acc["1110"]}`);
  await expect(page.getByRole("heading", { name: "Cash and bank book" })).toBeVisible();
  const book = page.getByTestId("cash-book");
  await expect(book.getByText("Opening balance")).toBeVisible();
  await expect(page.getByTestId("day-2026-04-01")).toContainText("10,000.00 Dr");
  await expect(page.getByTestId("day-2026-04-02")).toContainText("8,500.00 Dr");
  await expect(page.getByTestId("day-2026-04-03")).toContainText("3,500.00 Cr");
  await expect(book.getByText("Primary Bank Account")).toBeVisible();
  await expect(page.getByText(/Cash went negative at the end of 1 day\(s\)/)).toBeVisible();
  await expect(page.getByTestId("closing")).toHaveText("3,500.00 Cr");
  if (shots) await page.screenshot({ path: `${shots}/cash-book.png`, fullPage: true });

  // Switch to the bank account: no negative-cash warning, deposit shown as a receipt.
  const bankId = acc["1121"];
  await page.getByLabel("Cash or bank account").selectOption(bankId);
  await expect(page.getByTestId("closing")).toHaveText("12,000.00 Dr");
  await expect(page.getByText(/Cash went negative/)).toHaveCount(0);
  // Only cash and bank accounts are offered.
  await expect(page.getByLabel("Cash or bank account").locator("option", { hasText: "3100" })).toHaveCount(0);
});
