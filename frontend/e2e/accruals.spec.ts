import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.9: an accrual journal set to auto-reverse, reversed from the Accruals page.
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
test("accrual auto-reversal", async ({ page }) => {
  const code = `AC${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Accruals");
  const call = await apiClient(page.request, companyId);
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;

  // The journal form offers the auto-reversal date for journal vouchers.
  await page.goto(`/c/${companyId}/journals/new`);
  await expect(page.getByLabel("Auto-reverse on")).toBeVisible();

  const j = await call("POST", "/journals", { branchId, journalDate: "2026-05-31", narration: "Rent accrual May", type: "Manual", autoReverseOn: "2026-06-01", lines: [
    { accountId: acc("5400"), debit: 25000, credit: 0 }, { accountId: acc("2150"), debit: 0, credit: 25000 }] });
  const posted = await call("POST", `/journals/${j.id}/post`);

  await page.goto(`/c/${companyId}/accruals`);
  await expect(page.getByTestId("accruals")).toContainText(posted.number);
  await expect(page.getByTestId("accruals")).toContainText("Due");
  await page.getByRole("button", { name: /Post due reversals \(1\)/ }).click();
  await expect(page.getByTestId("run-result")).toContainText("1 reversal(s) posted");
  await expect(page.getByTestId("accruals")).toContainText("No posted accruals awaiting reversal");
  const after = await call("GET", `/journals/${j.id}`);
  expect(after.status).toBe("Reversed");
  if (shots) await page.screenshot({ path: `${shots}/accruals.png`, fullPage: true });

  // The filter of the journals list offers the statuses of a journal, not those of other documents, and the server knows each of them.
  await page.goto(`/c/${companyId}/journals`);
  const filter = page.getByLabel("Status");
  await expect(filter.locator("option")).toHaveText(["All statuses", "Draft", "Pending approval", "Posted", "Reversed", "Cancelled"]);
  for (const status of await filter.locator("option:not([value=''])").evaluateAll((o) => o.map((x) => (x as HTMLOptionElement).value))) {
    const answer = page.waitForResponse((r) => r.url().includes(`/journals?status=${status}&`));
    await filter.selectOption(status);
    expect((await answer).status(), status).toBe(200);
  }
  await filter.selectOption("Reversed");
  await expect(page.getByRole("row", { name: /Rent accrual May/ }).first()).toBeVisible();
});
