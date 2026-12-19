import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Gap G2: quality stock. An inspection-required item is received through the API; the hold, the usage decision, the blocked
// stock and its release are driven and checked through the UI.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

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

async function apiClient(request: APIRequestContext, companyId: string) {
  const login = await request.post("/api/v1/auth/login", { data: { email, password } });
  expect(login.ok()).toBeTruthy();
  const token = (await login.json()).accessToken as string;
  const base = `/api/v1/companies/${companyId}`;
  return async (method: "GET" | "POST" | "PUT", path: string, data?: unknown) => {
    const r = await request.fetch(`${base}${path}`, { method, data, headers: { authorization: `Bearer ${token}` } });
    expect(r.ok(), `${method} ${path}: ${r.status()} ${await r.text()}`).toBeTruthy();
    return r.json();
  };
}

test("quality stock: receipt held for inspection, rejected quantity blocked, release after rework", async ({ page }) => {
  const code = `QS${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Quality stock");
  const call = await apiClient(page.request, companyId);
  // Purchase orders post without a second approver in this test company.
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requirePurchaseApproval: false });
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const item = await call("POST", "/items", { code: "PIN", name: "Locating pin", unitId: nos, type: "Stock", hsnCode: "7318", gstRate: 18, inspectionRequired: true });
  await call("PUT", `/quality/plans/${item.id}`, { characteristics: [{ name: "Visual", kind: "PassFail" }] });
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const stockAcc = (await call("GET", "/accounts")).find((a: { code: string }) => a.code === "1140").id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const sup = await call("POST", "/suppliers", { code: "PINSUP", name: "Pin supplier", stateCode: "33", paymentTermsDays: 30 });
  const po = await call("POST", "/purchase-orders", { branchId, supplierId: sup.id, orderDate: "2026-05-02",
    lines: [{ itemId: item.id, description: "Pin", accountId: stockAcc, quantity: 10, uom: "NOS", rate: 5, gstRate: 0 }] });
  const sub = await call("POST", `/purchase-orders/${po.id}/submit`);
  expect(sub.status).toBe("Approved");
  const full = await call("GET", `/purchase-orders/${po.id}`);
  const grn = await call("POST", "/goods-receipts", { purchaseOrderId: po.id, receiptDate: "2026-05-05", warehouseId: wh,
    lines: [{ purchaseOrderLineId: full.lines[0].id, quantity: 10 }] });
  await call("POST", `/goods-receipts/${grn.id}/post`);
  await page.reload();

  // The item master shows the flag; availability shows all 10 in quality and none available.
  await nav(page, "Availability").click();
  const row = page.getByRole("row").filter({ hasText: "PIN" });
  await expect(row).toContainText("10 NOS");
  await expect(row.getByRole("cell").nth(4)).toHaveText("10"); // in quality
  await expect(row.getByRole("cell").nth(7)).toHaveText("0"); // available

  // The automatic lot holds the receipt; record a failed check and decide 8 accepted, 2 rejected.
  await nav(page, "Inspection lots").click();
  await page.getByRole("link", { name: /^QL\/HO\// }).first().click();
  await expect(page.getByText(/is in quality inspection and cannot be used until the usage decision/)).toBeVisible();
  await expect(page.getByText("opened automatically on receipt")).toBeVisible();
  await page.getByLabel("Visual result").selectOption("false");
  await page.getByLabel("Accepted quantity").fill("8");
  await page.getByLabel("Rejected quantity").fill("2");
  await page.getByLabel(/^Note/).fill("8 sorted good");
  await page.getByRole("button", { name: "Record decision" }).click();
  await expect(page.getByText("Usage decision recorded.")).toBeVisible();
  await expect(page.getByText(/2 rejected into blocked stock/)).toBeVisible();

  // Release one blocked unit after rework.
  await page.getByLabel("Release quantity").fill("1");
  await page.getByLabel("Release reason").fill("Reworked and re-checked");
  await page.getByRole("button", { name: "Release to available stock" }).click();
  await expect(page.getByText("Released from blocked stock.")).toBeVisible();
  await expect(page.getByText(/1 released since/)).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/quality-stock-lot.png`, fullPage: true });

  await nav(page, "Availability").click();
  const after = page.getByRole("row").filter({ hasText: "PIN" });
  await expect(after.getByRole("cell").nth(4)).toHaveText("");
  await expect(after.getByRole("cell").nth(5)).toHaveText("1"); // blocked
  await expect(after.getByRole("cell").nth(7)).toHaveText("9"); // available
});
