import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Phase 5 enterprise upgrade: workforce, project WBS, supply chain, PLM, transport and service contracts.
// Masters are set up through the API; everything this phase adds is driven through the UI.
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
  const call = async (method: "GET" | "POST" | "PUT", path: string, data?: unknown) => {
    const r = await request.fetch(`${base}${path}`, { method, data, headers: { authorization: `Bearer ${token}` } });
    expect(r.ok(), `${method} ${path}: ${r.status()} ${await r.text()}`).toBeTruthy();
    return r.json();
  };
  return call;
}


const todayIso = () => new Date().toISOString().slice(0, 10);

test("workforce: shift roster, WBS, timesheet booking, training", async ({ page }) => {
  const code = `WF${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Workforce");
  const call = await apiClient(page.request, companyId);
  const branch = (await call("GET", "/branches"))[0].id;
  const emp = await call("POST", "/employees", { branchId: branch, code: "E1", name: "Kavya S", employmentType: "Permanent", dateOfJoining: "2025-01-01" });
  const proj = await call("POST", "/projects", { code: "PLANT-1", name: "Plant extension", status: "Active", startDate: "2025-04-01" });
  const dlg = page.getByRole("dialog");

  // Shift and assignment.
  await page.goto(`/c/${companyId}/shifts`);
  await page.getByRole("button", { name: "New shift" }).click();
  await dlg.getByRole("textbox", { name: /^Code/ }).fill("N");
  await dlg.getByRole("textbox", { name: /^Name/ }).fill("Night");
  await dlg.getByLabel("Starts").fill("22:00");
  await dlg.getByLabel(/^Ends/).fill("06:00");
  await dlg.getByLabel("Break (minutes)").fill("30");
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Shift saved.")).toBeVisible();
  await expect(page.getByRole("row", { name: /Night/ }).locator(".badge", { hasText: "Overnight" })).toBeVisible();
  await page.getByRole("button", { name: "Assign shift" }).click();
  await dlg.getByRole("button", { name: "Assign" }).click();
  await expect(page.getByText("Shift assigned.")).toBeVisible();
  await expect(page.getByRole("row", { name: /Kavya S/ }).getByText("N", { exact: true })).toBeVisible();

  // WBS through the projects page.
  await page.goto(`/c/${companyId}/projects`);
  await page.getByRole("row", { name: /PLANT-1/ }).getByRole("link", { name: "WBS" }).click();
  await page.getByRole("button", { name: "Add element" }).click();
  await dlg.getByRole("textbox", { name: /^Code/ }).fill("1.0");
  await dlg.getByRole("textbox", { name: /^Name/ }).fill("Design");
  await dlg.getByLabel("Budget hours").fill("40");
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("WBS element saved.")).toBeVisible();

  // Timesheet: 6 h on the design WBS, submitted. The same person cannot approve it.
  await page.goto(`/c/${companyId}/timesheets`);
  await page.getByRole("button", { name: "Enter timesheet" }).click();
  await dlg.getByLabel("Project 1").selectOption(proj.id);
  await dlg.getByLabel("WBS 1").selectOption({ label: "1.0 · Design" });
  await dlg.getByLabel("Hours 1").fill("6");
  await dlg.getByRole("button", { name: "Save and submit" }).click();
  await expect(page.getByText("Timesheet submitted.")).toBeVisible();
  const row = page.getByRole("row", { name: /Kavya S/ });
  await expect(row.locator(".badge", { hasText: "Submitted" })).toBeVisible();
  await row.getByRole("button", { name: "Approve" }).click();
  await expect(page.getByText("Someone other than the person who submitted it must decide.")).toBeVisible();
  await page.goto(`/c/${companyId}/projects/${proj.id}/wbs`);
  await expect(page.locator(".stat", { hasText: "Hours awaiting approval" }).getByText("6")).toBeVisible();

  // Training with a 12-month validity, recorded 11 months and 20 days ago: expiring soon.
  await page.goto(`/c/${companyId}/training`);
  await page.getByRole("button", { name: "New course" }).click();
  await dlg.getByRole("textbox", { name: /^Code/ }).fill("FORK");
  await dlg.getByRole("textbox", { name: /^Name/ }).fill("Forklift operation");
  await dlg.getByLabel(/Valid for/).fill("12");
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Course saved.")).toBeVisible();
  await page.goto(`/c/${companyId}/employees/${emp.id}`);
  await page.getByRole("tab", { name: "Training" }).click();
  await page.getByRole("button", { name: "Record training" }).click();
  const d = new Date(`${todayIso()}T00:00:00Z`); d.setUTCMonth(d.getUTCMonth() - 12); d.setUTCDate(d.getUTCDate() + 20);
  await dlg.getByLabel("Completed on").fill(d.toISOString().slice(0, 10));
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Training recorded.", { exact: true })).toBeVisible();
  await page.goto(`/c/${companyId}/training`);
  await expect(page.getByRole("row", { name: /Kavya S/ }).locator(".badge", { hasText: "Expiring" })).toBeVisible();
});

test("supply chain: demand history, safety stock, reorder point applied", async ({ page }) => {
  test.skip(new Date().getUTCMonth() === 3, "last month falls in the previous financial year in April");
  const code = `SC${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Supply chain");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { name: company.name, stateCode: "33", requireJournalApproval: false, inventoryValuationMethod: "WeightedAverage", requireStockAdjustmentApproval: false });
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const branch = (await call("GET", "/branches"))[0].id;
  const accounts = await call("GET", "/accounts");
  const income = accounts.find((a: { code: string }) => a.code === "4100").id;
  const item = await call("POST", "/items", { code: "VALVE", name: "Ball valve", unitId: nos, type: "Stock", hsnCode: "8481", gstRate: 18, salesRate: 200 });
  const now = new Date();
  const lastMonth = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - 1, 1)).toISOString().slice(0, 10);
  const adj = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: lastMonth, reason: "opening", lines: [{ itemId: item.id, quantity: 100, unitCost: 100 }] });
  await call("POST", `/stock-adjustments/${adj.id}/submit`);
  const customer = await call("POST", "/customers", { code: "C1", name: "Acme Traders", stateCode: "33", creditDays: 30 });
  let so = await call("POST", "/sales-orders", { branchId: branch, customerId: customer.id, orderDate: lastMonth,
    lines: [{ itemId: item.id, accountId: income, quantity: 30, rate: 200, discountPercent: 0, gstRate: 18 }] });
  so = await call("POST", `/sales-orders/${so.id}/submit`);
  const dc = await call("POST", "/deliveries", { salesOrderId: so.id, deliveryDate: lastMonth, warehouseId: wh, lines: [{ salesOrderLineId: so.lines[0].id, quantity: 30 }] });
  await call("POST", `/deliveries/${dc.id}/dispatch`);

  await page.goto(`/c/${companyId}/supply-chain`);
  await page.getByLabel("History").selectOption("6");
  const row = page.getByRole("row", { name: /VALVE · Ball valve/ });
  await expect(row.getByText("Not planned")).toBeVisible();
  await expect(row.getByRole("cell", { name: "70", exact: true })).toBeVisible(); // on hand 100 − 30
  await row.getByRole("button", { name: "Planning" }).click();
  const dlg = page.getByRole("dialog");
  await dlg.getByLabel("Planned lead time (days)").fill("10");
  await dlg.getByLabel("Safety stock").selectOption("Fixed");
  await dlg.getByLabel(/Safety quantity/).fill("5");
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Planning saved.")).toBeVisible();
  await expect(row.getByText("Not planned")).toHaveCount(0);
  await row.getByRole("button", { name: "Apply reorder point" }).click();
  await expect(page.getByText("Reorder level of VALVE updated.")).toBeVisible();
  await expect(row.getByRole("button", { name: "Apply reorder point" })).toHaveCount(0);
});

