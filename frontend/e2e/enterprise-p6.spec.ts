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
  // No backup service reports to the test server, so nothing is claimed about its copies either.
  await expect(page.locator("dl > div", { hasText: "Last copy outside this server" }).locator("dd")).toHaveText("Unknown");
  if (shots) await page.screenshot({ path: `${shots}/p6-system-health.png`, fullPage: true });
});

/** Texts that touch the border of their box, and boxes that stand directly on what is above them. */
const crowded = (page: Page) => page.evaluate(() => {
  const out: string[] = [];
  const shown = (e: Element) => e.getBoundingClientRect().height > 1 && !e.closest("dialog, details:not([open])");
  document.querySelectorAll("main .card").forEach((card) => {
    if (!shown(card)) return;
    const box = card.getBoundingClientRect(), text = document.createTreeWalker(card, NodeFilter.SHOW_TEXT), range = document.createRange();
    while (text.nextNode()) {
      range.selectNodeContents(text.currentNode);
      const r = range.getClientRects()[0], words = text.currentNode.textContent!.trim();
      if (words && r?.width && shown(text.currentNode.parentElement!) && (r.left - box.left < 6 || r.top - box.top < 4)) out.push(`at the border: ${words.slice(0, 60)}`);
    }
    const above = card.previousElementSibling;
    if (above && card.parentElement!.matches("main") && shown(above) && box.top - above.getBoundingClientRect().bottom < 8) out.push(`no gap above: ${card.textContent!.slice(0, 60)}`);
  });
  return out;
});

test("boxes: text keeps its distance from the border and boxes stand apart", async ({ page }) => {
  const companyId = await newCompany(page, `BX${Date.now().toString(36).toUpperCase()}`, "E2E Boxes");
  for (const path of ["system-health", "cycle-counts", "provisions", "lead-times", "maintenance", "maintenance-history", "training", "vehicles", "transport-report", "freight-cost", "reports/production-yield", "/account"]) {
    await page.goto(path.startsWith("/") ? path : `/c/${companyId}/${path}`);
    await expect(page.locator("main h1")).toBeVisible();
    await expect(page.locator("main .loading")).toHaveCount(0);
    await expect(page.locator("main .card").first()).toBeVisible();
    expect(await crowded(page), path).toEqual([]);
  }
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
  const question = page.getByText("You asked: write me a poem");
  await expect(question).toBeVisible();
  // The answer stands inside its box, not against the border.
  const box = (await question.locator("..").boundingBox())!, text = (await question.boundingBox())!;
  expect(Math.min(text.x - box.x, text.y - box.y)).toBeGreaterThanOrEqual(12);
  await page.getByLabel("Question").fill("Which items are low on stock?");
  await page.getByRole("button", { name: "Ask", exact: true }).click();
  await expect(page.getByRole("cell", { name: /BRG/ }).first()).toBeVisible();
  // A gap between two answers; on a phone the branch list keeps its width (the button used to squeeze it to nothing).
  const latest = (await page.getByText("You asked: Which items are low on stock?").locator("..").boundingBox())!, older = (await question.locator("..").boundingBox())!;
  expect(older.y - (latest.y + latest.height)).toBeGreaterThanOrEqual(12);
  await page.setViewportSize({ width: 390, height: 844 });
  expect((await page.locator("main select").boundingBox())!.width).toBeGreaterThan(100);
  await page.setViewportSize({ width: 1360, height: 900 });
  if (shots) await page.screenshot({ path: `${shots}/p6-assistant.png`, fullPage: true });
  await page.getByRole("button", { name: /Draft a purchase requisition/ }).click();
  await page.waitForURL(/purchase-requisitions\/[0-9a-f-]{36}/);
  await expect(page.getByText("Draft", { exact: true }).first()).toBeVisible();
  await expect(page.getByText("Bearing").first()).toBeVisible();
});
