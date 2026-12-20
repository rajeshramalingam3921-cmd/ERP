import { expect, test, type Page } from "@playwright/test";

// 1.10 My Approvals: documents submitted by the administrator wait in the approver's list; the approver reviews,
// approves one and rejects the other with a reason, through the same backend rules as the document pages. Amounts are test data.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `MYA${Date.now().toString(36).toUpperCase()}`;
const approverEmail = `my-approvals-${code.toLowerCase()}@e2e.test`;
const approverPassword = "Approver-Pass-2026";

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

async function login(page: Page, user = email, pass = password) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(user);
  await page.getByLabel("Password", { exact: true }).fill(pass);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
}

async function submitJournal(page: Page, narration: string, amount: string) {
  await nav(page, "Journals").click();
  await page.getByRole("button", { name: "New journal" }).click();
  await page.getByLabel("Narration").fill(narration);
  await page.getByLabel("Line 1 account").selectOption({ label: "1110 · Cash in Hand" });
  await page.getByLabel("Line 1 debit").fill(amount);
  await page.getByLabel("Line 2 account").selectOption({ label: "1121 · Primary Bank Account" });
  await page.getByRole("button", { name: "Balance the entry" }).click();
  await page.getByRole("button", { name: "Save draft" }).click();
  await page.getByRole("button", { name: "Submit for approval" }).click();
  await expect(page.getByText("Submitted for approval.")).toBeVisible();
}

test("my approvals: review, approve and reject waiting documents", async ({ page, browser }) => {
  test.setTimeout(120_000);
  await login(page);
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`E2E Approvals ${code}`);
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
  const companyPath = new URL(page.url()).pathname.replace(/\/dashboard$/, "");

  await nav(page, "Users & roles").click();
  await page.getByRole("button", { name: "Add user" }).click();
  await page.getByLabel("Full name").fill("Inbox Approver");
  await page.getByLabel("Email").fill(approverEmail);
  await page.getByLabel("Initial password").fill(approverPassword);
  await page.getByRole("combobox", { name: "Role", exact: true }).first().selectOption({ label: "Approver" });
  await page.getByRole("dialog").getByRole("button", { name: "Add user" }).click();
  await expect(page.getByRole("cell", { name: approverEmail })).toBeVisible();

  await submitJournal(page, "Petty cash top-up", "4500");
  await submitJournal(page, "Duplicate top-up", "700");

  // The maker sees their own documents marked as prepared by them.
  await nav(page, "My approvals").click();
  await expect(page.getByRole("heading", { name: "My Approvals" })).toBeVisible();
  await expect(page.getByRole("row", { name: /Petty cash top-up/ }).getByText("You")).toBeVisible();

  const ctx = await browser.newContext();
  const ap = await ctx.newPage();
  await login(ap, approverEmail, approverPassword);
  await ap.goto(`${companyPath}/approvals`);
  await expect(ap.getByRole("heading", { name: "Waiting for you (2)" })).toBeVisible();

  await ap.getByRole("row", { name: /Petty cash top-up/ }).getByRole("button", { name: /^Review/ }).click();
  const dialog = ap.getByRole("dialog");
  await expect(dialog.getByText(/Cash in Hand/).first()).toBeVisible();
  if (shots) await ap.screenshot({ path: `${shots}/my-approvals-review.png`, fullPage: true });
  await dialog.getByRole("button", { name: "Approve" }).click();
  await expect(ap.getByRole("heading", { name: "Waiting for you (1)" })).toBeVisible();

  await ap.getByRole("row", { name: /Duplicate top-up/ }).getByRole("button", { name: /^Review/ }).click();
  await ap.getByRole("dialog").getByRole("button", { name: "Reject…" }).click();
  await expect(ap.getByRole("dialog").getByRole("button", { name: "Confirm reject" })).toBeDisabled();
  await ap.getByRole("dialog").getByLabel("Reason for rejecting (required)").fill("Entered twice");
  await ap.getByRole("dialog").getByRole("button", { name: "Confirm reject" }).click();
  await expect(ap.getByText("Nothing is waiting for your approval.")).toBeVisible();
  await ctx.close();
});
