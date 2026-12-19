import { expect, test, type Page } from "@playwright/test";

// Phase 3 enterprise upgrade: purchase contracts released by purchase orders at the agreed rate.
// Single-user company (approvals off); maker-checker on contracts is covered by the API tests.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `PC${Date.now().toString(36).toUpperCase()}`;
const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

async function newCompany(page: Page, companyCode: string, name: string) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(companyCode);
  await page.getByLabel("Display name").fill(`${name} ${companyCode}`);
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByLabel("Require a second person").uncheck();
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
}

test("purchase contract: agree, activate, release by PO at the contract rate", async ({ page }) => {
  await newCompany(page, code, "E2E Contracts");

  await nav(page, "Company setup").click();
  await page.getByLabel("Require approval for purchase requisitions and orders").uncheck();
  await page.getByRole("button", { name: "Save settings" }).click();
  await expect(page.getByText("Company settings saved.")).toBeVisible();

  await nav(page, "Suppliers").click();
  await page.getByRole("button", { name: "New supplier" }).click();
  await page.getByRole("textbox", { name: "Code", exact: true }).fill("STEEL");
  await page.getByLabel("Name", { exact: true }).fill("Steel Traders");
  await page.getByRole("textbox", { name: /^GSTIN/ }).fill("33AACCA1234A1Z5");
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Supplier created.")).toBeVisible();
  const supplier = "STEEL · Steel Traders (state 33)";

  // Contract: 100 KG at ₹50 for a year.
  await nav(page, "Purchase contracts").click();
  await expect(page.getByText("No purchase contracts found.")).toBeVisible();
  await page.getByRole("link", { name: "New contract" }).click();
  await expect(page.getByRole("heading", { name: "New purchase contract" })).toBeVisible();
  await page.getByRole("combobox", { name: "Supplier", exact: true }).selectOption({ label: supplier });
  await page.getByLabel("Line 1 description").fill("MS sheet 2mm");
  await page.getByLabel("Line 1 account").selectOption({ label: "5200 · Purchases" });
  await page.getByLabel("Line 1 quantity").fill("100");
  await page.getByLabel("Line 1 unit").fill("KG");
  await page.getByLabel("Line 1 rate").fill("50");
  await expect(page.locator("tfoot")).toContainText("5,000.00");
  await page.getByRole("button", { name: "Save draft" }).click();
  await expect(page.getByRole("heading", { name: /^PC\/HO\// })).toBeVisible();
  await page.getByRole("button", { name: "Submit" }).click();
  await expect(page.getByText("Active", { exact: true })).toBeVisible();

  // Release 40 KG: rate and GST come from the contract and cannot be edited.
  await page.getByRole("link", { name: "Create PO from contract" }).click();
  await expect(page.getByText(/Releasing against contract PC\//)).toBeVisible();
  await expect(page.getByLabel("Line 1 rate")).toHaveValue("50");
  await expect(page.getByLabel("Line 1 rate")).not.toBeEditable();
  await expect(page.getByLabel("Line 1 GST rate")).toBeDisabled();
  await expect(page.getByLabel("Line 1 quantity")).toHaveValue("100");
  await page.getByLabel("Line 1 quantity").fill("40");
  await page.getByRole("button", { name: "Save draft" }).click();
  await expect(page.getByRole("heading", { name: /^PO\/HO\// })).toBeVisible();
  await page.getByRole("button", { name: "Submit" }).click();
  await expect(page.getByText("Approved.")).toBeVisible();

  // The contract shows what was released and what remains.
  await nav(page, "Purchase contracts").click();
  await page.getByRole("link", { name: /^PC\/HO\// }).click();
  const lines = page.locator("table").first();
  await expect(lines.getByRole("row", { name: /MS sheet 2mm/ })).toContainText("40");
  await expect(lines.getByRole("row", { name: /MS sheet 2mm/ })).toContainText("60");
  await expect(page.getByRole("link", { name: /^PO\/HO\// })).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/purchase-contract.png`, fullPage: true });
});

test("controlling: profit centre P&L and an internal order collecting a journal", async ({ page }) => {
  await newCompany(page, `CO${Date.now().toString(36).toUpperCase()}`, "E2E Controlling");

  await nav(page, "Profit centres").click();
  await page.getByRole("button", { name: "New profit centre" }).click();
  await page.getByLabel("Code").fill("SOUTH");
  await page.getByLabel("Name").fill("Southern region");
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByRole("cell", { name: "Southern region" })).toBeVisible();

  // A cost centre reporting to the profit centre.
  await nav(page, "Company setup").click();
  await page.getByRole("tab", { name: "Cost centres" }).click();
  await page.getByRole("button", { name: "Add" }).click();
  await page.getByLabel("Code").fill("CHN");
  await page.getByLabel("Name").fill("Chennai depot");
  await page.getByLabel("Reports to profit centre").selectOption({ label: "SOUTH · Southern region" });
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByRole("row", { name: /CHN/ })).toContainText("SOUTH");

  // An internal order with a budget; postings need it released.
  await nav(page, "Internal orders").click();
  await page.getByRole("button", { name: "New internal order" }).click();
  await page.getByLabel("Order code").fill("EXPO26");
  await page.getByLabel("Order name").fill("Trade expo stall");
  await page.getByLabel("Order type").selectOption("Marketing");
  await page.getByLabel("Budget").fill("10000");
  await page.getByRole("button", { name: "Create order" }).click();
  await expect(page.getByRole("heading", { name: "EXPO26 · Trade expo stall" })).toBeVisible();
  await page.getByRole("button", { name: "Release" }).click();
  await expect(page.getByText(/Released — journals can now post/)).toBeVisible();

  await nav(page, "Journals").click();
  await page.getByRole("button", { name: "New journal" }).click();
  await page.getByLabel("Narration").fill("Expo stall rent");
  await page.getByLabel("Line 1 account").selectOption({ label: "5400 · Rent" });
  await page.getByLabel("Line 1 cost centre").selectOption({ label: "CHN" });
  await page.getByLabel("Line 1 internal order").selectOption({ label: "EXPO26" });
  await page.getByLabel("Line 1 debit").fill("7500");
  await page.getByLabel("Line 2 account").selectOption({ label: "1121 · Primary Bank Account" });
  await page.getByRole("button", { name: "Balance the entry" }).click();
  await page.getByRole("button", { name: "Save draft" }).click();
  await page.getByRole("button", { name: "Post", exact: true }).click();
  await expect(page.getByText("Journal posted to the ledger.")).toBeVisible();

  await nav(page, "Internal orders").click();
  const row = page.getByRole("row", { name: /EXPO26/ });
  await expect(row).toContainText("7,500.00");
  await expect(row).toContainText("2,500.00");
  await expect(row).toContainText("75.0%");

  await nav(page, "Profit centre P&L").click();
  await page.getByLabel("From").fill("2020-01-01");
  await expect(page.getByRole("row", { name: /SOUTH/ })).toContainText("7,500.00");
  await expect(page.getByRole("row", { name: /SOUTH/ })).toContainText("CHN");
  if (shots) await page.screenshot({ path: `${shots}/profit-centre-pnl.png`, fullPage: true });
});

test("sales contract: agree, activate, release by sales order at the contract price", async ({ page }) => {
  await newCompany(page, `SC${Date.now().toString(36).toUpperCase()}`, "E2E Sales contracts");
  await nav(page, "Customers").click();
  await page.getByRole("button", { name: "New customer" }).click();
  await page.getByRole("textbox", { name: "Code", exact: true }).fill("ACMEW");
  await page.getByLabel("Name", { exact: true }).fill("Acme Wires");
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Customer created.")).toBeVisible();

  // 200 kg at ₹120 less 5%: 22,800 taxable.
  await nav(page, "Sales contracts").click();
  await expect(page.getByText("No sales contracts found.")).toBeVisible();
  await page.getByRole("link", { name: "New contract" }).click();
  await expect(page.getByRole("heading", { name: "New sales contract" })).toBeVisible();
  await page.getByRole("combobox", { name: "Customer", exact: true }).selectOption({ label: "ACMEW · Acme Wires (state 33)" });
  await page.getByLabel("Customer reference").fill("BPA-7");
  await page.getByLabel("Line 1 description").fill("Copper wire");
  await page.getByLabel("Line 1 HSN").fill("7408");
  await page.getByLabel("Line 1 account").selectOption({ label: "4100 · Sales Revenue" });
  await page.getByLabel("Line 1 quantity").fill("200");
  await page.getByLabel("Line 1 unit").fill("KG");
  await page.getByLabel("Line 1 rate").fill("120");
  await page.getByLabel("Line 1 discount").fill("5");
  await expect(page.locator("tfoot")).toContainText("22,800.00");
  await page.getByRole("button", { name: "Save draft" }).click();
  await expect(page.getByRole("heading", { name: /^SC\/HO\// })).toBeVisible();
  await page.getByRole("button", { name: "Submit" }).click();
  await expect(page.getByText("Active", { exact: true })).toBeVisible();

  await page.getByRole("link", { name: "Create order from contract" }).click();
  await expect(page.getByText(/Releasing against contract SC\//)).toBeVisible();
  await expect(page.getByLabel("Line 1 rate")).not.toBeEditable();
  await expect(page.getByLabel("Line 1 discount")).not.toBeEditable();
  await expect(page.getByLabel("Line 1 quantity")).toHaveValue("200");
  await page.getByLabel("Line 1 quantity").fill("50");
  await page.getByRole("button", { name: "Save draft" }).click();
  await expect(page.getByRole("heading", { name: /^SO\/HO\// })).toBeVisible();
  await page.getByRole("button", { name: "Submit" }).click();
  await expect(page.getByText("Order approved.")).toBeVisible();

  await nav(page, "Sales contracts").click();
  await page.getByRole("link", { name: /^SC\/HO\// }).click();
  const row = page.locator("table").first().getByRole("row", { name: /Copper wire/ });
  await expect(row).toContainText("50");
  await expect(row).toContainText("150");
  await expect(page.getByRole("link", { name: /^SO\/HO\// })).toBeVisible();
});

test("cycle counting: due list, blind count sheet, posted variance", async ({ page }) => {
  const cc = `CC${Date.now().toString(36).toUpperCase()}`;
  await newCompany(page, cc, "E2E Cycle count");
  await nav(page, "Company setup").click();
  await page.getByLabel("Require a second person to approve stock adjustments").uncheck();
  await page.getByRole("button", { name: "Save settings" }).click();
  await expect(page.getByText("Company settings saved.")).toBeVisible();

  await nav(page, "Items & warehouses").click();
  await page.getByRole("button", { name: "New item" }).click();
  const dlg = page.getByRole("dialog");
  await dlg.getByLabel("SKU code").fill("BOLT");
  await dlg.getByLabel("Name", { exact: true }).fill("Hex bolt");
  await dlg.getByLabel("HSN/SAC").fill("7318");
  await dlg.getByLabel("Purchase rate").fill("10");
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Item created.")).toBeVisible();

  // Opening stock 50 bolts at ₹10.
  await nav(page, "Stock adjustments").click();
  await page.getByRole("button", { name: "New adjustment" }).click();
  await expect(page.getByRole("heading", { name: "New stock adjustment" })).toBeVisible();
  const opt = async (label: string, text: string) => {
    const sel = page.getByLabel(label);
    const value = await sel.locator("option", { hasText: text }).first().getAttribute("value");
    await sel.selectOption(value!);
  };
  await opt("Warehouse", "MAIN");
  await page.getByLabel("Reason").fill("Opening stock");
  await opt("Line 1 item", "BOLT");
  await page.getByLabel("Line 1 quantity").fill("50");
  await page.getByRole("button", { name: "Save draft" }).click();
  await expect(page.getByRole("heading", { name: /^SA\/HO\// })).toBeVisible();
  await page.getByRole("button", { name: "Post", exact: true }).click();
  await expect(page.locator(".badge").filter({ hasText: "Posted" }).first()).toBeVisible();

  // Never counted → due today, class C (nothing issued yet).
  await nav(page, "Cycle counting").click();
  await expect(page.getByRole("heading", { name: "Cycle counting" })).toBeVisible();
  const row = page.getByRole("row", { name: /BOLT/ });
  await expect(row).toContainText("Never");
  await expect(row).toContainText("50 NOS");
  await page.getByRole("button", { name: "Create count sheet for all due items" }).click();
  await expect(page.getByRole("heading", { name: /^Count sheet CC\/HO\// })).toBeVisible();
  await expect(page.getByRole("cell", { name: "hidden" })).toBeVisible(); // blind count
  await page.getByLabel("Counted BOLT").fill("47");
  await page.getByLabel("Note BOLT").fill("3 rusted, scrapped");
  await page.getByRole("button", { name: "Submit count" }).click();
  await expect(page.getByText(/Posted as stock adjustment SA\/HO\//)).toBeVisible();
  await expect(page.getByRole("cell", { name: "-3" })).toBeVisible();
  await expect(page.getByText("value change -30.00")).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/cycle-count.png`, fullPage: true });

  await nav(page, "Cycle counting").click();
  await expect(page.getByText("Nothing is due for counting on this date.")).toBeVisible();
  await page.getByLabel("Show").selectOption("all");
  await expect(page.getByRole("row", { name: /BOLT/ })).toContainText("47 NOS");
});
