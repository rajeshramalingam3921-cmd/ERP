import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.5: a draft challan is picked from its bin, packed into cartons and dispatched; the store sees the pick list in its queue.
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
test("pick list and packing before dispatch", async ({ page }) => {
  const code = `PP${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E pick pack");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requireStockAdjustmentApproval: false });
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const unit = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const item = await call("POST", "/items", { code: "BRK-1", name: "Steel bracket", unitId: unit, type: "Stock", hsnCode: "7326", gstRate: 18, salesRate: 100, incomeAccountId: acc("4100") });
  const bin = await call("POST", "/warehouse-bins", { warehouseId: wh, code: "A-01-R1", zone: "A" });
  await call("POST", `/warehouse-bins/assign-item/${item.id}`, { binId: bin.id });
  const adj = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: "2026-04-01", reason: "Opening stock",
    lines: [{ itemId: item.id, quantity: 50, unitCost: 40 }] });
  await call("POST", `/stock-adjustments/${adj.id}/submit`);
  const cust = await call("POST", "/customers", { code: "PPCUST", name: "Pick Customer", stateCode: "33", paymentTermsDays: 30 });
  const so = await call("POST", "/sales-orders", { branchId, customerId: cust.id, orderDate: "2026-05-01",
    lines: [{ itemId: item.id, quantity: 10, rate: 100, discountPercent: 0, gstRate: 18 }] });
  const order = await call("POST", `/sales-orders/${so.id}/submit`);
  const d = await call("POST", "/deliveries", { salesOrderId: order.id, deliveryDate: "2026-05-05", warehouseId: wh,
    lines: [{ salesOrderLineId: order.lines[0].id, quantity: 10 }] });

  await page.goto(`/c/${companyId}/deliveries/${d.id}`);
  const card = page.getByLabel("Picking and packing");
  await card.getByRole("button", { name: "Create pick list" }).click();
  const pick = page.getByTestId("pick-list");
  await expect(pick).toContainText("A-01-R1");
  await expect(pick).toContainText("BRK-1");
  // Dispatch is refused until the goods are picked.
  await page.getByRole("button", { name: "Dispatch" }).click();
  await expect(page.getByText(/has not been confirmed/).first()).toBeVisible();

  // The store sees it in the queue.
  await page.goto(`/c/${companyId}/pick-lists`);
  await expect(page.getByTestId("pick-lists")).toContainText("[A-01-R1] BRK-1 × 10");
  await page.getByRole("link", { name: "Open challan" }).click();

  await card.getByRole("button", { name: "Record picking" }).click();
  await card.getByLabel("Picked line 1").fill("10");
  await card.getByRole("button", { name: "Confirm picked" }).click();
  await expect(card.getByText("Picked", { exact: true })).toBeVisible();

  // Two cartons: 6 + 4.
  for (const [qty, kg] of [["6", "7.5"], ["4", "5"]]) {
    await card.getByRole("button", { name: "Add package" }).click();
    const dialog = page.getByRole("dialog");
    await dialog.getByLabel("Gross weight (kg)").fill(kg);
    await dialog.getByLabel("Pack line 1").fill(qty);
    await dialog.getByRole("button", { name: "Save package" }).click();
    await expect(dialog).toBeHidden();
  }
  await expect(page.getByTestId("packages")).toContainText("2 packages");
  await expect(page.getByTestId("gross-weight")).toHaveText("12.5");
  if (shots) await page.screenshot({ path: `${shots}/pick-pack.png`, fullPage: true });

  await page.getByRole("button", { name: "Dispatch" }).click();
  await expect(page.getByText("Dispatched.")).toBeVisible();
  await expect(card.getByRole("button", { name: /Remove package/ })).toHaveCount(0);
});
