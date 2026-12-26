import { expect, test, type Page } from "@playwright/test";

// Phases 10–12 browser E2E: Tally Alt+G command palette, CRM Lead -> Activity -> Customer conversion,
// Tally XML dry-run & master import, Projects & Job Costing, and Multi-Company Group Consolidation.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `ENT${Date.now().toString(36).toUpperCase()}`;

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

test("Phases 10–12: Tally Go-To, CRM conversion, Tally XML import, Projects, and Consolidation", async ({ page }) => {
  test.setTimeout(180_000);
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));

  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`E2E Enterprise ${code}`);
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

  // 1. Phase 10 Tally Go-To (Alt+G) command palette opens and jumps to CRM leads.
  await page.keyboard.press("Alt+g");
  const palette = page.getByRole("dialog", { name: "Go To command palette" });
  await expect(palette).toBeVisible();
  await palette.getByRole("textbox").fill("CRM leads");
  await page.keyboard.press("Enter");
  await expect(page.getByRole("heading", { name: /CRM — Leads & Sales Pipeline/i })).toBeVisible();

  // 2. Phase 11 CRM Lead -> Log Activity -> Convert to Customer.
  await page.getByRole("button", { name: "New lead" }).click();
  const dlg = page.getByRole("dialog");
  await dlg.getByLabel(/Opportunity name/i).fill("Apex Factory Automation");
  await dlg.getByLabel(/Company name/i).fill("Apex Controls Pvt Ltd");
  await dlg.getByLabel(/Contact person/i).fill("Suresh");
  await dlg.getByLabel(/State code/i).fill("33");
  await dlg.getByLabel(/Expected value/i).fill("250000");
  await dlg.getByLabel(/Probability/i).fill("60");
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Apex Factory Automation")).toBeVisible();

  await page.getByRole("button", { name: /Log \(0\)/ }).click();
  const actDlg = page.getByRole("dialog");
  await actDlg.getByLabel(/Summary/i).fill("Completed technical walkthrough");
  await actDlg.getByRole("button", { name: "Add activity" }).click();
  await expect(page.getByText("Activity logged.")).toBeVisible();

  await page.getByRole("button", { name: "Convert" }).click();
  await expect(page.getByText("Customer ✓")).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/p11-crm.png`, fullPage: true });

  // 3. Tally backup: a file Tally did not write is refused with a reason. Phase 12 Tally XML: load sample XML -> dry-run -> atomic import.
  await nav(page, "Tally import & export").click();
  await expect(page.getByRole("heading", { name: "Tally import & export" })).toBeVisible();
  await page.getByLabel(/^Tally backup file/).setInputFiles({ name: "TDBK1800_100005.001", mimeType: "application/octet-stream", buffer: Buffer.from("Apex Traders") });
  await page.getByRole("button", { name: "Check the backup" }).click();
  await expect(page.getByText(/This is not a Tally backup/)).toBeVisible();
  await page.getByRole("button", { name: "Load sample" }).click();
  await page.getByRole("button", { name: "Validate (Dry Run)" }).click();
  await expect(page.getByText("Dry-Run Validation Result")).toBeVisible();
  await page.getByRole("button", { name: "Import Masters" }).click();
  await expect(page.getByText("Tally XML masters imported.")).toBeVisible();

  // 4. Phase 12 Projects & Job Costing + Milestone + Profitability tab.
  await nav(page, "Projects & costing").click();
  await expect(page.getByRole("heading", { name: /Projects & Job Costing/i })).toBeVisible();
  await page.getByRole("button", { name: "New Project" }).click();
  const pDlg = page.getByRole("dialog");
  await pDlg.getByLabel(/Project Code/i).fill("PRJ-E2E");
  await pDlg.getByLabel(/Project Name/i).fill("Chennai Solar EPC");
  await pDlg.getByLabel(/Contract Value/i).fill("500000");
  await pDlg.getByLabel(/Budget Cost/i).fill("350000");
  await pDlg.getByRole("button", { name: "Save Project" }).click();
  await expect(page.getByText("Chennai Solar EPC")).toBeVisible();

  await page.getByRole("button", { name: "+ Milestone" }).click();
  const msDlg = page.getByRole("dialog");
  await msDlg.getByLabel(/Milestone Title/i).fill("Phase 1 Commissioning");
  await msDlg.getByLabel(/Billing Amount/i).fill("150000");
  await msDlg.getByRole("button", { name: "Add Milestone" }).click();
  await expect(page.getByText("Phase 1 Commissioning")).toBeVisible();

  await page.getByRole("button", { name: /Profitability P&L/i }).click();
  await expect(page.getByText("PRJ-E2E")).toBeVisible();

  // 5. Phase 12 Multi-Company Group Consolidation.
  await nav(page, "Group consolidation").click();
  await expect(page.getByRole("heading", { name: /Multi-Company Consolidation/i })).toBeVisible();
  await page.getByRole("button", { name: /Run Consolidation/i }).click();
  await expect(page.getByText("Consolidated Net Profit")).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/p12-consolidation.png`, fullPage: true });
});
