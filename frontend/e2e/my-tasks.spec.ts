import { expect, test, type Page } from "@playwright/test";

// 1.9 My Tasks: raise a task for yourself with a due date and a link to a page of the application, mark it done, see it under
// finished tasks and reopen it; cancelling needs a reason. Needs the bootstrap admin.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `MT${Date.now().toString(36).toUpperCase()}`;
const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

test("my tasks: raise, complete, reopen and cancel", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`Task Works ${code}`);
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

  await nav(page, "My tasks").click();
  await expect(page.getByRole("heading", { name: "My Tasks", exact: true })).toBeVisible();
  await expect(page.getByText("No open tasks.")).toBeVisible();

  await page.getByRole("button", { name: "New task" }).click();
  const form = page.getByRole("dialog");
  await form.getByLabel("Title").fill("Chase the steel supplier");
  await form.getByLabel("Due date").fill("2026-01-02");
  await form.getByLabel("Priority").selectOption("High");
  await form.getByLabel("Page in this application (optional)").fill("purchase-orders");
  await form.getByRole("button", { name: "Save task" }).click();

  const row = page.getByRole("row", { name: /Chase the steel supplier/ });
  await expect(row.getByText("Overdue")).toBeVisible();
  await expect(row.getByRole("link", { name: "Open purchase-orders" })).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/my-tasks.png`, fullPage: true });

  await row.getByRole("button", { name: "Mark done: Chase the steel supplier" }).click();
  await expect(page.getByText("No open tasks.")).toBeVisible();
  await page.getByRole("tab", { name: "Done and cancelled" }).click();
  // The save is slow and the tab is changed before it ends: the Open tab must still end up with the open tasks.
  await page.route("**/reopen", async (route) => { await new Promise((done) => setTimeout(done, 500)); await route.continue(); });
  await page.getByRole("button", { name: "Reopen: Chase the steel supplier" }).click();
  await page.getByRole("tab", { name: "Open", exact: true }).click();

  await page.getByRole("button", { name: "Cancel: Chase the steel supplier" }).click();
  const cancel = page.getByRole("dialog");
  await expect(cancel.getByRole("button", { name: "Cancel task" })).toBeDisabled();
  await cancel.getByLabel("Reason").fill("Supplier delivered");
  await cancel.getByRole("button", { name: "Cancel task" }).click();
  await expect(page.getByText("No open tasks.")).toBeVisible();
});
