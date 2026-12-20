import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.6: a released order is completed with backflush, and MRP plans a sub-assembly and its raw material level by level.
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
test("backflush completion and multi-level MRP", async ({ page }) => {
  const code = `BF${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Backflush MRP");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requireStockAdjustmentApproval: false });
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const income = (await call("GET", "/accounts")).find((a: { code: string }) => a.code === "4100").id;
  const item = (c: string, n: string) => call("POST", "/items", { code: c, name: n, unitId: nos, type: "Stock", hsnCode: "7326", gstRate: 18, incomeAccountId: income });
  const rm = await item("RM", "Steel sheet");
  const sub = await item("SUB", "Bracket assembly");
  const fg = await item("FG", "Cabinet");
  const adj = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: "2026-05-01", reason: "opening",
    lines: [{ itemId: rm.id, quantity: 100, unitCost: 10 }] });
  await call("POST", `/stock-adjustments/${adj.id}/submit`);
  const subBom = await call("POST", "/manufacturing/boms", { code: "BOM-SUB", name: "Bracket BOM", finishedItemId: sub.id, outputQuantity: 1, isActive: true,
    lines: [{ componentItemId: rm.id, quantity: 2, scrapPercent: 0 }] });
  await call("POST", "/manufacturing/boms", { code: "BOM-FG", name: "Cabinet BOM", finishedItemId: fg.id, outputQuantity: 1, isActive: true,
    lines: [{ componentItemId: sub.id, quantity: 4, scrapPercent: 0 }] });

  // Backflush: 10 planned, 9 good + 1 scrap → all 20 sheets issued and 9 brackets received in one step.
  const mo = await call("POST", "/manufacturing/orders", { branchId, bomId: subBom.id, sourceWarehouseId: wh, targetWarehouseId: wh, orderDate: "2026-05-10", plannedQuantity: 10 });
  await call("POST", `/manufacturing/orders/${mo.id}/release`);
  await page.goto(`/c/${companyId}/production-orders/${mo.id}`);
  await page.getByRole("button", { name: "Complete with backflush" }).click();
  const dialog = page.getByRole("dialog");
  await expect(dialog.getByText(/Backflush: the components are issued now/)).toBeVisible();
  await dialog.getByLabel("Completed good quantity").fill("9");
  await dialog.getByLabel("Scrap quantity").fill("1");
  await dialog.getByRole("button", { name: "Complete order" }).click();
  await expect(page.getByText("Components backflushed and finished goods received into stock.")).toBeVisible();
  await expect(page.getByText("Backflushed", { exact: true })).toBeVisible();
  await expect(page.getByRole("cell", { name: "20 NOS" })).toHaveCount(2); // planned and issued

  // Demand for 5 cabinets: 20 brackets needed, 9 on hand → 11 to make → 22 sheets, 80 on hand → sufficient.
  const cust = await call("POST", "/customers", { code: "MRPC", name: "MRP Customer", stateCode: "33", paymentTermsDays: 30 });
  const so = await call("POST", "/sales-orders", { branchId, customerId: cust.id, orderDate: "2026-05-01",
    lines: [{ itemId: fg.id, quantity: 5, rate: 1000, discountPercent: 0, gstRate: 18 }] });
  await call("POST", `/sales-orders/${so.id}/submit`);
  await page.goto(`/c/${companyId}/mrp`);
  await expect(page.getByTestId("mrp-levels")).toHaveText("3");
  const subRow = page.getByTestId("mrp-SUB");
  await expect(subRow).toContainText("For FG");
  await expect(subRow).toContainText("Manufacture");
  await expect(subRow.locator("td").nth(10)).toHaveText("11");
  const rmRow = page.getByTestId("mrp-RM");
  await expect(rmRow).toContainText("For SUB");
  await expect(rmRow.locator("td").nth(4)).toHaveText("22");
  await expect(rmRow).toContainText("Sufficient");
  if (shots) await page.screenshot({ path: `${shots}/mrp-multilevel.png`, fullPage: true });
});
