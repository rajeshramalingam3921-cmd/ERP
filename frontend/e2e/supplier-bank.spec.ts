import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Gap G3: supplier bank accounts under maker-checker. An accountant requests the account through the API; the administrator
// approves it in the UI, then requests a change and is refused when approving their own request.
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

test("supplier bank: accountant requests, a second person approves, own change cannot be self-approved", async ({ page, playwright, baseURL }) => {
  const code = `SB${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Supplier bank");
  const call = await apiClient(page.request, companyId);
  const accountant = (await call("GET", "/roles")).find((r: { name: string }) => r.name === "Accountant").id;
  const accEmail = `acc-${code.toLowerCase()}@e2e.vornlo.test`;
  const accPass = "E2e-Accountant-Pass-1";
  await call("POST", "/users", { email: accEmail, fullName: "E2E Accountant", initialPassword: accPass, roles: [{ roleId: accountant }] });
  const sup = await call("POST", "/suppliers", { code: "BANKSUP", name: "Bank supplier", stateCode: "33", paymentTermsDays: 30 });
  const accCtx = await playwright.request.newContext({ baseURL });
  const asAccountant = await apiClient(accCtx, companyId, accEmail, accPass);
  await asAccountant("POST", `/suppliers/${sup.id}/bank-accounts`, { accountName: "Bank Supplier Pvt Ltd", accountNumber: "5010 0123 456789", ifsc: "HDFC0001234", bankName: "HDFC Bank" });
  await accCtx.dispose();

  await page.goto(`/c/${companyId}/suppliers`);
  await page.getByRole("row", { name: /BANKSUP/ }).getByRole("button", { name: "Bank" }).click();
  const dialog = page.getByRole("dialog");
  const pending = dialog.getByLabel("Pending bank account");
  await expect(pending).toContainText("50100123456789");
  await expect(pending).toContainText("HDFC0001234");
  await pending.getByRole("button", { name: "Approve" }).click();
  await expect(dialog.getByText("Bank account approved and now active.")).toBeVisible();
  await expect(dialog.getByLabel("Active bank account")).toContainText("50100123456789");

  // The administrator requests a change and may not approve it themselves; the server refuses.
  await dialog.getByRole("button", { name: "Request change" }).click();
  await dialog.getByLabel("Account holder name").fill("Bank Supplier Pvt Ltd");
  await dialog.getByLabel("Account number").fill("1111-2222-3333");
  await dialog.getByLabel("IFSC").fill("icic0000999");
  await dialog.getByLabel("Bank note").fill("Confirmed by phone with the supplier");
  await dialog.getByRole("button", { name: "Submit for approval" }).click();
  await expect(dialog.getByText(/A payment approver must approve it/)).toBeVisible();
  const mine = dialog.getByLabel("Pending bank account");
  await expect(mine).toContainText("111122223333");
  await mine.getByRole("button", { name: "Approve" }).click();
  await expect(dialog.getByRole("alert").filter({ hasText: "cannot approve or reject a bank-account change you requested" })).toBeVisible();
  await expect(dialog.getByLabel("Active bank account")).toContainText("50100123456789");
  if (shots) await page.screenshot({ path: `${shots}/supplier-bank.png`, fullPage: true });

  // Rejecting one's own request is refused the same way; it stays pending for a second person.
  await mine.getByRole("button", { name: "Reject" }).click();
  await mine.getByLabel("Rejection reason").fill("Not confirmed in writing");
  await mine.getByRole("button", { name: "Confirm reject" }).click();
  await expect(dialog.getByRole("alert").filter({ hasText: "cannot approve or reject" })).toBeVisible();
  await expect(dialog.getByLabel("Pending bank account")).toBeVisible();
});
