import { expect, test, type Page } from "@playwright/test";

// Phase 7 notifications through the UI: a journal submitted by the administrator reaches the approver's bell, the approver
// opens it from there and approves, and the administrator is told. Needs the API's background worker running (the default);
// the stack for the browser tests runs it every 2 seconds. Amounts are test data.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `NTF${Date.now().toString(36).toUpperCase()}`;
const approverEmail = `notify-approver-${code.toLowerCase()}@e2e.test`;
const approverPassword = "Approver-Pass-2026";

const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

async function login(page: Page, user = email, pass = password) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(user);
  await page.getByLabel("Password", { exact: true }).fill(pass);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
}

/** The bell polls once a minute; reload until the worker has produced the notification. */
async function waitForBell(page: Page, label: RegExp) {
  await expect(async () => {
    await page.reload();
    await expect(page.getByRole("button", { name: label })).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 45_000, intervals: [1_000, 2_000, 3_000] });
}

test.describe.serial("Phase 7 notifications", () => {
  test("approval request in the bell, decision back to the maker", async ({ page, browser }) => {
    test.setTimeout(150_000);
    await login(page);
    await page.goto("/companies");
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`E2E Notify ${code}`);
    await page.getByRole("button", { name: "Create company" }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

    await nav(page, "Users & roles").click();
    await page.getByRole("button", { name: "Add user" }).click();
    await page.getByLabel("Full name").fill("Notify Approver");
    await page.getByLabel("Email").fill(approverEmail);
    await page.getByLabel("Initial password").fill(approverPassword);
    await page.getByRole("combobox", { name: "Role", exact: true }).first().selectOption({ label: "Approver" });
    await page.getByRole("dialog").getByRole("button", { name: "Add user" }).click();
    await expect(page.getByRole("cell", { name: approverEmail })).toBeVisible();

    await nav(page, "Journals").click();
    await page.getByRole("button", { name: "New journal" }).click();
    await page.getByLabel("Narration").fill("Petty cash top-up");
    await page.getByLabel("Line 1 account").selectOption({ label: "1110 · Cash in Hand" });
    await page.getByLabel("Line 1 debit").fill("4500");
    await page.getByLabel("Line 2 account").selectOption({ label: "1121 · Primary Bank Account" });
    await page.getByRole("button", { name: "Balance the entry" }).click();
    await page.getByRole("button", { name: "Save draft" }).click();
    await page.getByRole("button", { name: "Submit for approval" }).click();
    await expect(page.getByText("Submitted for approval.")).toBeVisible();
    const journalPath = new URL(page.url()).pathname;

    // The approver's bell shows the request; opening it lands on the journal.
    const ctx = await browser.newContext({ viewport: { width: 1360, height: 900 } });
    const ap = await ctx.newPage();
    await login(ap, approverEmail, approverPassword);
    await ap.goto(journalPath.replace(/\/journals\/.*$/, "/dashboard"));
    await waitForBell(ap, /^Notifications, 1 unread$/);
    await ap.getByRole("button", { name: /^Notifications, 1 unread$/ }).click();
    const item = ap.getByRole("dialog", { name: "Latest notifications" }).getByRole("link", { name: /awaits your approval/ });
    await expect(item).toContainText("₹4,500.00 · Petty cash top-up");
    if (shots) await ap.screenshot({ path: `${shots}/notification-bell.png` });
    await item.click();
    await expect(ap).toHaveURL(new RegExp(`${journalPath}$`));
    await ap.getByRole("button", { name: "Approve & post" }).click();
    await expect(ap.getByText("Approved and posted.")).toBeVisible();
    await ctx.close();

    // The maker hears the decision.
    await waitForBell(page, /^Notifications, 1 unread$/);
    await nav(page, "Notifications").click();
    await expect(page.getByRole("heading", { name: "Notifications" })).toBeVisible();
    await expect(page.getByRole("button", { name: /was approved and posted by Notify Approver/ })).toBeVisible();
    await expect(page.getByText("No e-mail provider is set up on this server")).toBeVisible();
    if (shots) await page.screenshot({ path: `${shots}/notifications.png`, fullPage: true });
    await page.getByRole("button", { name: "Mark all as read" }).click();
    await expect(page.getByText("You're all caught up.")).toBeVisible();
    await expect(page.getByRole("button", { name: "Notifications", exact: true })).toBeVisible();
  });
});
