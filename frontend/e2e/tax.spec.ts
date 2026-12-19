import { expect, test, type Page } from "@playwright/test";

// Phase 5 tax flows through the UI. Requires the same stack and admin as accounting.spec.ts.
// The rates, sections and GSTINs here are test data entered by the test, not statutory values.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `TAX${Date.now().toString(36).toUpperCase()}`;

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });
const badge = (page: Page) => page.locator(".page-header .badge").first();
const thisMonth = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}`; };

async function login(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
}

test.describe.serial("Phase 5 tax", () => {
  test("configure tax, deduct and deposit TDS, reconcile the registers", async ({ page }) => {
    await login(page);
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E Tax ${code}`);
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByLabel("Require a second person").uncheck();
    await page.getByRole("button", { name: "Create company" }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

    await nav(page, "Company setup").click();
    await page.getByLabel("Require approval for supplier payments").uncheck();
    await page.getByRole("button", { name: "Save settings" }).click();
    await expect(page.getByText("Company settings saved.")).toBeVisible();

    // Tax setup: GST settings, a rate slab and a TDS section — all entered by the company.
    await nav(page, "Tax setup").click();
    await expect(page.getByRole("heading", { name: "Tax setup" })).toBeVisible();
    await page.getByLabel("Minimum HSN digits").selectOption("4");
    await page.getByLabel("B2CL threshold").fill("100000");
    await page.getByRole("button", { name: "Save tax settings" }).click();
    await expect(page.getByText("Tax settings saved.")).toBeVisible();

    await page.getByRole("tab", { name: "GST rate slabs" }).click();
    await expect(page.getByText("No rate slabs yet.")).toBeVisible();
    await page.getByRole("button", { name: "Add rate" }).click();
    await page.getByRole("textbox", { name: "Rate (%)" }).fill("18");
    await page.getByRole("textbox", { name: "Description" }).fill("Standard");
    await page.getByRole("button", { name: "Save", exact: true }).click();
    await expect(page.getByRole("cell", { name: "18%" })).toBeVisible();
    await expect(page.getByText("Current", { exact: true })).toBeVisible();

    await page.getByRole("tab", { name: "TDS sections" }).click();
    await page.getByRole("button", { name: "Add section" }).click();
    await page.getByRole("textbox", { name: "Section code" }).fill("TC1");
    await page.getByRole("textbox", { name: "Name", exact: true }).fill("Test contracts");
    await page.getByLabel("Period 1 individual rate").fill("1");
    await page.getByLabel("Period 1 other rate").fill("2");
    await page.getByLabel("Period 1 no-PAN rate").fill("20");
    await page.getByRole("button", { name: "Save", exact: true }).click();
    await expect(page.getByRole("cell", { name: "1% / 2% / 20%" })).toBeVisible();

    // A registered contractor with TC1 as the default section.
    await nav(page, "Suppliers").click();
    await page.getByRole("button", { name: "New supplier" }).click();
    await page.getByRole("textbox", { name: "Code", exact: true }).fill("BUILD");
    await page.getByLabel("Name", { exact: true }).fill("Builders Co");
    await page.getByRole("textbox", { name: /^GSTIN/ }).fill("33AABCB1234B1Z5");
    await page.getByLabel("Default TDS section").selectOption({ label: "TC1 · Test contracts" });
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Supplier created.")).toBeVisible();

    // Bill of 10,000 + 18% GST: TDS 2% (company deductee) on the taxable value = 200; payable 11,600.
    await nav(page, "Supplier invoices").click();
    await page.getByRole("button", { name: "Record invoice" }).click();
    await expect(page.getByRole("heading", { name: "Record supplier invoice" })).toBeVisible();
    await page.getByRole("combobox", { name: "Supplier", exact: true }).selectOption({ label: "BUILD · Builders Co (state 33)" });
    await expect(page.getByLabel("TDS section")).toContainText("Supplier default (TC1)");
    await page.getByLabel("Supplier invoice number").fill("BC/77");
    await page.getByRole("button", { name: "+ Add direct line" }).click();
    await page.getByLabel("Direct line 1 account").selectOption({ label: "5800 · Office and Administrative Expenses" });
    await page.getByLabel("Direct line 1 description").fill("Repairs");
    await page.getByLabel("Direct line 1 rate").fill("10000");
    await page.getByRole("button", { name: "Save & post" }).click();
    await expect(page.getByRole("heading", { name: /^PI\/HO\// })).toBeVisible();
    await expect(page.locator("tfoot")).toContainText("Less TDS TC1 @ 2% on 10,000.00");
    await expect(page.locator("tfoot")).toContainText("−200.00");
    await expect(page.locator("tfoot")).toContainText("11,600.00");
    if (shots) await page.screenshot({ path: `${shots}/supplier-invoice-tds.png`, fullPage: true });

    // Deposit it: the challan form proposes the pending 200.
    await nav(page, "TDS challans").click();
    await expect(page.getByRole("heading", { name: "TDS challans" })).toBeVisible();
    await page.getByRole("button", { name: "Record challan" }).click();
    await expect(page.getByRole("heading", { name: "Record TDS challan" })).toBeVisible();
    await page.getByLabel("Deductions for month").fill(thisMonth());
    await expect(page.getByLabel("Deposit TC1")).toHaveValue("200");
    await page.getByRole("textbox", { name: /^BSR code/ }).fill("0510308");
    await page.getByRole("textbox", { name: /^Challan serial/ }).fill("00012");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: /^TC\/HO\// })).toBeVisible();
    await page.getByRole("button", { name: "Post challan" }).click();
    await expect(page.getByText("Challan posted.")).toBeVisible();
    await expect(badge(page)).toHaveText("Posted");

    // A second deposit for the same month would exceed what was deducted.
    await nav(page, "TDS challans").click();
    await page.getByLabel("Deducted up to the end of").fill(thisMonth());
    await expect(page.locator("tfoot")).toContainText("0.00");

    // Reports reconcile to the ledgers.
    await nav(page, "GST & TDS reports").click();
    await expect(page.getByRole("heading", { name: "Tax reports" })).toBeVisible();
    await page.getByRole("tab", { name: "Inward supplies" }).click();
    await expect(page.getByRole("cell", { name: "BC/77" })).toBeVisible();
    await page.getByRole("tab", { name: "GST reconciliation" }).click();
    await expect(page.getByText("Agrees with the GST ledgers")).toBeVisible();
    await page.getByRole("tab", { name: "TDS payable" }).click();
    await expect(page.getByText("Agrees with the ledger")).toBeVisible();
    await expect(page.getByRole("cell", { name: "0510308" })).toBeVisible();
    const csv = page.waitForEvent("download");
    await page.getByRole("button", { name: "Export CSV" }).click();
    expect((await csv).suggestedFilename()).toMatch(/\.csv$/);
    if (shots) await page.screenshot({ path: `${shots}/tds-register.png`, fullPage: true });
  });

  test("tax-inclusive sale; e-invoice is refused honestly without a provider", async ({ page }) => {
    await login(page);
    await page.getByRole("link", { name: new RegExp(code) }).click();

    await nav(page, "Customers").click();
    await page.getByRole("button", { name: "New customer" }).click();
    await page.getByRole("textbox", { name: "Code", exact: true }).fill("INITECH");
    await page.getByLabel("Name", { exact: true }).fill("Initech Ltd");
    await page.getByRole("textbox", { name: /^GSTIN/ }).fill("33AACCI1234C1Z5");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Customer created.")).toBeVisible();
    await expect(page.getByRole("cell", { name: "33AACCI1234C1Z5" })).toBeVisible();

    // 1,180 including 18% GST: taxable 1,000 + CGST 90 + SGST 90.
    await nav(page, "Sales invoices").click();
    await page.getByRole("button", { name: "New invoice" }).click();
    await expect(page.getByRole("heading", { name: "New sales invoice" })).toBeVisible();
    await page.getByRole("combobox", { name: "Customer", exact: true }).selectOption({ label: "INITECH · Initech Ltd (state 33)" });
    await expect(page.getByText("intra-state supply (CGST + SGST)")).toBeVisible();
    await page.getByRole("button", { name: "+ Add charge" }).click();
    await page.getByLabel("Charge 1 description").fill("Annual support");
    await page.getByLabel("Charge 1 HSN").fill("9987");
    await page.getByLabel("Charge 1 quantity").fill("1");
    await page.getByLabel("Charge 1 rate").fill("1180");
    await page.getByLabel("Charge 1 price includes GST").check();
    await expect(page.locator(".meta-list")).toContainText("1,000.00");
    await expect(page.locator(".meta-list")).toContainText("1,180.00");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: "Draft invoice" })).toBeVisible();
    await page.getByRole("button", { name: "Post invoice" }).click();
    await expect(page.getByRole("heading", { name: /^SI\/HO\// })).toBeVisible();
    await expect(page.locator(".invoice-doc")).toContainText("1,180.00");
    await expect(page.locator(".invoice-doc")).toContainText("90.00");

    // No GST service provider is configured in this environment: the attempt is refused and logged, never simulated.
    await expect(page.getByText("No GST service provider is connected")).toBeVisible();
    await page.getByRole("button", { name: "Generate IRN" }).click();
    await expect(page.locator(".alert-error")).toBeVisible();
    await page.getByText(/Portal attempts \(1\)/).click();
    await expect(page.getByText("Not configured")).toBeVisible();
    await expect(page.getByText("Not generated").first()).toBeVisible();
    if (shots) await page.screenshot({ path: `${shots}/einvoice-not-configured.png`, fullPage: true });

    await nav(page, "GST & TDS reports").click();
    await page.getByRole("tab", { name: "Outward supplies" }).click();
    await expect(page.getByRole("cell", { name: "B2B — registered buyers" })).toBeVisible();
    await page.getByRole("tab", { name: "HSN summary" }).click();
    await expect(page.getByRole("cell", { name: "9987" })).toBeVisible();
  });
});
