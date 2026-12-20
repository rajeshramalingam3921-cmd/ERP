import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Gap G5: spares are issued from stock to a maintenance work order from the work-order screen, and their cost shows on the order.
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

test("maintenance spares: issue from the work order, cost on the order, cancel refused", async ({ page }) => {
  const code = `MS${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Maintenance spares");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requireStockAdjustmentApproval: false });
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const item = await call("POST", "/items", { code: "BRG6204", name: "Bearing 6204", unitId: nos, type: "Stock", hsnCode: "8482", gstRate: 18 });
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const opening = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: "2026-06-01", reason: "Opening",
    lines: [{ itemId: item.id, quantity: 10, unitCost: 50 }] });
  expect((await call("POST", `/stock-adjustments/${opening.id}/submit`)).status).toBe("Posted");
  const branchId = (await call("GET", "/branches"))[0].id;
  const eq = await call("POST", "/maintenance/equipment", { code: "PRESS", name: "Power press", branchId, criticality: "High" });
  const wo = await call("POST", "/maintenance/work-orders", { equipmentId: eq.id, type: "Corrective", priority: "High", description: "Bearing noise", plannedDate: "2026-06-10" });

  await page.goto(`/c/${companyId}/maintenance-orders/${wo.id}`);
  const spares = page.getByLabel("Spares from stock");
  await expect(spares).toContainText("0.00");
  await spares.getByRole("link", { name: "Issue spares" }).click();
  await expect(page.getByRole("heading", { name: "New stock adjustment" })).toBeVisible();
  await expect(page.getByLabel("Adjustment type")).toHaveValue("Issue");
  await expect(page.getByLabel("Maintenance work order")).toHaveValue(wo.id);
  await pick(page.getByLabel("Warehouse"), "MAIN");
  await page.getByLabel("Reason").fill("Spares for press");
  await pick(page.getByLabel("Line 1 item"), "BRG6204");
  await page.getByLabel("Line 1 quantity").fill("3");
  await page.getByRole("button", { name: "Save draft" }).click();
  await expect(page.getByRole("heading", { name: /^SA\// })).toBeVisible();
  await expect(page.getByRole("link", { name: wo.number })).toBeVisible();
  await page.getByRole("button", { name: "Post", exact: true }).click();
  await expect(page.locator(".badge").first()).toHaveText("Posted");

  await page.getByRole("link", { name: wo.number }).click();
  await expect(spares).toContainText("150.00");
  await expect(spares.getByRole("row", { name: /SA\// })).toContainText("Posted");
  if (shots) await page.screenshot({ path: `${shots}/maintenance-spares.png`, fullPage: true });
  await page.getByRole("button", { name: "Cancel", exact: true }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel("Reason").fill("Not needed");
  await dialog.getByRole("button", { name: "Cancel work order" }).click();
  await expect(dialog.getByText(/Spares are issued to this work order/)).toBeVisible();
});
