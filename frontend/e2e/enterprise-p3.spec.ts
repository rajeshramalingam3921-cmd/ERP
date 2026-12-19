import { expect, test, type Page } from "@playwright/test";

// Phase 3 enterprise upgrade: purchase contracts released by purchase orders at the agreed rate.
// Single-user company (approvals off); maker-checker on contracts is covered by the API tests.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `PC${Date.now().toString(36).toUpperCase()}`;
const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

test("purchase contract: agree, activate, release by PO at the contract rate", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`E2E Contracts ${code}`);
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByLabel("Require a second person").uncheck();
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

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
