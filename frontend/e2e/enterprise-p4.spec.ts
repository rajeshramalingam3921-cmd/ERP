import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Phase 4 enterprise upgrade: work centres, routings, shop-floor confirmations, variance and the shop-floor dashboard.
// Masters and the production order are set up through the API; everything this phase adds is driven through the UI.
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

test("shop floor: routing, confirmations with downtime, variance and OEE", async ({ page }) => {
  const code = `SF${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Shop floor");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { name: company.name, stateCode: "33", requireJournalApproval: false, inventoryValuationMethod: "WeightedAverage", requireStockAdjustmentApproval: false });
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  const wh = (await call("GET", "/warehouses")).find((w: { code: string }) => w.code === "MAIN").id;
  const rm = await call("POST", "/items", { code: "RM", name: "Sheet", unitId: nos, type: "Stock", hsnCode: "7208", gstRate: 18 });
  const fg = await call("POST", "/items", { code: "FG", name: "Box", unitId: nos, type: "Stock", hsnCode: "8538", gstRate: 18 });
  const adj = await call("POST", "/stock-adjustments", { warehouseId: wh, kind: "Opening", adjustmentDate: new Date().toISOString().slice(0, 10), reason: "opening",
    lines: [{ itemId: rm.id, quantity: 100, unitCost: 10 }] });
  await call("POST", `/stock-adjustments/${adj.id}/submit`);
  const bom = await call("POST", "/manufacturing/boms", { code: "BOM-FG", name: "Box BOM", finishedItemId: fg.id, outputQuantity: 1, isActive: true,
    lines: [{ componentItemId: rm.id, quantity: 2, scrapPercent: 0 }] });
  const today = new Date().toISOString().slice(0, 10);
  const mo = await call("POST", "/manufacturing/orders", { branchId: (await call("GET", "/branches"))[0].id, bomId: bom.id, sourceWarehouseId: wh, targetWarehouseId: wh,
    orderDate: today, plannedQuantity: 10 });
  await call("POST", `/manufacturing/orders/${mo.id}/release`);

  // Work centre.
  await page.reload();
  await nav(page, "Work centres").click();
  await expect(page.getByRole("heading", { name: "Work centres" })).toBeVisible();
  await page.getByRole("button", { name: "New work centre" }).click();
  const dlg = page.getByRole("dialog");
  await dlg.getByLabel("Code").fill("PRESS");
  await dlg.getByLabel("Name").fill("Power press");
  await dlg.getByLabel(/Cost per hour/).fill("600");
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByRole("cell", { name: "PRESS", exact: true })).toBeVisible();

  // Routing on the BOM: press 6 minutes per box.
  await nav(page, "Bills of materials").click();
  await page.getByRole("button", { name: "Routing" }).click();
  await page.getByRole("button", { name: "Add operation" }).click();
  await page.getByLabel("Operation 1 work centre").selectOption({ label: "PRESS · Power press" });
  await page.getByLabel("Operation 1 description").fill("Press and form");
  await page.getByLabel("Operation 1 run minutes").fill("6");
  await page.getByRole("button", { name: "Save routing" }).click();
  await expect(page.getByRole("dialog")).toBeHidden();

  // Confirm 10 good + 2 scrap in 80 minutes with 20 minutes of changeover.
  await page.goto(`/c/${companyId}/production-orders/${mo.id}`);
  await page.getByRole("button", { name: "Record confirmation" }).click();
  await page.getByLabel("Operation", { exact: true }).selectOption({ label: "10 · Press and form (PRESS)" });
  await page.getByLabel("Operator").fill("Meena");
  await page.getByLabel("Good quantity").fill("10");
  await page.getByLabel("Scrap quantity").fill("2");
  await page.getByLabel("Run minutes").fill("80");
  await page.getByLabel("Downtime minutes").fill("20");
  await page.getByLabel("Downtime reason").selectOption("Changeover");
  await page.getByRole("button", { name: "Save confirmation" }).click();
  await expect(page.getByText("Confirmation recorded.")).toBeVisible();
  await expect(page.getByRole("heading", { name: "Production variance" })).toBeVisible();
  await expect(page.getByText("16.67% scrap")).toBeVisible(); // 2 of 12
  if (shots) await page.screenshot({ path: `${shots}/production-confirmations.png`, fullPage: true });

  // Dashboard: availability 80/100, performance 72/80, quality 10/12.
  await nav(page, "Shop-floor dashboard").click();
  await expect(page.getByText(/No machines are connected/)).toBeVisible();
  const row = page.getByRole("row", { name: /PRESS · Power press/ });
  await expect(row).toContainText("80.0%");
  await expect(row).toContainText("90.0%");
  await expect(row).toContainText("83.3%");
  await expect(row).toContainText("60.0%");
  await expect(page.getByRole("cell", { name: "Changeover" })).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/shop-floor.png`, fullPage: true });
});

