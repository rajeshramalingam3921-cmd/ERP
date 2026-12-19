import { expect, test, type Page } from "@playwright/test";

// Procure-to-pay through the UI. Requires the same stack and admin as accounting.spec.ts.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
// Distinct from the accounting spec's code so company-name links never match both.
const code = `PUR${Date.now().toString(36).toUpperCase()}`;

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

async function login(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
}

test.describe.serial("Phase 2 procure-to-pay", () => {
  test("order, receive, invoice and pay a supplier", async ({ page }) => {
    await login(page);
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E Purchasing ${code}`);
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByLabel("Require a second person").uncheck();
    await page.getByRole("button", { name: "Create company" }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

    // Single-user setup: purchase and payment approvals off; maker-checker is covered by API tests.
    await nav(page, "Company setup").click();
    await page.getByLabel("Require approval for purchase requisitions and orders").uncheck();
    await page.getByLabel("Require approval for supplier payments").uncheck();
    await page.getByRole("button", { name: "Save settings" }).click();
    await expect(page.getByText("Company settings saved.")).toBeVisible();

    await nav(page, "Suppliers").click();
    await page.getByRole("button", { name: "New supplier" }).click();
    await page.getByRole("textbox", { name: "Code", exact: true }).fill("ACME");
    await page.getByLabel("Name", { exact: true }).fill("Acme Paper Mills");
    // Input GST is claimed only from registered suppliers, so the supplier needs a GSTIN (test value, format-valid only).
    await page.getByRole("textbox", { name: /^GSTIN/ }).fill("33AACCA1234A1Z5");
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Supplier created.")).toBeVisible();

    // Purchase order: 10 boxes at ₹100 + 18% GST (intra-state).
    await nav(page, "Purchase orders").click();
    await page.getByRole("button", { name: "New purchase order" }).click();
    await page.getByRole("combobox", { name: "Supplier", exact: true }).selectOption({ label: "ACME · Acme Paper Mills (state 33)" });
    await expect(page.getByText("intra-state supply (CGST + SGST)")).toBeVisible();
    await page.getByLabel("Line 1 description").fill("Printer paper A4");
    await page.getByLabel("Line 1 account").selectOption({ label: "5200 · Purchases" });
    await page.getByLabel("Line 1 quantity").fill("10");
    await page.getByLabel("Line 1 unit").fill("BOX");
    await page.getByLabel("Line 1 rate").fill("100");
    await expect(page.locator("tfoot")).toContainText("1,180.00");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: /^PO\/HO\// })).toBeVisible();
    await page.getByRole("button", { name: "Submit" }).click();
    await expect(page.getByText("Approved.")).toBeVisible();

    // Partial receipt: 6 of 10; over-receipt is stopped in the form.
    await page.getByRole("button", { name: "Receive goods" }).click();
    await page.getByLabel("Receive line 1").fill("11");
    await page.getByRole("button", { name: "Save & post receipt" }).click();
    await expect(page.locator(".alert-error")).toContainText("only 10");
    await page.getByLabel("Receive line 1").fill("6");
    await page.getByLabel("Supplier delivery note / challan").fill("DC-881");
    await page.getByRole("button", { name: "Save & post receipt" }).click();
    await expect(page.getByRole("heading", { name: /^GRN\/HO\// })).toBeVisible();
    await expect(page.locator(".page-header .badge")).toHaveText("Posted");

    // Invoice the received 6 boxes at PO rate: three-way matched and posted.
    await nav(page, "Supplier invoices").click();
    await page.getByRole("button", { name: "Record invoice" }).click();
    await page.getByRole("combobox", { name: "Supplier", exact: true }).selectOption({ label: "ACME · Acme Paper Mills (state 33)" });
    await page.getByLabel("Supplier invoice number").fill("AP/2026/0042");
    await page.getByRole("checkbox", { name: /Invoice GRN\/HO\/.* line 1/ }).check();
    await expect(page.getByText("708.00")).toBeVisible();
    await page.getByRole("button", { name: "Save & post" }).click();
    await expect(page.getByRole("heading", { name: /^PI\/HO\// })).toBeVisible();
    await expect(page.locator(".page-header")).toContainText("Matched");
    await expect(page.locator(".page-header .badge").first()).toHaveText("Posted");
    if (shots) await page.screenshot({ path: `${shots}/supplier-invoice.png`, fullPage: true });

    // The same bill typed differently is detected as a duplicate.
    await nav(page, "Supplier invoices").click();
    await page.getByRole("button", { name: "Record invoice" }).click();
    await page.getByRole("combobox", { name: "Supplier", exact: true }).selectOption({ label: "ACME · Acme Paper Mills (state 33)" });
    await page.getByLabel("Supplier invoice number").fill("ap-2026-42");
    await page.getByRole("button", { name: "+ Add direct line" }).click();
    await page.getByLabel("Direct line 1 account").selectOption({ label: "5800 · Office and Administrative Expenses" });
    await page.getByLabel("Direct line 1 description").fill("Freight");
    await page.getByLabel("Direct line 1 rate").fill("50");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.locator(".alert-error")).toContainText("already recorded");

    // Pay the invoice in full from the bank.
    await nav(page, "Supplier invoices").click();
    await page.getByRole("link", { name: /PI\/HO\// }).click();
    await page.getByRole("button", { name: "Pay" }).click();
    await page.getByLabel("Reference").fill("UTR0001");
    await expect(page.locator("tfoot")).toContainText("708.00");
    await page.getByRole("button", { name: "Save & post" }).click();
    await expect(page.getByRole("heading", { name: /^PV\/HO\// })).toBeVisible();
    await expect(page.locator(".page-header .badge")).toHaveText("Posted");
  });

  test("purchasing reports reconcile to the ledger", async ({ page }) => {
    await login(page);
    await page.getByRole("link", { name: new RegExp(code) }).click();

    await nav(page, "Received not invoiced").click();
    await expect(page.getByText("agree with the GRNI clearing ledger")).toBeVisible();
    await expect(page.getByText("Everything received has been invoiced.")).toBeVisible(); // 6 received, 6 invoiced

    await nav(page, "Payables aging").click();
    await expect(page.getByText("Supplier balances agree with the payables control account")).toBeVisible();

    await nav(page, "Supplier ledger").click();
    await page.getByRole("combobox", { name: "Supplier", exact: true }).selectOption({ label: "ACME · Acme Paper Mills (state 33)" });
    await expect(page.locator("tfoot")).toContainText("708.00");

    await nav(page, "PO variance").click();
    await expect(page.locator("tbody")).toContainText("Printer paper A4");
    if (shots) await page.screenshot({ path: `${shots}/po-variance.png`, fullPage: true });

    await nav(page, "Trial balance").click();
    await expect(page.getByText("✓ Balanced")).toBeVisible();
  });
});
