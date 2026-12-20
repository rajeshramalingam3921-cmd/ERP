import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.4: an approved purchase order is amended (quantity change and a new line) and the history shows the versions.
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
test("purchase order amendment: change quantity, add a line, see version history", async ({ page }) => {
  const code = `PA${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E PO amendment");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requirePurchaseApproval: false });
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const sup = await call("POST", "/suppliers", { code: "AMDSUP", name: "Amend Supplier", stateCode: "33", paymentTermsDays: 30 });
  const po = await call("POST", "/purchase-orders", { branchId, supplierId: sup.id, orderDate: "2026-05-01",
    lines: [{ description: "Castings", accountId: acc("5200"), quantity: 10, uom: "nos", rate: 100, gstRate: 0 }] });
  expect((await call("POST", `/purchase-orders/${po.id}/submit`)).status).toBe("Approved");

  await page.goto(`/c/${companyId}/purchase-orders/${po.id}`);
  const card = page.getByLabel("Amendments");
  await expect(card).toContainText("Not amended.");
  await card.getByRole("button", { name: "Amend order" }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel("Quantity line 1").fill("12");
  await dialog.getByRole("button", { name: "Add line" }).click();
  await dialog.getByLabel("New line 1 description").fill("Fixtures");
  await dialog.getByLabel("New line 1 account").selectOption(acc("5200"));
  await dialog.getByLabel("New line 1 quantity").fill("2");
  await dialog.getByLabel("New line 1 rate").fill("500");
  await dialog.getByLabel("New line 1 GST %").fill("0");
  await dialog.getByLabel("Reason for amendment").fill("Supplier can supply two more and fixtures");
  await dialog.getByRole("button", { name: "Apply amendment" }).click();
  await expect(page.getByTestId("po-amendments")).toContainText("Applied");
  await expect(page.getByTestId("po-amendments")).toContainText("Line 1: 10 × 100.00 → 12 × 100.00");
  await expect(page.getByText("· amendment 1")).toBeVisible();
  await expect(page.getByRole("cell", { name: "Fixtures", exact: true })).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/po-amendment.png`, fullPage: true });
  const after = await call("GET", `/purchase-orders/${po.id}`);
  expect(after.totalAmount).toBe(2200);
  expect(after.amendmentNo).toBe(1);
});