test("quality: inspection plan, in-process lot, decision with deviation, NCR with CAPA to closure, gauge", async ({ page }) => {
  const code = `QM${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Quality");
  const call = await apiClient(page.request, companyId);
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  await call("POST", "/items", { code: "SHAFT", name: "Drive shaft", unitId: nos, type: "Stock", hsnCode: "8483", gstRate: 18 });
  await page.reload();

  // Plan: length 99.5–100.5 mm and a visual check.
  await nav(page, "Inspection plans").click();
  await page.getByLabel("Item").selectOption({ label: "SHAFT · Drive shaft" });
  await page.getByRole("button", { name: "Add characteristic" }).click();
  await page.getByLabel("Characteristic 1 name").fill("Length");
  await page.getByLabel("Characteristic 1 lower limit").fill("99.5");
  await page.getByLabel("Characteristic 1 upper limit").fill("100.5");
  await page.getByLabel("Characteristic 1 unit").fill("mm");
  await page.getByRole("button", { name: "Add characteristic" }).click();
  await page.getByLabel("Characteristic 2 name").fill("Visual");
  await page.getByLabel("Characteristic 2 kind").selectOption("PassFail");
  await page.getByRole("button", { name: "Save plan" }).click();
  await expect(page.getByText("Inspection plan saved.")).toBeVisible();

  // Lot of 20, length out of tolerance.
  await nav(page, "Inspection lots").click();
  await page.getByRole("button", { name: "New inspection lot" }).click();
  const dlg = page.getByRole("dialog");
  await dlg.getByLabel("Origin").selectOption("Other");
  await dlg.getByLabel("Item").selectOption({ label: "SHAFT · Drive shaft" });
  await dlg.getByLabel("Lot quantity").fill("20");
  await dlg.getByLabel("Sample size").fill("5");
  await dlg.getByRole("button", { name: "Create lot" }).click();
  await expect(page.getByRole("heading", { name: /^Inspection lot QL\/HO\// })).toBeVisible();
  await page.getByLabel("Length measured").fill("100.8");
  await page.getByLabel("Visual result").selectOption("true");
  await page.getByRole("button", { name: "Save results" }).click();
  await expect(page.getByText("Results saved.")).toBeVisible();
  await expect(page.locator(".badge", { hasText: "Fail" })).toBeVisible();
  await page.getByLabel("Accepted quantity").fill("15");
  await page.getByLabel("Rejected quantity").fill("5");
  await page.getByRole("button", { name: "Record decision" }).click();
  await expect(page.getByText(/explain why any quantity is accepted/)).toBeVisible();
  await page.getByLabel(/^Note/).fill("15 re-measured within tolerance");
  await page.getByRole("button", { name: "Record decision" }).click();
  await expect(page.getByText("Partly accepted")).toBeVisible();

  // NCR → root cause, disposition, corrective action → close.
  await page.getByRole("button", { name: "Raise non-conformance" }).click();
  await expect(page.getByRole("heading", { name: /^NCR\/HO\/.*SHAFT: failed Length/ })).toBeVisible();
  await page.getByLabel("Disposition").selectOption("Rework");
  await page.getByLabel("Root cause").fill("Stop collar set 0.3 mm long");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(page.getByText("Saved.")).toBeVisible();
  await page.getByLabel("Action description").fill("Reset stop collar and add first-off check");
  await page.getByLabel("Action owner").fill("Line lead");
  await page.getByRole("button", { name: "Add action" }).click();
  await expect(page.getByText("Action added.")).toBeVisible();
  await page.getByRole("button", { name: "Mark done" }).click();
  await page.getByRole("dialog").getByRole("textbox").fill("Collar reset, first-off check added to routing card");
  await page.getByRole("dialog").getByRole("button", { name: "Mark done" }).click();
  await expect(page.getByText("Action completed.")).toBeVisible();
  await page.getByRole("button", { name: "Close non-conformance" }).click();
  await expect(page.getByText("Non-conformance closed.")).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/ncr.png`, fullPage: true });
  const ncr = (await page.getByRole("heading", { level: 1 }).innerText()).split(" ")[0];
  await page.locator(".page-header").getByRole("link", { name: /^QL\/HO\// }).click();
  await expect(page.getByText(`Non-conformance raised: ${ncr} (Closed)`)).toBeVisible();
  await page.getByRole("link", { name: ncr }).click();
  await expect(page.getByRole("heading", { level: 1 })).toContainText(ncr);

  // Gauge: due until calibrated.
  await nav(page, "Gauges & calibration").click();
  await page.getByRole("button", { name: "New gauge" }).click();
  await page.getByRole("dialog").getByLabel("Code").fill("VC-01");
  await page.getByRole("dialog").getByLabel("Name").fill("Vernier caliper");
  await page.getByRole("dialog").getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Out of calibration")).toBeVisible();
  await page.getByRole("button", { name: "Record calibration" }).click();
  await page.getByRole("dialog").getByLabel("Certificate number").fill("CAL-2026-11");
  await page.getByRole("dialog").getByRole("button", { name: "Record" }).click();
  await expect(page.getByText("In calibration")).toBeVisible();

  await nav(page, "Quality overview").click();
  await expect(page.getByText("Open non-conformances")).toBeVisible();
});

