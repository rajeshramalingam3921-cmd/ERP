import { expect, test, type Locator, type Page } from "@playwright/test";

// Inventory through the UI: item master, opening stock, transfer, valuation, a stock sale with COGS, a physical count,
// the negative-stock guard and the valuation-method lock. Requires the same stack and admin as accounting.spec.ts.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const code = `INV${Date.now().toString(36).toUpperCase()}`;

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });
const badge = (page: Page) => page.locator(".page-header .badge").first();
const heading = (page: Page, name: string | RegExp) => expect(page.getByRole("heading", { name, exact: typeof name === "string" ? true : undefined })).toBeVisible();

/** Selects the first option whose text contains `text` (option labels carry names we do not control exactly). */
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

test.describe.serial("Phase 4 inventory", () => {
  test("items, stock movements, valuation and controls", async ({ page }) => {
    await login(page);
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E Inventory ${code}`);
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByLabel("Require a second person").uncheck();
    await page.getByRole("button", { name: "Create company" }).click();
    await heading(page, "Dashboard");

    // Single-user test company: post stock adjustments without a second approver. Valuation stays weighted average.
    await nav(page, "Company setup").click();
    await heading(page, "Company setup");
    await expect(page.getByLabel("Inventory valuation")).toHaveValue("WeightedAverage");
    await page.getByLabel("Require a second person to approve stock adjustments").uncheck();
    await page.getByRole("button", { name: "Save settings" }).click();
    await expect(page.getByText("Company settings saved.")).toBeVisible();

    // Masters: a second warehouse and a stock item.
    await nav(page, "Items & warehouses").click();
    await heading(page, "Items");
    await page.getByRole("tab", { name: "Warehouses" }).click();
    await expect(page.getByRole("cell", { name: "MAIN", exact: true })).toBeVisible();
    await page.getByRole("button", { name: "New warehouse" }).click();
    await page.getByRole("dialog").getByRole("textbox", { name: "Code", exact: true }).fill("WH2");
    await page.getByRole("dialog").getByLabel("Name", { exact: true }).fill("Showroom store");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Saved.")).toBeVisible();
    await expect(page.getByRole("cell", { name: "WH2", exact: true })).toBeVisible();

    await page.getByRole("tab", { name: "Items" }).click();
    await page.getByRole("button", { name: "New item" }).click();
    const dlg = page.getByRole("dialog");
    await dlg.getByLabel("SKU code").fill("CHAIR");
    await dlg.getByLabel("Barcode").fill("8901234567890");
    await dlg.getByLabel("Name", { exact: true }).fill("Office chair");
    await dlg.getByLabel("HSN/SAC").fill("9401");
    await dlg.getByLabel("Purchase rate").fill("500");
    await dlg.getByLabel("Sales rate").fill("1000");
    await dlg.getByLabel("Reorder level").fill("5");
    await dlg.getByLabel("Reorder quantity").fill("20");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Item created.")).toBeVisible();
    await expect(page.getByRole("cell", { name: /CHAIR/ })).toBeVisible();

    // Opening stock: 10 chairs at ₹500 into MAIN = ₹5,000 (Dr Inventory / Cr Opening balance).
    await nav(page, "Stock adjustments").click();
    await heading(page, "Stock adjustments");
    await page.getByRole("button", { name: "New adjustment" }).click();
    await heading(page, "New stock adjustment");
    await pick(page.getByLabel("Warehouse"), "MAIN");
    await page.getByLabel("Reason").fill("Opening stock on go-live");
    await pick(page.getByLabel("Line 1 item"), "CHAIR");
    await page.getByLabel("Line 1 quantity").fill("10");
    await expect(page.getByLabel("Line 1 unit cost")).toHaveValue("500");
    await expect(page.locator("tfoot")).toContainText("5,000.00");
    await page.getByRole("button", { name: "Save draft" }).click();
    await heading(page, /^SA\/HO\//);
    await page.getByRole("button", { name: "Post", exact: true }).click();
    await expect(badge(page)).toHaveText("Posted");
    await expect(page.getByRole("link", { name: "View journal" })).toBeVisible();
    await expect(page.getByRole("heading", { name: "Stock movements" })).toBeVisible();

    // Transfer 4 to the showroom: moves at cost (₹2,000), no journal.
    await nav(page, "Stock transfers").click();
    await heading(page, "Stock transfers");
    await page.getByRole("button", { name: "New transfer" }).click();
    await heading(page, "New stock transfer");
    await pick(page.getByLabel("From warehouse"), "MAIN");
    await pick(page.getByLabel("To warehouse"), "WH2");
    await pick(page.getByLabel("Line 1 item"), "CHAIR");
    await page.getByLabel("Line 1 quantity").fill("4");
    await page.getByRole("button", { name: "Save draft" }).click();
    await heading(page, /^ST\/HO\//);
    await page.getByRole("button", { name: "Post transfer" }).click();
    await expect(page.getByText("Transfer posted.")).toBeVisible();
    await expect(page.locator("tfoot")).toContainText("2,000.00");

    // Valuation agrees with the general ledger.
    await nav(page, "Stock valuation").click();
    await heading(page, "Stock summary & valuation");
    await expect(page.getByText(/agrees with the inventory ledgers/)).toBeVisible();
    await expect(page.locator("tfoot").first()).toContainText("5,000.00");

    // Sell 3 from MAIN: the order line picks up the item's price; dispatch issues stock and posts COGS ₹1,500.
    await nav(page, "Customers").click();
    await heading(page, "Customers");
    await page.getByRole("button", { name: "New customer" }).click();
    await page.getByRole("textbox", { name: "Code", exact: true }).fill("GLOBEX");
    await page.getByLabel("Name", { exact: true }).fill("Globex Retail");
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Customer created.")).toBeVisible();

    await nav(page, "Sales orders").click();
    await heading(page, "Sales orders");
    await page.getByRole("button", { name: "New sales order" }).click();
    await heading(page, "New sales order");
    await pick(page.getByRole("combobox", { name: "Customer", exact: true }), "GLOBEX");
    await pick(page.getByLabel("Line 1 item"), "CHAIR");
    await expect(page.getByLabel("Line 1 description")).toHaveValue("Office chair");
    await expect(page.getByLabel("Line 1 rate")).toHaveValue("1000");
    await page.getByLabel("Line 1 quantity").fill("3");
    await page.getByRole("button", { name: "Save draft" }).click();
    await heading(page, /^SO\/HO\//);
    await page.getByRole("button", { name: "Submit" }).click();
    await expect(page.getByText("Order approved.")).toBeVisible();

    await page.getByRole("button", { name: "Create delivery" }).click();
    await heading(page, "New delivery challan");
    await pick(page.getByLabel("Issue from warehouse"), "MAIN");
    await expect(page.getByLabel("Deliver line 1")).toHaveValue("3");
    await page.getByRole("button", { name: "Save draft challan" }).click();
    await heading(page, /^DC\/HO\//);
    await page.getByRole("button", { name: "Dispatch" }).click();
    await expect(badge(page)).toHaveText("Dispatched");
    await expect(page.getByRole("heading", { name: "Stock movements" })).toBeVisible();
    await expect(page.locator(".card", { has: page.getByRole("heading", { name: "Stock movements" }) })).toContainText("1,500.00");
    await expect(page.getByRole("link", { name: "View journal" })).toBeVisible();

    // Movement ledger: 10 in, 4 out + 4 in (transfer), 3 out = 7 on hand worth ₹3,500.
    await nav(page, "Movement ledger").click();
    await heading(page, "Inventory movement ledger");
    await pick(page.getByLabel("Item"), "CHAIR");
    await expect(page.locator("tfoot")).toContainText("3,500.00");
    await expect(page.getByRole("link", { name: /^DC\/HO\// })).toBeVisible();

    // Physical count at MAIN: book 3, counted 2 → one chair (₹500) written off to Inventory Adjustments.
    await nav(page, "Stock adjustments").click();
    await heading(page, "Stock adjustments");
    await page.getByRole("button", { name: "New adjustment" }).click();
    await heading(page, "New stock adjustment");
    await page.getByLabel("Adjustment type").selectOption("Count");
    await pick(page.getByLabel("Warehouse"), "MAIN");
    await page.getByLabel("Reason").fill("Quarterly count");
    await pick(page.getByLabel("Line 1 item"), "CHAIR");
    await page.getByLabel("Line 1 quantity").fill("2");
    await page.getByRole("button", { name: "Save draft" }).click();
    await heading(page, /^SA\/HO\//);
    await page.getByRole("button", { name: "Post", exact: true }).click();
    await expect(badge(page)).toHaveText("Posted");
    await expect(page.locator("tfoot")).toContainText("500.00");

    // Negative stock is refused: issuing 50 from MAIN (2 on hand) fails and the draft stays a draft.
    await nav(page, "Stock adjustments").click();
    await heading(page, "Stock adjustments");
    await page.getByRole("button", { name: "New adjustment" }).click();
    await heading(page, "New stock adjustment");
    await page.getByLabel("Adjustment type").selectOption("Issue");
    await pick(page.getByLabel("Warehouse"), "MAIN");
    await page.getByLabel("Reason").fill("Scrap");
    await pick(page.getByLabel("Line 1 item"), "CHAIR");
    await page.getByLabel("Line 1 quantity").fill("50");
    await page.getByRole("button", { name: "Save draft" }).click();
    await heading(page, /^SA\/HO\//);
    await page.getByRole("button", { name: "Post", exact: true }).click();
    await expect(page.locator(".alert-error")).toContainText("Not enough stock");
    await expect(badge(page)).toHaveText("Draft");

    // Availability: 6 on hand, split 2 at MAIN and 4 at WH2.
    await nav(page, "Availability").click();
    await heading(page, "Stock availability");
    const row = page.getByRole("row", { name: /CHAIR/ });
    await expect(row).toContainText("MAIN: 2");
    await expect(row).toContainText("WH2: 4");

    // Once stock has moved the valuation method is locked.
    await nav(page, "Company setup").click();
    await heading(page, "Company setup");
    await page.getByLabel("Inventory valuation").selectOption("Fifo");
    await page.getByRole("button", { name: "Save settings" }).click();
    await expect(page.locator(".alert-error")).toContainText("cannot change once stock has moved");
  });
});
