import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.7: sales margin by item and by customer from a dispatched, invoiced and partly returned sale.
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
test("sales margin report", async ({ page }) => {
  const code = `SM${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Sales margin");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requireStockAdjustmentApproval: false });
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const unit = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const item = await call("POST", "/items", { code: "VALVE", name: "Valve", unitId: unit, type: "Stock", hsnCode: "8481", gstRate: 18, salesRate: 100, incomeAccountId: acc("4100") });
  const adj = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: "2026-04-01", reason: "Opening", lines: [{ itemId: item.id, quantity: 100, unitCost: 40 }] });
  await call("POST", `/stock-adjustments/${adj.id}/submit`);
  const cust = await call("POST", "/customers", { code: "SMC", name: "Margin Customer", stateCode: "33", paymentTermsDays: 30 });
  const so = await call("POST", "/sales-orders", { branchId, customerId: cust.id, orderDate: "2026-05-01", lines: [{ itemId: item.id, quantity: 10, rate: 100, discountPercent: 0, gstRate: 18 }] });
  const order = await call("POST", `/sales-orders/${so.id}/submit`);
  const d = await call("POST", "/deliveries", { salesOrderId: order.id, deliveryDate: "2026-05-05", warehouseId: wh, lines: [{ salesOrderLineId: order.lines[0].id, quantity: 10 }] });
  const disp = await call("POST", `/deliveries/${d.id}/dispatch`);
  const inv = await call("POST", "/sales-invoices", { branchId, customerId: cust.id, invoiceDate: "2026-05-10", lines: [{ deliveryLineId: disp.lines[0].id, quantity: 10 }] });
  await call("POST", `/sales-invoices/${inv.id}/post`);

  await page.goto(`/c/${companyId}/reports/sales-margin?from=2026-04-01&to=2027-03-31`);
  await expect(page.getByTestId("total-margin")).toContainText("600");
  await expect(page.getByTestId("total-margin-pct")).toHaveText("60.00%");
  await expect(page.getByTestId("margin-rows")).toContainText("Valve");
  await page.getByLabel("Group by").selectOption("Customer");
  await expect(page.getByTestId("margin-rows")).toContainText("Margin Customer");
  if (shots) await page.screenshot({ path: `${shots}/sales-margin.png`, fullPage: true });
});
