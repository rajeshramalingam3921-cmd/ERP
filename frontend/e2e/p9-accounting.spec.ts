import { expect, test, type Page } from "@playwright/test";

// Contra vouchers, supplier debit notes, customer refunds and supplier quotations through the UI.
// Requires the same stack and admin as accounting.spec.ts. Maker-checker for these documents is covered by the API tests.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const code = `ACC${Date.now().toString(36).toUpperCase()}`;

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });
const badge = (page: Page) => page.locator(".page-header .badge").first();

async function login(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
}

async function openCompany(page: Page) {
  await login(page);
  await page.getByRole("link", { name: new RegExp(code) }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
}

async function newSupplier(page: Page, supplierCode: string, name: string, gstin: string) {
  await nav(page, "Suppliers").click();
  await page.getByRole("button", { name: "New supplier" }).click();
  await page.getByRole("textbox", { name: "Code", exact: true }).fill(supplierCode);
  await page.getByLabel("Name", { exact: true }).fill(name);
  await page.getByRole("textbox", { name: /^GSTIN/ }).fill(gstin); // test value, format-valid only
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Supplier created.")).toBeVisible();
}

test.describe.serial("Phase 9 accounting documents", () => {
  test("set up a company with cash in hand", async ({ page }) => {
    await login(page);
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E Accounts ${code}`);
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByLabel("Require a second person").uncheck();
    await page.getByRole("button", { name: "Create company" }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

    await nav(page, "Company setup").click();
    await page.getByLabel("Require approval for purchase requisitions and orders").uncheck();
    await page.getByLabel("Require approval for supplier payments").uncheck();
    await page.getByRole("button", { name: "Save settings" }).click();
    await expect(page.getByText("Company settings saved.")).toBeVisible();

    await nav(page, "Journals").click();
    await page.getByRole("button", { name: "New journal" }).click();
    await page.getByLabel("Narration").fill("Cash capital");
    await page.getByLabel("Line 1 account").selectOption({ label: "1110 · Cash in Hand" });
    await page.getByLabel("Line 1 debit").fill("50000");
    await page.getByLabel("Line 2 account").selectOption({ label: "3100 · Share Capital / Owner's Capital" });
    await page.getByLabel("Line 2 credit").fill("50000");
    await page.getByRole("button", { name: "Save draft" }).click();
    await page.getByRole("button", { name: "Post", exact: true }).click();
    await expect(page.getByText("Journal posted to the ledger.")).toBeVisible();
  });

  test("contra voucher deposits cash into the bank and can be reversed", async ({ page }) => {
    await openCompany(page);
    await nav(page, "Contra vouchers").click();
    await page.getByRole("button", { name: "New contra voucher" }).click();
    await page.getByLabel("From ledger").selectOption({ label: "1110 · Cash in Hand" });
    await page.getByLabel("To ledger").selectOption({ label: "1110 · Cash in Hand" });
    await page.getByLabel("Amount").fill("20000");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.locator(".alert-error")).toContainText("two different ledgers");
    await page.getByLabel("To ledger").selectOption({ label: "1121 · Primary Bank Account" });
    await expect(page.getByText("Cash deposit.")).toBeVisible();
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: /^CV\/HO\// })).toBeVisible();
    await page.getByRole("button", { name: "Post", exact: true }).click();
    await expect(page.getByText("Posted.", { exact: true })).toBeVisible();
    await expect(badge(page)).toHaveText("Posted");
    await expect(page.getByRole("link", { name: "View journal" })).toBeVisible();

    await nav(page, "Trial balance").click();
    await expect(page.getByText("✓ Balanced")).toBeVisible();
    await expect(page.locator("tbody")).toContainText("30,000.00"); // cash left in hand

    await nav(page, "Contra vouchers").click();
    await page.getByRole("link", { name: /^CV\/HO\// }).click();
    await page.getByRole("button", { name: "Cancel voucher" }).click();
    await page.getByLabel("Reason").fill("Deposit entered twice");
    await page.getByRole("button", { name: "Cancel voucher" }).last().click();
    await expect(page.getByText("Voucher cancelled.")).toBeVisible();
    await expect(badge(page)).toHaveText("Cancelled");
  });

  test("supplier debit note reduces the bill and the payable", async ({ page }) => {
    await openCompany(page);
    await newSupplier(page, "ACME", "Acme Services", "33AACCA1234A1Z5");
    await nav(page, "Supplier invoices").click();
    await page.getByRole("button", { name: "Record invoice" }).click();
    await page.getByRole("combobox", { name: "Supplier", exact: true }).selectOption({ label: "ACME · Acme Services (state 33)" });
    await page.getByLabel("Supplier invoice number").fill("AS/77");
    await page.getByRole("button", { name: "+ Add direct line" }).click();
    await page.getByLabel("Direct line 1 account").selectOption({ label: "5800 · Office and Administrative Expenses" });
    await page.getByLabel("Direct line 1 description").fill("Maintenance");
    await page.getByLabel("Direct line 1 quantity").fill("10");
    await page.getByLabel("Direct line 1 rate").fill("100");
    await page.getByRole("button", { name: "Save & post" }).click();
    await expect(page.getByRole("heading", { name: /^PI\/HO\// })).toBeVisible();

    await page.getByRole("button", { name: "Debit note / return" }).click();
    await expect(page.getByRole("heading", { name: "New debit note / purchase return" })).toBeVisible();
    await page.getByLabel("Note quantity line 1").fill("11"); // a return of more than was billed is stopped
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.locator(".alert-error")).toContainText("cannot return more");
    await page.getByLabel("Reason", { exact: true }).selectOption({ label: "Price adjustment" });
    await page.getByLabel("Note quantity line 1").fill("10");
    await page.getByLabel("Note rate line 1").fill("10");
    await expect(page.locator("tfoot")).toContainText("118.00");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: "Draft debit note" })).toBeVisible();
    await page.getByRole("button", { name: "Post debit note" }).click();
    await expect(page.getByText(/Debit note SDN\/HO\/.* posted\./)).toBeVisible();
    await expect(badge(page)).toHaveText("Posted");

    await page.getByRole("link", { name: /^PI\/HO\// }).click();
    await expect(page.locator(".meta-list")).toContainText("Debit notes");
    await expect(page.locator(".meta-list")).toContainText("1,062.00"); // 1,180 − 118 outstanding

    await nav(page, "Supplier ledger").click();
    await page.getByRole("combobox", { name: "Supplier", exact: true }).selectOption({ label: "ACME · Acme Services (state 33)" });
    await expect(page.locator("tbody")).toContainText("SDN/HO/");
    await expect(page.locator("tfoot")).toContainText("1,062.00");
    await nav(page, "Payables aging").click();
    await expect(page.getByText("Supplier balances agree with the payables control account")).toBeVisible();
  });

  test("customer refund pays back an advance", async ({ page }) => {
    await openCompany(page);
    await nav(page, "Customers").click();
    await page.getByRole("button", { name: "New customer" }).click();
    await page.getByRole("textbox", { name: "Code", exact: true }).fill("GLOBEX");
    await page.getByLabel("Name", { exact: true }).fill("Globex Retail");
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Customer created.")).toBeVisible();

    await nav(page, "Receipts").click();
    await page.getByRole("button", { name: "Record receipt" }).click();
    await expect(page.getByRole("heading", { name: "Record customer receipt" })).toBeVisible();
    const customer = page.getByRole("combobox", { name: "Customer", exact: true });
    await expect(async () => {
      await customer.selectOption({ label: "GLOBEX · Globex Retail (state 33)" });
      await expect(page.getByRole("heading", { name: "Apply to open invoices" })).toBeVisible({ timeout: 1500 });
    }).toPass();
    await page.getByLabel("Amount received").fill("5000");
    await page.getByRole("button", { name: "Save & post" }).click();
    await expect(page.getByRole("heading", { name: /^RV\/HO\// })).toBeVisible();

    await nav(page, "Refunds").click();
    await page.getByRole("button", { name: "New refund" }).click();
    await expect(page.getByRole("heading", { name: "New customer refund" })).toBeVisible();
    // The page may re-render once while it loads its data; pick the customer until the choice sticks.
    await expect(async () => {
      await page.getByRole("combobox", { name: "Customer", exact: true }).selectOption({ label: "GLOBEX · Globex Retail (state 33)" });
      await expect(page.locator(".meta-list")).toContainText("5,000.00", { timeout: 1500 });
    }).toPass();
    await page.getByLabel("Refund of").selectOption({ index: 1 });
    await page.getByLabel("Amount").fill("6000");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.locator(".alert-error")).toContainText("left to refund");
    await page.getByLabel("Amount").fill("2000");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: /^RF\/HO\// })).toBeVisible();
    await page.getByRole("button", { name: "Post refund" }).click();
    await expect(page.getByText("Refund posted.")).toBeVisible();
    await expect(badge(page)).toHaveText("Posted");

    await page.getByRole("main").getByRole("link", { name: "Customer ledger" }).click();
    await expect(page.locator("tbody")).toContainText("Refund to Globex Retail");
    await expect(page.locator("tbody")).toContainText("-3,000.00"); // credit balance left after the refund
    await nav(page, "Receivables aging").click();
    await expect(page.locator("tbody")).toContainText("Globex Retail");
  });

  test("supplier quotations are compared and the cheapest becomes a purchase order", async ({ page }) => {
    await openCompany(page);
    await newSupplier(page, "BETA", "Beta Stationers", "33AABCB1234B1Z5");

    await nav(page, "Requisitions").click();
    await page.getByRole("button", { name: "New requisition" }).click();
    await page.getByLabel("Line 1 description").fill("Printer paper");
    await page.getByLabel("Line 1 quantity").fill("10");
    await page.getByLabel("Line 1 unit").fill("BOX");
    await page.getByLabel("Line 1 rate").fill("100");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: /^PR\/HO\// })).toBeVisible();
    await page.getByRole("button", { name: "Submit" }).click();
    await expect(page.getByText("Approved.")).toBeVisible();

    await page.getByRole("button", { name: "Supplier quotations" }).click();
    await expect(page.getByRole("heading", { name: /Quotation comparison/ })).toBeVisible();
    await expect(page.getByText("No quotations recorded for this requisition yet.")).toBeVisible();
    for (const [supplier, rate] of [["ACME · Acme Services (state 33)", "98"], ["BETA · Beta Stationers (state 33)", "92"]] as const) {
      await page.getByRole("button", { name: "Record quotation" }).click();
      await page.getByRole("combobox", { name: "Supplier", exact: true }).selectOption({ label: supplier });
      await page.getByLabel("Valid until").fill("2099-12-31");
      await page.getByLabel("Ledger line 1").selectOption({ label: "5800 · Office and Administrative Expenses" });
      await page.getByLabel("Quoted rate line 1").fill(rate);
      await page.getByRole("button", { name: "Save quotation" }).click();
      await expect(page.getByRole("heading", { name: /Quotation comparison/ })).toBeVisible();
    }
    // Beta is cheapest on the line and in total.
    await expect(page.locator("td[data-lowest='true']")).toContainText("92.00");
    await expect(page.locator("td[data-lowest-total='true']")).toContainText("1,085.60");
    await page.getByRole("button", { name: "Select", exact: true }).last().click();
    await page.getByRole("button", { name: "Create draft PO" }).click();
    await expect(page.getByRole("heading", { name: /^PO\/HO\// })).toBeVisible();
    await expect(page.locator(".page-header")).toContainText("Beta Stationers");
    await expect(page.locator(".page-header .badge").first()).toHaveText("Draft");

    await nav(page, "Supplier quotations").click();
    await expect(page.locator("tbody")).toContainText("Selected");
    await expect(page.locator("tbody")).toContainText("Not selected");
  });
});
