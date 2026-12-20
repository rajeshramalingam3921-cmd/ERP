import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.8: financial ratios from posted journals; n/a where the denominator is zero.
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
    return r.status() === 204 ? null : r.json();
  };
}
test("financial ratios report", async ({ page }) => {
  const code = `FR${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Ratios");
  const call = await apiClient(page.request, companyId);
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const j = await call("POST", "/journals", { branchId, journalDate: "2026-04-01", narration: "Opening", type: "Manual", lines: [
    { accountId: acc("1110"), debit: 50000, credit: 0 }, { accountId: acc("3100"), debit: 0, credit: 30000 }, { accountId: acc("2150"), debit: 0, credit: 20000 }] });
  await call("POST", `/journals/${j.id}/post`);

  await page.goto(`/c/${companyId}/reports/financial-ratios?from=2026-04-01&to=2027-03-31`);
  await expect(page.getByTestId("ratio-value-current")).toHaveText("2.50×");
  await expect(page.getByTestId("ratio-value-cash")).toHaveText("2.50×");
  await expect(page.getByTestId("ratio-value-gross_margin")).toHaveText("n/a");   // no income yet
  if (shots) await page.screenshot({ path: `${shots}/financial-ratios.png`, fullPage: true });
});
