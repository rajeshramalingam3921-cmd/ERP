import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Phase 6 enterprise upgrade: module switches, system health and the business assistant.
// Masters are set up through the API; everything this phase adds is driven through the UI.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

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

async function apiClient(request: APIRequestContext, companyId: string) {
  const login = await request.post("/api/v1/auth/login", { data: { email, password } });
  expect(login.ok()).toBeTruthy();
  const token = (await login.json()).accessToken as string;
  const base = `/api/v1/companies/${companyId}`;
  const call = async (method: "GET" | "POST" | "PUT", path: string, data?: unknown) => {
    const r = await request.fetch(`${base}${path}`, { method, data, headers: { authorization: `Bearer ${token}` } });
    expect(r.ok(), `${method} ${path}: ${r.status()} ${await r.text()}`).toBeTruthy();
    return r.json();
  };
  return call;
}


test("module switches: a switched-off module leaves the menu and the API, then comes back", async ({ page }) => {
  const code = `MS${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Switches");
  const call = await apiClient(page.request, companyId);
  await page.goto(`/c/${companyId}/module-switches`);
  await expect(page.getByRole("heading", { name: "Module switches" })).toBeVisible();
  await expect(nav(page, "Shipments & POD")).toBeVisible();
  await page.getByLabel("Transport on").uncheck();
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Module switches saved.")).toBeVisible();
  await expect(nav(page, "Shipments & POD")).toHaveCount(0);
  const refused = await page.request.get(`/api/v1/companies/${companyId}/transport/shipments`, {
    headers: { authorization: `Bearer ${(await (await page.request.post("/api/v1/auth/login", { data: { email, password } })).json()).accessToken}` } });
  expect(refused.status()).toBe(403);
  expect((await refused.json()).code).toBe("module.disabled");
  if (shots) await page.screenshot({ path: `${shots}/p6-module-switches.png`, fullPage: true });
  await page.getByLabel("Transport on").check();
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Module switches saved.")).toBeVisible();
  await expect(nav(page, "Shipments & POD")).toBeVisible();
  await call("GET", "/transport/shipments"); // 200 again once switched back on
});

test("system health: live database, guards and an honest backup status", async ({ page }) => {
  const code = `SH${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Health");
  await page.goto(`/c/${companyId}/system-health`);
  await expect(page.getByRole("heading", { name: "System health" })).toBeVisible();
  await expect(page.getByText("Connected", { exact: true })).toBeVisible();
  await expect(page.getByText("Integrity guards", { exact: true })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Backups" })).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/p6-system-health.png`, fullPage: true });
});

test("assistant: answers from company data and only drafts a requisition", async ({ page }) => {
  const code = `AS${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Assistant");
  const call = await apiClient(page.request, companyId);
  const nos = (await call("GET", "/units")).find((u: { code: string }) => u.code === "NOS").id;
  await call("POST", "/items", { code: "BRG", name: "Bearing", unitId: nos, type: "Stock", hsnCode: "8482", gstRate: 18, reorderLevel: 10, reorderQuantity: 25, purchaseRate: 120 });
  await page.goto(`/c/${companyId}/assistant`);
  await expect(page.getByRole("heading", { name: "Business assistant" })).toBeVisible();
  await page.getByLabel("Question").fill("write me a poem");
  await page.getByRole("button", { name: "Ask", exact: true }).click();
  await expect(page.getByText("You asked: write me a poem")).toBeVisible();
  await page.getByLabel("Question").fill("Which items are low on stock?");
  await page.getByRole("button", { name: "Ask", exact: true }).click();
  await expect(page.getByRole("cell", { name: /BRG/ }).first()).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/p6-assistant.png`, fullPage: true });
  await page.getByRole("button", { name: /Draft a purchase requisition/ }).click();
  await page.waitForURL(/purchase-requisitions\/[0-9a-f-]{36}/);
  await expect(page.getByText("Draft", { exact: true }).first()).toBeVisible();
  await expect(page.getByText("Bearing").first()).toBeVisible();
});
