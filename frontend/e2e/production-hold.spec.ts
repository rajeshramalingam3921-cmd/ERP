import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Gap G6: a production order is put on hold, rescheduled and resumed from its screen.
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


test("production order: hold blocks the next step, reschedule with a reason, resume", async ({ page }) => {
  const code = `PH${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Production hold");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requireStockAdjustmentApproval: false });
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const rm = await call("POST", "/items", { code: "RM", name: "Sheet", unitId: nos, type: "Stock", hsnCode: "7208", gstRate: 18 });
  const fg = await call("POST", "/items", { code: "FG", name: "Box", unitId: nos, type: "Stock", hsnCode: "8538", gstRate: 18 });
  const adj = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: "2026-05-01", reason: "opening",
    lines: [{ itemId: rm.id, quantity: 100, unitCost: 10 }] });
  await call("POST", `/stock-adjustments/${adj.id}/submit`);
  const bom = await call("POST", "/manufacturing/boms", { code: "BOM-FG", name: "Box BOM", finishedItemId: fg.id, outputQuantity: 1, isActive: true,
    lines: [{ componentItemId: rm.id, quantity: 2, scrapPercent: 0 }] });
  const mo = await call("POST", "/manufacturing/orders", { branchId, bomId: bom.id, sourceWarehouseId: wh, targetWarehouseId: wh, orderDate: "2026-05-10",
    plannedDate: "2026-05-15", plannedQuantity: 10 });
  await call("POST", `/manufacturing/orders/${mo.id}/release`);

  await page.goto(`/c/${companyId}/production-orders/${mo.id}`);
  await expect(page.getByRole("button", { name: "Issue raw materials" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Record confirmation" })).toBeVisible();
  await page.getByRole("button", { name: "Put on hold" }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel("Reason").fill("Die broken");
  await dialog.getByRole("button", { name: "Put on hold" }).click();
  await expect(page.getByText(/On hold since .*: Die broken/)).toBeVisible();
  await expect(page.getByRole("button", { name: "Issue raw materials" })).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "Shop-floor confirmations" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Record confirmation" })).toHaveCount(0);
  // The server refuses the next step too, whatever the screen shows.
  const blocked = await page.request.post(`/api/v1/companies/${companyId}/manufacturing/orders/${mo.id}/issue`, { data: { issueDate: "2026-05-12" },
    headers: { authorization: `Bearer ${(await (await page.request.post("/api/v1/auth/login", { data: { email, password } })).json()).accessToken}` } });
  expect(blocked.status()).toBe(422);

  await page.getByRole("button", { name: "Reschedule" }).click();
  await dialog.getByLabel("New planned date").fill("2026-05-25");
  await dialog.getByLabel("Reschedule reason").fill("Waiting for the die");
  await dialog.getByRole("button", { name: "Save new date" }).click();
  await expect(page.getByText("(rescheduled 1×)")).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/production-hold.png`, fullPage: true });

  await page.getByRole("button", { name: "Resume" }).click();
  await expect(page.getByText(/On hold since/)).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Record confirmation" })).toBeVisible();
  await page.getByRole("button", { name: "Issue raw materials" }).click();
  await expect(page.getByText("Raw materials issued to WIP.")).toBeVisible();
});