test("PLM: change control, engineering change with diff, second-person approval", async ({ page }) => {
  const code = `PL${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E PLM");
  const call = await apiClient(page.request, companyId);
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const item = (c: string, n: string) => call("POST", "/items", { code: c, name: n, unitId: nos, type: "Stock", hsnCode: "8538", gstRate: 18 });
  const rm1 = await item("SHEET", "Steel sheet");
  const rm2 = await item("BOLT", "Bolt M8");
  const fg = await item("PANEL", "Control panel");
  const bom = await call("POST", "/manufacturing/boms", { code: "BOM-PANEL", name: "Panel", finishedItemId: fg.id, outputQuantity: 1, isActive: true,
    lines: [{ componentItemId: rm1.id, quantity: 2, scrapPercent: 0 }, { componentItemId: rm2.id, quantity: 8, scrapPercent: 0 }] });

  await page.goto(`/c/${companyId}/boms`);
  await expect(page.getByRole("row", { name: /BOM-PANEL/ })).toContainText("rev 1");
  await page.getByRole("row", { name: /BOM-PANEL/ }).getByRole("link", { name: "Versions" }).click();
  await expect(page.getByRole("heading", { name: "BOM-PANEL versions" })).toBeVisible();
  await expect(page.getByRole("heading", { name: /Revision 1/ })).toContainText("Current");
  await page.getByRole("button", { name: "Put under change control" }).click();
  await expect(page.getByText(/Change control is on/)).toBeVisible();
  await expect(page.getByText("Under change control")).toBeVisible();

  await page.getByRole("link", { name: "Raise change" }).click();
  const dlg = page.getByRole("dialog");
  await expect(dlg.getByLabel("Quantity 1")).toHaveValue("2");
  await dlg.getByLabel("Title").fill("Thicker sheet, more bolts");
  await dlg.getByLabel("Reason for the change").fill("Panel door flexes in transit");
  await dlg.getByLabel("Quantity 2").fill("12");
  await dlg.getByRole("button", { name: "Save draft" }).click();
  await expect(page.getByRole("heading", { name: /Engineering change ECO/ })).toBeVisible();
  await expect(page.getByRole("row", { name: /BOLT/ })).toContainText("Changed");
  await expect(page.getByRole("row", { name: /SHEET/ })).toContainText("Same");

  await page.getByRole("button", { name: "Submit for approval" }).click();
  await expect(page.getByText("Awaiting approval")).toBeVisible();
  await page.getByRole("button", { name: "Approve" }).click();
  await page.getByRole("dialog").getByRole("button", { name: "Approve" }).click();
  await expect(page.getByRole("dialog").getByText(/Someone other than the person who submitted it/)).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/p5-eco.png`, fullPage: true });
  await page.getByRole("dialog").getByRole("button", { name: "Back" }).click();

  await page.goto(`/c/${companyId}/engineering-changes`);
  await expect(page.getByRole("row", { name: /Thicker sheet/ })).toContainText("Awaiting approval");
  const versions = await call("GET", `/engineering-changes/boms/${bom.id}/versions`);
  expect(versions.revision).toBe(1);
});

