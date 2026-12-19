import { expect, test, type Locator, type Page } from "@playwright/test";

// Phase 9 inventory through the UI: an item bought in boxes and stocked in numbers, a serial-tracked item, landed cost on the
// receipt, a two-step transfer received at the other end, serial history, and a hard stock reservation on a sales order.
// Requires the same stack and admin as accounting.spec.ts. Maker-checker rules are covered by the API tests.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const code = `P9I${Date.now().toString(36).toUpperCase()}`;

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });
const badge = (page: Page) => page.locator(".page-header .badge").first();
const heading = (page: Page, name: string | RegExp) => expect(page.getByRole("heading", { name, exact: typeof name === "string" ? true : undefined })).toBeVisible();

async function pick(select: Locator, text: string) {
  const value = await select.locator("option", { hasText: text }).first().getAttribute("value");
  expect(value, `option containing "${text}"`).toBeTruthy();
  await select.selectOption(value!);
}

async function login(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
}

test.describe.serial("Phase 9 inventory", () => {
  test("units, serials, landed cost, two-step transfer and reservations", async ({ page }) => {
    await login(page);
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E Inventory P9 ${code}`);
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByLabel("Require a second person").uncheck();
    await page.getByRole("button", { name: "Create company" }).click();
    await heading(page, "Dashboard");

    // Single-user company: approvals off; hard reservations on.
    await nav(page, "Company setup").click();
    await page.getByLabel("Require approval for purchase requisitions and orders").uncheck();
    await page.getByLabel("Require a second person to approve stock adjustments").uncheck();
    await page.getByLabel("Hard stock reservations").check();
    await page.getByRole("button", { name: "Save settings" }).click();
    await expect(page.getByText("Company settings saved.")).toBeVisible();

    // Masters: a second warehouse, SCREW stocked in NOS and bought in BOX of 12, PHONE tracked by serial number.
    await nav(page, "Items & warehouses").click();
    await page.getByRole("tab", { name: "Warehouses" }).click();
    await page.getByRole("button", { name: "New warehouse" }).click();
    await page.getByRole("dialog").getByRole("textbox", { name: "Code", exact: true }).fill("WH2");
    await page.getByRole("dialog").getByLabel("Name", { exact: true }).fill("Branch store");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByRole("cell", { name: "WH2", exact: true })).toBeVisible();

    await page.getByRole("tab", { name: "Items" }).click();
    await page.getByRole("button", { name: "New item" }).click();
    let dlg = page.getByRole("dialog");
    await dlg.getByLabel("SKU code").fill("SCREW");
    await dlg.getByLabel("Name", { exact: true }).fill("Wood screw");
    await dlg.getByRole("button", { name: "Add alternate unit" }).click();
    await pick(dlg.getByLabel("Alternate unit 1", { exact: true }), "BOX");
    await dlg.getByLabel("Alternate unit 1 factor").fill("12");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Item created.")).toBeVisible();
    await expect(page.getByText("1 BOX = 12 NOS")).toBeVisible();

    await page.getByRole("button", { name: "New item" }).click();
    dlg = page.getByRole("dialog");
    await dlg.getByLabel("SKU code").fill("PHONE");
    await dlg.getByLabel("Name", { exact: true }).fill("Smartphone");
    await dlg.getByLabel("Track serial numbers").check();
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Item created.")).toBeVisible();

    await nav(page, "Suppliers").click();
    await page.getByRole("button", { name: "New supplier" }).click();
    await page.getByRole("textbox", { name: "Code", exact: true }).fill("ACME");
    await page.getByLabel("Name", { exact: true }).fill("Acme Hardware");
    await page.getByRole("textbox", { name: /^GSTIN/ }).fill("33AACCA1234A1Z5");
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Supplier created.")).toBeVisible();

    // Purchase order: 2 BOX of screws at ₹600 a box and 2 phones at ₹1,000.
    await nav(page, "Purchase orders").click();
    await page.getByRole("button", { name: "New purchase order" }).click();
    await page.getByRole("combobox", { name: "Supplier", exact: true }).selectOption({ label: "ACME · Acme Hardware (state 33)" });
    await expect(page.getByText("intra-state supply (CGST + SGST)")).toBeVisible();
    await pick(page.getByLabel("Line 1 item"), "SCREW");
    await page.getByLabel("Line 1 quantity").fill("2");
    await page.getByLabel("Line 1 unit").selectOption("BOX");
    await page.getByLabel("Line 1 rate").fill("600");
    await page.getByRole("button", { name: /Add line/ }).click();
    await pick(page.getByLabel("Line 2 item"), "PHONE");
    await page.getByLabel("Line 2 quantity").fill("2");
    await page.getByLabel("Line 2 rate").fill("1000");
    await page.getByRole("button", { name: "Save draft" }).click();
    await heading(page, /^PO\/HO\//);
    await page.getByRole("button", { name: "Submit" }).click();
    await expect(page.getByText("Approved.")).toBeVisible();

    // Receipt: 2 boxes = 24 NOS; the phones need one serial each.
    await page.getByRole("button", { name: "Receive goods" }).click();
    await page.getByLabel("Receive line 1").fill("2");
    await expect(page.getByText("= 24 NOS")).toBeVisible();
    await page.getByLabel("Receive line 2").fill("2");
    await page.getByLabel("Serials line 2").fill("PH-1");
    await page.getByRole("button", { name: "Save & post receipt" }).click();
    await expect(page.locator(".alert-error")).toContainText("one serial per unit");
    await page.getByLabel("Serials line 2").fill("PH-1\nPH-2");
    await page.getByRole("button", { name: "Save & post receipt" }).click();
    await heading(page, /^GRN\/HO\//);
    await expect(badge(page)).toHaveText("Posted");
    await expect(page.getByText("= 24 in stock units")).toBeVisible();
    await expect(page.getByText("Serials: PH-1, PH-2")).toBeVisible();
    const grn = (await page.getByRole("heading", { name: /^GRN\/HO\// }).textContent())!.trim();

    // Landed cost: ₹320 freight by value over the receipt (screws 1,200 : phones 2,000 → 120 : 200), all still in stock.
    await nav(page, "Landed cost").click();
    await page.getByRole("button", { name: "New voucher" }).click();
    await heading(page, "New landed cost voucher");
    await page.getByLabel("Charge 1 description").fill("Freight inward");
    await page.getByLabel("Charge 1 amount").fill("320");
    await page.getByLabel(`Include ${grn}`).check();
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: "Apportionment (preview)" })).toBeVisible();
    await page.getByRole("button", { name: "Post voucher" }).click();
    await expect(page.getByText("Voucher posted.")).toBeVisible();
    await expect(badge(page)).toHaveText("Posted");
    const alloc = page.locator("table").nth(1);
    await expect(alloc.getByRole("row", { name: /SCREW/ })).toContainText("120.00");
    await expect(alloc.getByRole("row", { name: /PHONE/ })).toContainText("200.00");
    await expect(alloc.locator("tfoot")).toContainText("320.00");

    // Two-step transfer of PH-1 to WH2: dispatch puts it in transit, the receipt brings it in.
    await nav(page, "Stock transfers").click();
    await page.getByRole("button", { name: "New transfer" }).click();
    await pick(page.getByLabel("From warehouse"), "MAIN");
    await pick(page.getByLabel("To warehouse"), "WH2");
    await page.getByLabel("Transfer mode").selectOption("TwoStep");
    await pick(page.getByLabel("Line 1 item"), "PHONE");
    await page.getByLabel("Line 1 quantity").fill("1");
    await page.getByRole("button", { name: "PH-1", exact: true }).click();
    await expect(page.getByLabel("Line 1 serials")).toHaveValue("PH-1");
    await page.getByRole("button", { name: "Save draft" }).click();
    await page.getByRole("button", { name: "Dispatch" }).click();
    await expect(page.getByText("Dispatched: the goods are now in transit.")).toBeVisible();
    await expect(badge(page)).toHaveText("In transit");
    const transferUrl = page.url();

    await nav(page, "Goods in transit").click();
    await heading(page, "Goods in transit");
    await expect(page.getByRole("row", { name: /PHONE/ })).toContainText("1,100.00"); // 1,000 + 100 landed cost
    await expect(page.getByText(/^Reconciled/)).toBeVisible();

    await page.goto(transferUrl);
    await page.getByRole("button", { name: "Receive goods" }).click();
    const rcv = page.getByRole("dialog");
    await rcv.getByLabel("Receive line 1").fill("1");
    await rcv.getByLabel("Serials received line 1").fill("PH-1");
    await rcv.getByRole("button", { name: "Record receipt" }).click();
    await expect(page.getByText("All goods received.")).toBeVisible();
    await expect(badge(page)).toHaveText("Received");

    // Serial history: PH-1 is now in WH2, received from the GRN and moved by the transfer.
    await nav(page, "Serial numbers").click();
    await page.getByLabel("Search serial").fill("PH-1");
    const row = page.getByRole("row", { name: /PH-1/ });
    await expect(row).toContainText("WH2");
    await expect(row).toContainText("In stock");
    await row.getByRole("button", { name: "History" }).click();
    await expect(page.getByRole("heading", { name: "History of PH-1" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "Goods receipt" })).toBeVisible();
    await expect(page.getByRole("cell", { name: "Stock transfer" }).first()).toBeVisible();

    // Hard reservation: an approved order for 1 BOX reserves 12 NOS of screws.
    await nav(page, "Customers").click();
    await page.getByRole("button", { name: "New customer" }).click();
    await page.getByRole("textbox", { name: "Code", exact: true }).fill("GLOBEX");
    await page.getByLabel("Name", { exact: true }).fill("Globex Retail");
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Customer created.")).toBeVisible();
    await nav(page, "Sales orders").click();
    await page.getByRole("button", { name: "New sales order" }).click();
    await heading(page, "New sales order");
    await page.getByRole("combobox", { name: "Customer", exact: true }).selectOption({ label: "GLOBEX · Globex Retail (state 33)" });
    await expect(page.getByText("intra-state supply (CGST + SGST)")).toBeVisible();
    await pick(page.getByLabel("Line 1 item"), "SCREW");
    await page.getByLabel("Line 1 quantity").fill("1");
    await page.getByLabel("Line 1 unit").selectOption("BOX");
    await page.getByLabel("Line 1 rate").fill("900");
    await page.getByRole("button", { name: "Save draft" }).click();
    await heading(page, /^SO\/HO\//);
    await page.getByRole("button", { name: "Submit" }).click();
    await expect(page.getByText("Order approved.")).toBeVisible();
    await expect(page.getByText("1 BOX = 12 stock units.")).toBeVisible();
    await expect(page.getByText("12 in stock units")).toBeVisible();

    await nav(page, "Availability").click();
    await expect(page.getByRole("row", { name: /SCREW/ })).toContainText("12");
  });
});
