import { readFile } from "node:fs/promises";
import { expect, test, type Page } from "@playwright/test";

// Order-to-cash through the UI. Requires the same stack and admin as accounting.spec.ts.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `SAL${Date.now().toString(36).toUpperCase()}`;
const customer = "GLOBEX · Globex Retail (state 33)";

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

test.describe.serial("Phase 3 order-to-cash", () => {
  test("quote, order, deliver, invoice and collect", async ({ page }) => {
    await login(page);
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E Sales ${code}`);
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByLabel("Require a second person").uncheck();
    await page.getByRole("button", { name: "Create company" }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

    await nav(page, "Customers").click();
    await page.getByRole("button", { name: "New customer" }).click();
    await page.getByRole("textbox", { name: "Code", exact: true }).fill("GLOBEX");
    await page.getByLabel("Name", { exact: true }).fill("Globex Retail");
    await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
    await page.getByRole("textbox", { name: /Credit limit/ }).fill("100000");
    await page.getByLabel("Billing address").fill("12 Mount Road\nChennai 600002");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Customer created.")).toBeVisible();

    // Quotation: 10 chairs at ₹1,000 less 10% discount = 9,000 taxable + 18% GST (intra-state) = 10,620.
    await nav(page, "Quotations").click();
    await page.getByRole("button", { name: "New quotation" }).click();
    await expect(page.getByRole("heading", { name: "New quotation" })).toBeVisible();
    await page.getByRole("combobox", { name: "Customer", exact: true }).selectOption({ label: customer });
    await expect(page.getByText("intra-state supply (CGST + SGST)")).toBeVisible();
    await page.getByLabel("Line 1 description").fill("Office chair");
    await page.getByLabel("Line 1 HSN").fill("9401");
    await page.getByLabel("Line 1 account").selectOption({ label: "4100 · Sales Revenue" });
    await page.getByLabel("Line 1 quantity").fill("10");
    await page.getByLabel("Line 1 rate").fill("1000");
    await page.getByLabel("Line 1 discount").fill("10");
    await expect(page.locator("tfoot")).toContainText("10,620.00");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: /^QT\/HO\// })).toBeVisible();
    await page.getByRole("button", { name: "Mark as sent" }).click();
    await expect(badge(page)).toHaveText("Sent");

    // Convert to a sales order; within the credit limit it is approved on submit.
    await page.getByRole("button", { name: "Convert to order" }).click();
    await expect(page.getByText(/Converting quotation QT\/HO\//)).toBeVisible();
    await page.getByLabel("Customer PO number").fill("GLX-PO-77");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: /^SO\/HO\// })).toBeVisible();
    await page.getByRole("button", { name: "Submit" }).click();
    await expect(page.getByText("Order approved.")).toBeVisible();

    // Partial delivery: 6 of 10; over-delivery is stopped in the form.
    await page.getByRole("button", { name: "Create delivery" }).click();
    await expect(page.getByRole("heading", { name: "New delivery challan" })).toBeVisible();
    await page.getByLabel("Deliver line 1").fill("11");
    await page.getByRole("button", { name: "Save draft challan" }).click();
    await expect(page.locator(".alert-error")).toContainText("only 10");
    await page.getByLabel("Deliver line 1").fill("6");
    await page.getByLabel("Transporter").fill("Speedy Logistics");
    await page.getByLabel("Vehicle number").fill("tn01ab1234");
    await page.getByRole("button", { name: "Save draft challan" }).click();
    await expect(page.getByRole("heading", { name: /^DC\/HO\// })).toBeVisible();
    await page.getByRole("button", { name: "Dispatch" }).click();
    await expect(badge(page)).toHaveText("Dispatched");
    await page.getByRole("button", { name: "Confirm delivery" }).click();
    await page.getByLabel("Received by").fill("Store manager");
    await page.getByRole("button", { name: "Confirm", exact: true }).click();
    await expect(badge(page)).toHaveText("Delivered");

    // Invoice the delivered 6 at the order price: 5,400 taxable + 972 GST = 6,372.
    await page.getByRole("button", { name: "Create invoice" }).click();
    await expect(page.getByRole("heading", { name: "New sales invoice" })).toBeVisible();
    await expect(page.getByLabel(/^Bill DC\/HO\/.* Office chair$/)).toHaveValue("6");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.getByRole("heading", { name: "Draft invoice" })).toBeVisible();
    await page.getByRole("button", { name: "Post invoice" }).click();
    await expect(page.getByRole("heading", { name: /^SI\/HO\// })).toBeVisible();
    await expect(badge(page)).toHaveText("Posted");
    await expect(page.locator(".invoice-doc")).toContainText("6,372.00");
    await expect(page.locator(".invoice-doc")).toContainText("Rupees Six Thousand Three Hundred Seventy Two Only");
    await expect(page.locator(".invoice-doc")).toContainText("9401");
    await expect(page.locator(".invoice-doc")).toContainText("33-Tamil Nadu · intra-state (CGST + SGST)");
    if (shots) await page.screenshot({ path: `${shots}/sales-invoice.png`, fullPage: true });
    const pdf = page.waitForEvent("download");
    await page.getByRole("button", { name: "Download PDF" }).click();
    const invoicePdf = await pdf;
    expect(invoicePdf.suggestedFilename()).toMatch(/^invoice_SI-HO-.+\.pdf$/);
    expect((await readFile((await invoicePdf.path())!)).subarray(0, 5).toString("latin1")).toBe("%PDF-");
    if (shots) await invoicePdf.saveAs(`${shots}/sales-invoice.pdf`);

    // Collect in full.
    await page.getByRole("button", { name: "Record receipt" }).click();
    await expect(page.getByRole("heading", { name: "Record customer receipt" })).toBeVisible();
    await page.getByLabel("Reference").fill("UTR-GLX-1");
    await expect(page.locator("tfoot")).toContainText("6,372.00");
    await page.getByRole("button", { name: "Save & post" }).click();
    await expect(page.getByRole("heading", { name: /^RV\/HO\// })).toBeVisible();
    await expect(badge(page)).toHaveText("Posted");

    // A credit note larger than what is still outstanding is refused (the invoice is fully paid).
    await page.getByRole("link", { name: /^SI\/HO\// }).click();
    await page.getByRole("button", { name: "Credit / debit note" }).click();
    await expect(page.getByRole("heading", { name: "New credit / debit note" })).toBeVisible();
    await page.getByLabel("Note quantity line 1").fill("1");
    await page.getByRole("button", { name: "Save draft" }).click();
    await expect(page.locator(".alert-error")).toContainText("outstanding");

    // A debit note for a price correction posts directly: 6 × ₹10 + 18% = 70.80.
    await page.getByLabel("Note type").selectOption("DebitNote");
    await page.getByLabel("Reason", { exact: true }).selectOption("PriceAdjustment");
    await page.getByLabel("Note quantity line 1").fill("6");
    await page.getByLabel("Note rate line 1").fill("10");
    await expect(page.locator("tfoot")).toContainText("70.80");
    await page.getByRole("button", { name: "Save draft" }).click();
    await page.getByRole("button", { name: "Post debit note" }).click();
    await expect(page.getByRole("heading", { name: /^DN\/HO\// })).toBeVisible();
    await expect(badge(page)).toHaveText("Posted");
  });

  test("sales reports reconcile to the ledger", async ({ page }) => {
    await login(page);
    await page.getByRole("link", { name: new RegExp(code) }).click();

    await nav(page, "Receivables aging").click();
    await expect(page.getByRole("heading", { name: "Receivables aging" })).toBeVisible();
    await expect(page.getByText("Customer balances agree with the receivables control account")).toBeVisible();
    await expect(page.locator("tbody")).toContainText("70.80"); // only the debit note is unpaid

    await nav(page, "Customer ledger").click();
    await expect(page.getByRole("heading", { name: "Customer ledger" })).toBeVisible();
    await page.getByRole("combobox", { name: "Customer", exact: true }).selectOption({ label: customer });
    await expect(page.locator("tfoot")).toContainText("70.80");

    await nav(page, "Sales register").click();
    await expect(page.getByRole("heading", { name: "Sales register" })).toBeVisible();
    await expect(page.locator("tbody").first()).toContainText("Globex Retail");
    await expect(page.locator("tfoot").first()).toContainText("6,442.80"); // invoice 6,372 + debit note 70.80
    if (shots) await page.screenshot({ path: `${shots}/sales-register.png`, fullPage: true });

    await nav(page, "Pending orders").click();
    await expect(page.getByRole("heading", { name: "Pending sales orders" })).toBeVisible();
    await expect(page.locator("tbody")).toContainText("Office chair"); // 4 chairs still to deliver

    await nav(page, "Trial balance").click();
    await expect(page.getByText("✓ Balanced")).toBeVisible();

    // The executive dashboard's sales tile drills down to the same register total.
    await nav(page, "Dashboard").click();
    const tile = page.locator(".stat").filter({ hasText: "Net sales (before tax)" });
    await expect(tile).toBeVisible();
    await expect(page.getByRole("heading", { name: "Top customers (net sales)" })).toBeVisible();
    await expect(page.getByRole("link", { name: "Globex Retail" })).toBeVisible();
    await expect(page.getByRole("heading", { name: "Receivables aging" })).toBeVisible();
    if (shots) await page.screenshot({ path: `${shots}/dashboard.png`, fullPage: true });
    await tile.getByRole("link").click();
    await expect(page.getByRole("heading", { name: "Sales register" })).toBeVisible();
    await expect(page.locator("tfoot").first()).toContainText("6,442.80");
  });
});
