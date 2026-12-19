import { expect, test, type Page } from "@playwright/test";
import { readFile } from "node:fs/promises";

// Phase 7 attachments through the UI: attach a PDF to a draft journal, download it and compare bytes, see a renamed
// executable refused, then remove the file with a reason. Needs file storage on the API (the e2e stack sets Storage__LocalPath).
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `ATT${Date.now().toString(36).toUpperCase()}`;
const pdf = Buffer.from("%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

test("attach, download, refuse a spoofed file and remove with a reason", async ({ page }) => {
  test.setTimeout(120_000);
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`E2E Attach ${code}`);
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

  await nav(page, "Journals").click();
  await page.getByRole("button", { name: "New journal" }).click();
  await page.getByLabel("Narration").fill("Office rent advance");
  await page.getByLabel("Line 1 account").selectOption({ label: "1110 · Cash in Hand" });
  await page.getByLabel("Line 1 debit").fill("1200");
  await page.getByLabel("Line 2 account").selectOption({ label: "1121 · Primary Bank Account" });
  await page.getByRole("button", { name: "Balance the entry" }).click();
  await page.getByRole("button", { name: "Save draft" }).click();

  const panel = page.getByRole("region", { name: "Attachments" });
  await expect(panel.getByText("No attachments.")).toBeVisible();
  await panel.getByLabel("Attachment description").fill("Signed rent receipt");
  await panel.getByLabel("Attach file").setInputFiles({ name: "rent-receipt.pdf", mimeType: "application/pdf", buffer: pdf });
  await expect(panel.getByText("Attached rent-receipt.pdf.")).toBeVisible();
  await expect(panel.getByText("Signed rent receipt")).toBeVisible();

  const [dl] = await Promise.all([page.waitForEvent("download"), panel.getByRole("button", { name: "rent-receipt.pdf" }).click()]);
  expect(dl.suggestedFilename()).toBe("rent-receipt.pdf");
  expect(Buffer.compare(await readFile((await dl.path())!), pdf)).toBe(0);

  await panel.getByLabel("Attach file").setInputFiles({ name: "invoice.pdf", mimeType: "application/pdf", buffer: Buffer.from([0x4d, 0x5a, 0x90, 0x00]) });
  await expect(panel.getByText("does not match its PDF extension")).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/p7-attachments.png`, fullPage: true });

  await panel.getByRole("button", { name: "Remove" }).click();
  await page.getByRole("dialog").getByLabel("Reason").fill("Wrong receipt scanned");
  await page.getByRole("dialog").getByRole("button", { name: "Remove" }).click();
  await expect(panel.getByText("No attachments.")).toBeVisible();
  await panel.getByLabel("Show removed").check();
  await expect(panel.getByText(/Wrong receipt scanned/)).toBeVisible();
});
