import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.13: standard cost roll-up from BOM and routing, released by a second person, and the variance report.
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
test("standard cost roll-up and release", async ({ page, playwright, baseURL }) => {
  const code = `SC${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Standard cost");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { name: company.name, stateCode: "33", requireJournalApproval: false, requireStockAdjustmentApproval: false });
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const item = async (c: string) => (await call("POST", "/items", { code: c, name: `Item ${c}`, unitId: nos, type: "Stock", hsnCode: "7326", gstRate: 18, salesRate: 100, incomeAccountId: acc("4100") })).id;
  const rm = await item("RM-1");
  const fg = await item("FG-1");
  const adj = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: "2026-04-01", reason: "Opening", lines: [{ itemId: rm, quantity: 100, unitCost: 10 }] });
  await call("POST", `/stock-adjustments/${adj.id}/submit`);
  const bom = await call("POST", "/manufacturing/boms", { code: "BOM-FG1", name: "FG", finishedItemId: fg, outputQuantity: 1, standardOverhead: 3, isActive: true,
    lines: [{ componentItemId: rm, quantity: 2, scrapPercent: 10 }] });
  const wc = await call("POST", "/manufacturing/work-centres", { code: "CUT", name: "Laser", costRatePerHour: 600, capacityHoursPerDay: 8 });
  await call("PUT", `/manufacturing/boms/${bom.id}/routing`, { operations: [{ sequence: 10, workCentreId: wc.id, description: "Cut", setupMinutes: 10, runMinutesPerUnit: 6 }] });

  // RM 2.2 × 10 = 22; cut (10/10 + 6) min at 10/min = 70; overhead 3 → 95.
  await page.goto(`/c/${companyId}/standard-costs`);
  await page.getByLabel("Item", { exact: true }).selectOption({ label: "FG-1 · Item FG-1" });
  await page.getByLabel("Effective from").fill("2026-04-01");
  await page.getByLabel("Lot size").fill("10");
  await page.getByRole("button", { name: "Roll up" }).click();
  await expect(page.getByText("Draft standard cost saved.")).toBeVisible();
  const row = page.getByTestId("std-FG-1-Draft");
  await expect(row).toContainText("95.00");
  await expect(page.getByTestId("std-lines")).toContainText("Moving average on hand");
  // The preparer cannot release their own standard.
  await row.getByRole("button", { name: "Release" }).click();
  await expect(page.getByText("Another person must release")).toBeVisible();

  const approverEmail = `appr-${code.toLowerCase()}@e2e.vornlo.test`;
  const roles = await call("GET", "/roles");
  await call("POST", "/users", { email: approverEmail, fullName: "Cost Approver", initialPassword: "E2e-Approver-Pass-1!", roles: [{ roleId: roles.find((r: { name: string }) => r.name === "Approver").id }] });
  const apprCtx = await playwright.request.newContext({ baseURL });
  const appr = await apiClient(apprCtx, companyId, approverEmail, "E2e-Approver-Pass-1!");
  for (const s of await appr("GET", "/standard-costs?status=Draft")) await appr("POST", `/standard-costs/${s.id}/release`);
  await apprCtx.dispose();

  await page.reload();
  await expect(page.getByTestId("std-FG-1-Released")).toContainText("95.00");
  if (shots) await page.screenshot({ path: `${shots}/standard-costs.png`, fullPage: true });

  await page.goto(`/c/${companyId}/reports/standard-cost-variance?from=2026-04-01&to=2027-03-31`);
  await expect(page.getByRole("heading", { name: "Standard cost variance" })).toBeVisible();
  await expect(page.getByTestId("variance-rows")).toContainText("No receipts of standard-costed items");
});
