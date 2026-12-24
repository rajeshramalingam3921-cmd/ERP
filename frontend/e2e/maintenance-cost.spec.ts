import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.18: a completed work order's outside cost and labour are booked to the ledger through a draft journal.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;

async function newCompany(page: Page, code: string, name: string) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`${name} ${code}`);
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByLabel("Require a second person").uncheck();
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
  return page.url().match(/\/c\/([0-9a-f-]{36})/)![1];
}

async function apiClient(request: APIRequestContext, companyId: string, who = email, pass = password) {
  const login = await request.post("/api/v1/auth/login", { data: { email: who, password: pass } });
  expect(login.ok(), await login.text()).toBeTruthy();
  const token = (await login.json()).accessToken as string;
  const base = `/api/v1/companies/${companyId}`;
  return async (method: "GET" | "POST" | "PUT", path: string, data?: unknown) => {
    const r = await request.fetch(`${base}${path}`, { method, data, headers: { authorization: `Bearer ${token}` } });
    expect(r.ok(), `${method} ${path}: ${r.status()} ${await r.text()}`).toBeTruthy();
    return r.json();
  };
}


test("maintenance cost to ledger", async ({ page }) => {
  const code = `MC${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Maintenance cost");
  const call = await apiClient(page.request, companyId);
  const branchId = (await call("GET", "/branches"))[0].id;
  const eq = await call("POST", "/maintenance/equipment", { code: "CNC1", name: "CNC lathe", branchId, criticality: "High" });
  const wo = await call("POST", "/maintenance/work-orders", { equipmentId: eq.id, type: "Corrective", priority: "High", description: "Spindle bearing", plannedDate: "2026-06-10" });
  await call("POST", `/maintenance/work-orders/${wo.id}/start`);
  await call("POST", `/maintenance/work-orders/${wo.id}/complete`, { completedDate: "2026-06-11", downtimeMinutes: 60, labourHours: 2, partsCost: 500, workDone: "Bearing replaced by vendor" });

  await page.goto(`/c/${companyId}/maintenance-costs?from=2026-06-01&to=2026-06-30`);
  const table = page.getByTestId("maintenance-costs");
  const row = table.getByRole("row", { name: new RegExp(wo.number) });
  await expect(row).toContainText("Not booked");
  await row.getByRole("button", { name: "Book cost" }).click();
  await expect(page.getByLabel("Book outside cost")).toBeChecked();
  await page.getByLabel("Labour rate").fill("300");
  await expect(page.getByRole("dialog")).toContainText("1,100.00");
  if (shots) await page.screenshot({ path: `${shots}/maintenance-cost.png`, fullPage: true });
  await page.getByRole("button", { name: "Raise draft journal" }).click();
  await expect(page.getByText(/Draft journal for .*1,100\.00 raised/)).toBeVisible();
  await expect(table).toContainText("Every completed work order in this period is booked.");
  await page.getByLabel("Only orders not yet booked").uncheck();
  await expect(row).toContainText("(Draft)");

  // The work order shows the journal, which opens as a normal journal to submit and post.
  await page.goto(`/c/${companyId}/maintenance-orders/${wo.id}`);
  await expect(page.getByLabel("Ledger booking")).toContainText("booked by journal");
  await page.getByLabel("Ledger booking").getByRole("link").click();
  await expect(page.getByText(/Maintenance cost of work order/).first()).toBeVisible();
  await expect(page.getByText("1,100.00").first()).toBeVisible();
});
