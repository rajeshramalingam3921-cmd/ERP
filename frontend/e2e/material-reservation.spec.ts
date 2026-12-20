import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.16: a released production order and a maintenance work order reserve stock; the reservation blocks another order and is used up by the issue.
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


async function pick(select: import("@playwright/test").Locator, text: string) {
  const value = await select.locator("option", { hasText: text }).first().getAttribute("value");
  expect(value, `option containing "${text}"`).toBeTruthy();
  await select.selectOption(value!);
}

test("material reservations for production and maintenance", async ({ page }) => {
  const code = `MR${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Material reservation");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requireStockAdjustmentApproval: false, hardStockReservations: true });
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const income = (await call("GET", "/accounts")).find((a: { code: string }) => a.code === "4100").id;
  const item = (c: string, n: string) => call("POST", "/items", { code: c, name: n, unitId: nos, type: "Stock", hsnCode: "7326", gstRate: 18, incomeAccountId: income });
  const rm = await item("RMX", "Steel rod");
  const fg = await item("FGX", "Shaft");
  const adj = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: "2026-05-01", reason: "opening",
    lines: [{ itemId: rm.id, quantity: 10, unitCost: 10 }] });
  await call("POST", `/stock-adjustments/${adj.id}/submit`);
  const bom = await call("POST", "/manufacturing/boms", { code: "BOM-X", name: "Shaft BOM", finishedItemId: fg.id, outputQuantity: 1, isActive: true,
    lines: [{ componentItemId: rm.id, quantity: 4, scrapPercent: 0 }] });
  const order = async (qty: number) => {
    const mo = await call("POST", "/manufacturing/orders", { branchId, bomId: bom.id, sourceWarehouseId: wh, targetWarehouseId: wh, orderDate: "2026-05-10", plannedQuantity: qty });
    return call("POST", `/manufacturing/orders/${mo.id}/release`);
  };
  const mo1 = await order(2);
  const mo2 = await order(1);

  // MO1 reserves 8 of the 10 rods from its page.
  await page.goto(`/c/${companyId}/production-orders/${mo1.id}`);
  const panel = page.getByLabel("Material reservations");
  await expect(panel).toContainText("Nothing reserved");
  await panel.getByRole("button", { name: "Reserve materials" }).click();
  await expect(panel).toContainText("Materials reserved.");
  await expect(panel.getByRole("row", { name: /RMX/ })).toContainText("Held");
  await expect(panel.getByRole("row", { name: /RMX/ })).toContainText("8");

  // MO2 gets only the 2 left (short by 2), and its issue of 4 is refused.
  await page.goto(`/c/${companyId}/production-orders/${mo2.id}`);
  await panel.getByRole("button", { name: "Reserve materials" }).click();
  await expect(panel).toContainText("Not enough free stock");
  await expect(panel.getByRole("row", { name: /RMX/ })).toContainText("Short");
  await page.getByRole("button", { name: "Issue raw materials" }).click();
  await expect(page.getByText(/reserved for other orders/)).toBeVisible();

  // MO1's issue uses its own reservation.
  await page.goto(`/c/${companyId}/production-orders/${mo1.id}`);
  await page.getByRole("button", { name: "Issue raw materials" }).click();
  await expect(page.getByText("Raw materials issued to WIP.")).toBeVisible();
  await expect(panel.getByRole("row", { name: /RMX/ })).toContainText("8");

  // MO2 is cancelled (its 2 rods are freed); a work order reserves 1 of the 2 rods left, then releases it.
  await call("POST", `/manufacturing/orders/${mo2.id}/cancel`, { reason: "Not needed" });
  const eq = await call("POST", "/maintenance/equipment", { code: "LATHE", name: "Lathe", branchId, criticality: "High" });
  const wo = await call("POST", "/maintenance/work-orders", { equipmentId: eq.id, type: "Corrective", priority: "High", description: "Spindle", plannedDate: "2026-06-10" });
  await page.goto(`/c/${companyId}/maintenance-orders/${wo.id}`);
  await panel.getByRole("button", { name: "Reserve spares" }).click();
  await pick(page.getByLabel("Spare 1", { exact: true }), "RMX");
  await page.getByLabel("Spare 1 quantity").fill("1");
  await page.getByRole("button", { name: "Reserve", exact: true }).click();
  await expect(panel).toContainText("Spares reserved.");
  await expect(panel.getByRole("row", { name: /RMX/ })).toContainText("Held");
  if (shots) await page.screenshot({ path: `${shots}/material-reservations.png`, fullPage: true });
  await panel.getByRole("button", { name: "Release" }).click();
  await page.getByLabel("Release reason").fill("Spindle repaired outside");
  await page.getByRole("dialog").getByRole("button", { name: "Release" }).click();
  await expect(panel.getByRole("row", { name: /RMX/ })).toContainText("Closed");
  await expect(panel).toContainText("Spindle repaired outside");
});
