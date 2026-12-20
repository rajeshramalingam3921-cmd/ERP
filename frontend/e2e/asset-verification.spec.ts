import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.10: asset physical verification — start a sheet, record found / not found, complete.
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
test("asset physical verification", async ({ page, playwright, baseURL }) => {
  const code = `AV${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Asset verification");
  const call = await apiClient(page.request, companyId);
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const cat = await call("POST", "/asset-categories", { code: "PLANT", name: "Plant", assetAccountId: acc("1210"), accumulatedDepreciationAccountId: acc("1220"),
    depreciationExpenseAccountId: acc("5600"), disposalGainAccountId: acc("4300"), disposalLossAccountId: acc("5800"), defaultMethod: "StraightLine",
    defaultUsefulLifeMonths: 60, defaultResidualPercent: 0, taxOpeningWdv: 0 });
  for (const [c, cost] of [["LATHE", 100000], ["PRESS", 50000]] as const) {
    const a = await call("POST", "/assets", { branchId, categoryId: cat.id, code: c, name: `Machine ${c}`, location: "Shop floor" });
    // The administrator requests; asset transactions need a different approver, so capitalise through a second user.
    await call("POST", `/assets/${a.id}/transactions`, { type: "Capitalisation", date: "2026-04-10", amount: cost, creditAccountId: acc("1121") });
  }
  const approverEmail = `appr-${code.toLowerCase()}@e2e.vornlo.test`;
  const roles = await call("GET", "/roles");
  await call("POST", "/users", { email: approverEmail, fullName: "Asset Approver", initialPassword: "E2e-Approver-Pass-1!", roles: [{ roleId: roles.find((r: { name: string }) => r.name === "Asset approver").id }] });
  const apprCtx = await playwright.request.newContext({ baseURL });
  const appr = await apiClient(apprCtx, companyId, approverEmail, "E2e-Approver-Pass-1!");
  for (const t of await appr("GET", "/asset-transactions?status=Pending")) await appr("POST", `/asset-transactions/${t.id}/approve`, {});
  await apprCtx.dispose();

  await page.goto(`/c/${companyId}/asset-verifications`);
  await page.getByLabel("Location").fill("Shop floor");
  await page.getByRole("button", { name: "Start verification" }).click();
  await expect(page.getByTestId("verification-lines")).toContainText("LATHE");
  await page.getByLabel("LATHE result").selectOption("Found");
  await page.getByLabel("LATHE condition").selectOption("Damaged");
  await page.getByLabel("PRESS result").selectOption("NotFound");
  await page.getByRole("button", { name: /Save results/ }).click();
  await expect(page.getByText("Results saved.")).toBeVisible();
  await expect(page.getByTestId("not-found")).toHaveText("1");
  await page.getByRole("button", { name: "Complete" }).click();
  await expect(page.getByText("Verification completed.")).toBeVisible();
  await expect(page.getByTestId("verification-lines")).toContainText("Damaged");
  if (shots) await page.screenshot({ path: `${shots}/asset-verification.png`, fullPage: true });
});