test("maintenance: equipment, preventive plan to work order, breakdown, MTTR", async ({ page }) => {
  const code = `PM${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Maintenance");
  const iso = (d: Date) => d.toISOString().slice(0, 10);
  const daysAgo = (n: number) => iso(new Date(Date.now() - n * 86400000));

  // Equipment.
  await page.goto(`/c/${companyId}/equipment`);
  await page.getByRole("button", { name: "New equipment" }).click();
  const dlg = page.getByRole("dialog");
  await dlg.getByRole("textbox", { name: /^Code/ }).fill("PRESS");
  await dlg.getByRole("textbox", { name: /^Name/ }).fill("Power press 100T");
  await dlg.getByLabel("Criticality").selectOption("High");
  await dlg.getByRole("textbox", { name: "Location" }).fill("Bay 2");
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Equipment saved.")).toBeVisible();
  const row = page.getByRole("row", { name: /PRESS/ });
  await expect(row.locator(".badge", { hasText: "Running" })).toBeVisible();

  // Preventive plan last done 40 days ago at a 30-day interval: due now.
  await page.goto(`/c/${companyId}/maintenance-plans`);
  await page.getByRole("button", { name: "New plan" }).click();
  await dlg.getByRole("textbox", { name: /^Name/ }).fill("Lubrication");
  await dlg.getByRole("textbox", { name: /Interval/ }).fill("30");
  await dlg.getByLabel("Last done").fill(daysAgo(40));
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Plan saved.")).toBeVisible();
  await expect(page.getByRole("row", { name: /Lubrication/ }).locator(".badge", { hasText: "Due" })).toBeVisible();
  await page.getByRole("button", { name: "Generate work orders" }).click();
  await expect(page.getByText("1 preventive work order(s) created.")).toBeVisible();
  await page.getByRole("button", { name: "Generate work orders" }).click();
  await expect(page.getByText("No plan is due without an open work order.")).toBeVisible();
  await page.getByRole("link", { name: "Open work order" }).click();
  await expect(page.getByRole("heading", { name: /Work order MWO\// })).toBeVisible();
  await page.getByRole("button", { name: "Start work" }).click();
  await expect(page.getByText("Work started.")).toBeVisible();
  await page.getByRole("button", { name: "Complete", exact: true }).click();
  await dlg.getByLabel("Labour (hours)").fill("1");
  await dlg.getByLabel(/Work done/).fill("Greased slides");
  await dlg.getByRole("button", { name: "Complete" }).click();
  await expect(page.getByText("Work order completed.")).toBeVisible();
  await expect(page.locator(".badge", { hasText: "Completed" })).toBeVisible();

  // Breakdown reported through the UI. The equipment arrives after the form has opened; what the form shows then is what it saves.
  await page.route("**/maintenance/equipment", async (route) => { await new Promise((done) => setTimeout(done, 700)); await route.continue(); });
  await page.goto(`/c/${companyId}/maintenance-orders`);
  await page.getByRole("button", { name: "Report breakdown / new work order" }).click();
  await expect(dlg.getByLabel("Equipment")).toContainText("Power press 100T");
  await dlg.getByLabel(/Problem/).fill("Ram stuck at bottom");
  await dlg.getByRole("textbox", { name: "Assigned to" }).fill("Ravi");
  await dlg.getByRole("button", { name: "Create" }).click();
  await expect(page.getByRole("heading", { name: /Work order MWO\// })).toBeVisible();
  await page.goto(`/c/${companyId}/equipment`);
  await expect(page.getByRole("row", { name: /PRESS/ }).locator(".badge", { hasText: "Breakdown open" })).toBeVisible();
  await page.goto(`/c/${companyId}/maintenance-orders`);
  await page.getByRole("row", { name: /Ram stuck/ }).getByRole("link").click();
  await page.getByRole("button", { name: "Complete", exact: true }).click();
  await dlg.getByLabel(/Work done/).fill("Replaced relief valve");
  await dlg.getByRole("button", { name: "Complete" }).click();
  await expect(dlg.getByText("Record how long the equipment was down.")).toBeVisible();
  await dlg.getByLabel(/Downtime/).fill("90");
  await dlg.getByLabel("Parts cost").fill("1850");
  await dlg.getByRole("button", { name: "Complete" }).click();
  await expect(page.getByText("Work order completed.")).toBeVisible();

  // Overview: one breakdown of 1.5 h; preventive share 50%.
  await page.goto(`/c/${companyId}/maintenance`);
  const eq = page.getByRole("row", { name: /PRESS · Power press/ });
  await expect(eq.getByRole("cell", { name: "1.5 h" }).first()).toBeVisible();
  await expect(page.getByText("50.0%")).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/maintenance-overview.png`, fullPage: true });
});
