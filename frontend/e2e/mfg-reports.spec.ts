import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.17: batch genealogy, production yield / WIP and rejection-rate reports on data built through the API.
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

test("manufacturing and quality reports", async ({ page, browser }) => {
  test.setTimeout(120_000);
  const code = `MF${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Mfg reports");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requireStockAdjustmentApproval: false });
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const income = (await call("GET", "/accounts")).find((a: { code: string }) => a.code === "4100").id;
  const item = (c: string, n: string, trackBatch: boolean) => call("POST", "/items", { code: c, name: n, unitId: nos, type: "Stock", hsnCode: "7326", gstRate: 18, incomeAccountId: income, trackBatch });
  const rm = await item("STEEL", "Steel coil", true);
  const fg = await item("PANEL", "Door panel", true);
  const adj = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: "2026-05-01", reason: "opening",
    lines: [{ itemId: rm.id, quantity: 20, unitCost: 10, batchNo: "COIL-7" }] });
  await call("POST", `/stock-adjustments/${adj.id}/submit`);
  const bom = await call("POST", "/manufacturing/boms", { code: "BOM-P", name: "Panel BOM", finishedItemId: fg.id, outputQuantity: 1, isActive: true,
    lines: [{ componentItemId: rm.id, quantity: 2, scrapPercent: 0 }] });
  const mo = await call("POST", "/manufacturing/orders", { branchId, bomId: bom.id, sourceWarehouseId: wh, targetWarehouseId: wh, orderDate: "2026-05-10", plannedQuantity: 5 });
  const rel = await call("POST", `/manufacturing/orders/${mo.id}/release`);
  await call("POST", `/manufacturing/orders/${mo.id}/issue`, { issueDate: "2026-05-10", overrides: [{ componentId: rel.components[0].id, batchNo: "COIL-7" }] });
  await call("POST", `/manufacturing/orders/${mo.id}/complete`, { completionDate: "2026-05-11", completedQuantity: 4, scrapQuantity: 1, overheadCost: 0, finishedBatchNo: "PNL-1" });
  const mo2 = await call("POST", "/manufacturing/orders", { branchId, bomId: bom.id, sourceWarehouseId: wh, targetWarehouseId: wh, orderDate: "2026-05-12", plannedQuantity: 1 });
  const rel2 = await call("POST", `/manufacturing/orders/${mo2.id}/release`);
  await call("POST", `/manufacturing/orders/${mo2.id}/issue`, { issueDate: "2026-05-12", overrides: [{ componentId: rel2.components[0].id, batchNo: "COIL-7" }] });

  // Genealogy: panel batch PNL-1 back to coil COIL-7, then forward from the coil.
  await page.goto(`/c/${companyId}/reports/batch-genealogy`);
  await pick(page.getByLabel("Item"), "PANEL");
  await page.getByLabel("Batch").fill("PNL-1");
  await page.getByRole("button", { name: "Trace", exact: true }).click();
  const links = page.getByLabel("Production links");
  await expect(links.getByRole("row", { name: new RegExp(rel.number) })).toContainText("STEEL / COIL-7");
  await expect(page.getByLabel("Level 1")).toContainText("COIL-7");
  if (shots) await page.screenshot({ path: `${shots}/batch-genealogy.png`, fullPage: true });
  await page.getByLabel("Direction").selectOption("Forward");
  await pick(page.getByLabel("Item"), "STEEL");
  await page.getByLabel("Batch").fill("COIL-7");
  await page.getByRole("button", { name: "Trace", exact: true }).click();
  await expect(page.getByLabel("Level 1")).toContainText("PNL-1");
  await expect(page.getByLabel("Level 0")).toContainText(rel2.number);

  // Yield: 4 good + 1 scrap = 80 %; MO2 in WIP at 2 × 10.
  await page.goto(`/c/${companyId}/reports/production-yield?from=2026-05-01&to=2026-05-31`);
  await expect(page.getByTestId("total-yield")).toHaveText("80.00%");
  await expect(page.getByTestId("yield-rows")).toContainText("PANEL");
  await expect(page.getByTestId("wip-rows")).toContainText(rel2.number);
  await expect(page.getByTestId("wip-value")).toContainText("20.00");
  await expect(page.getByLabel("Work in progress")).toContainText("agrees with the open orders");
  if (shots) await page.screenshot({ path: `${shots}/production-yield.png`, fullPage: true });

  // Rejection rate: one decided in-process lot of 10 with 2 rejected.
  await call("PUT", `/quality/plans/${fg.id}`, { characteristics: [{ name: "Visual", kind: "PassFail" }] });
  const lot = await call("POST", "/quality/lots", { origin: "InProcess", itemId: fg.id, branchId, quantity: 10, sampleSize: 2, inspectionDate: "2026-05-12" });
  await call("PUT", `/quality/lots/${lot.id}/results`, { results: [{ characteristicId: lot.characteristics[0].id, passed: true }] });
  await call("POST", `/quality/lots/${lot.id}/decision`, { acceptedQuantity: 8, rejectedQuantity: 2, note: "2 dented" });
  await page.goto(`/c/${companyId}/reports/rejection-rate?from=2026-05-01&to=2026-05-31`);
  await expect(page.getByTestId("total-rejection")).toHaveText("20.00%");
  await page.getByLabel("Group by").selectOption("Item");
  await expect(page.getByTestId("rejection-rows").getByRole("row", { name: /PANEL/ })).toContainText("20.00%");

  // The planning chart is in quantities: no rupee sign on its axis or in the details of a month.
  await page.goto(`/c/${companyId}/production-planning`);
  await page.getByRole("textbox", { name: "Month" }).fill("2026-05");
  const chart = page.getByRole("region", { name: "Planned vs completed quantity by month" });
  await chart.getByRole("listitem", { name: "May 26: Planned 6, Completed 4" }).hover();
  await expect(chart.locator(".chart-tip")).toContainText("Planned6");
  await expect(chart).not.toContainText("₹");

  // The menu offers a page only to those who may open it, and a page asks only for what its reader may see.
  const roles = await call("GET", "/roles") as { id: string; name: string }[];
  const signIn = async (role: string) => {
    const user = `${role.toLowerCase()}-${code.toLowerCase()}@e2e.test`;
    await call("POST", "/users", { email: user, fullName: `${role} user`, initialPassword: "Department-Pass-1", roles: [{ roleId: roles.find((r) => r.name === role)!.id }] });
    const p = await (await browser.newContext()).newPage();
    await p.goto("/login");
    await p.getByLabel("Email").fill(user);
    await p.getByLabel("Password", { exact: true }).fill("Department-Pass-1");
    await p.getByRole("button", { name: "Sign in" }).click();
    await p.waitForURL((u) => !u.pathname.startsWith("/login"));
    return p;
  };
  const approver = await signIn("Approver"); // reports.view without quality.view
  await approver.goto(`/c/${companyId}/reports`);
  await expect(approver.locator("main").getByRole("link", { name: "Sales margin" })).toBeVisible();
  await expect(approver.getByRole("link", { name: "Rejection rate" })).toHaveCount(0);
  await approver.context().close();
  const viewer = await signIn("Viewer"); // both
  await viewer.goto(`/c/${companyId}/reports`);
  await expect(viewer.locator("main").getByRole("link", { name: "Rejection rate" })).toBeVisible();
  await viewer.context().close();
  const sales = await signIn("Sales"); // no suppliers.view
  const refused: string[] = [];
  sales.on("response", (r) => { if (r.status() === 403) refused.push(r.url()); });
  await sales.goto(`/c/${companyId}/job-work`);
  await expect(sales.getByText("No job work challans yet.")).toBeVisible();
  await sales.waitForLoadState("networkidle");
  expect(refused).toEqual([]);
  await sales.context().close();
});