test("transport: carrier, shipment of dispatched deliveries, proof of delivery", async ({ page }) => {
  const code = `TM${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Transport");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { name: company.name, stateCode: "33", requireJournalApproval: false, inventoryValuationMethod: "WeightedAverage", requireStockAdjustmentApproval: false });
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const branch = (await call("GET", "/branches"))[0].id;
  const income = (await call("GET", "/accounts")).find((a: { code: string }) => a.code === "4100").id;
  const item = await call("POST", "/items", { code: "PUMP", name: "Pump", unitId: nos, type: "Stock", hsnCode: "8413", gstRate: 18, salesRate: 500 });
  const today = new Date().toISOString().slice(0, 10);
  const adj = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: today, reason: "opening", lines: [{ itemId: item.id, quantity: 50, unitCost: 100 }] });
  await call("POST", `/stock-adjustments/${adj.id}/submit`);
  const customer = await call("POST", "/customers", { code: "C1", name: "Acme Traders", stateCode: "33", creditDays: 30 });
  let so = await call("POST", "/sales-orders", { branchId: branch, customerId: customer.id, orderDate: today,
    lines: [{ itemId: item.id, accountId: income, quantity: 10, rate: 500, discountPercent: 0, gstRate: 18 }] });
  so = await call("POST", `/sales-orders/${so.id}/submit`);
  const dc = await call("POST", "/deliveries", { salesOrderId: so.id, deliveryDate: today, warehouseId: wh, lines: [{ salesOrderLineId: so.lines[0].id, quantity: 10 }] });
  const dispatched = await call("POST", `/deliveries/${dc.id}/dispatch`);

  await page.goto(`/c/${companyId}`);
  await nav(page, "Carriers").click();
  await page.getByRole("button", { name: "New carrier" }).click();
  let dlg = page.getByRole("dialog");
  await dlg.getByLabel("Code").fill("VRL");
  await dlg.getByLabel("Name").fill("VRL Logistics");
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByRole("row", { name: /VRL Logistics/ })).toBeVisible();

  await nav(page, "Shipments & POD").click();
  await page.getByRole("button", { name: "Plan shipment" }).click();
  dlg = page.getByRole("dialog");
  await dlg.getByLabel("Vehicle number").fill("TN 01 AB 1234");
  await dlg.getByRole("textbox", { name: /^Freight/ }).fill("2500");
  await dlg.getByLabel(`Ship ${dispatched.number}`).check();
  await dlg.getByRole("button", { name: "Save shipment" }).click();
  await expect(page.getByRole("heading", { name: /Shipment SHP/ })).toBeVisible();
  await expect(page.getByText("TN01AB1234")).toBeVisible();
  await page.getByRole("button", { name: "Dispatch" }).click();
  await expect(page.getByText("Shipment dispatched.")).toBeVisible();
  await page.getByRole("button", { name: "Record proof of delivery" }).click();
  dlg = page.getByRole("dialog");
  await dlg.getByLabel("Received by").fill("Stores - Raman");
  await dlg.getByRole("button", { name: "Confirm delivery" }).click();
  await expect(page.getByText(/Delivered; every delivery on it is confirmed/)).toBeVisible();
  await expect(page.getByRole("row", { name: new RegExp(dispatched.number) })).toContainText("Delivered");
  if (shots) await page.screenshot({ path: `${shots}/p5-shipment.png`, fullPage: true });

  await nav(page, "Carrier performance").click();
  await expect(page.getByRole("row", { name: /VRL Logistics/ })).toContainText("2,500");
});

test("CRM: service contract drafted with covered serial; activation needs a second person", async ({ page }) => {
  const code = `SV${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Service");
  const call = await apiClient(page.request, companyId);
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  await call("POST", "/items", { code: "PUMP", name: "Pump", unitId: nos, type: "Stock", hsnCode: "8413", gstRate: 18 });
  await call("POST", "/customers", { code: "C1", name: "Acme Traders", stateCode: "33", creditDays: 30 });

  await page.goto(`/c/${companyId}`);
  await nav(page, "Service contracts").click();
  await page.getByRole("button", { name: "New contract" }).click();
  const dlg = page.getByRole("dialog");
  await dlg.getByLabel("Customer").selectOption({ label: "C1 · Acme Traders" });
  await dlg.getByRole("textbox", { name: /^Contract value/ }).fill("12000");
  await dlg.getByRole("button", { name: "+ Add item" }).click();
  await dlg.getByLabel("Covered item 1").selectOption({ label: "PUMP · Pump" });
  await dlg.getByLabel("Serial 1").fill("SN-1");
  await dlg.getByRole("button", { name: "Save draft" }).click();
  await expect(page.getByRole("heading", { name: /AMC \(labour\) AMC/ })).toBeVisible();
  await expect(page.getByText("serial SN-1")).toBeVisible();
  await page.getByRole("button", { name: "Activate" }).click();
  await expect(page.getByText(/Someone other than the person who drafted the contract/)).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/p5-service-contract.png`, fullPage: true });

  await nav(page, "Service & AMC").click();
  await page.getByRole("button", { name: "New ticket" }).click();
  await expect(page.getByRole("dialog").getByText("No active contract covers this")).toBeVisible();
});
