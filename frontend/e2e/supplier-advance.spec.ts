import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Gap G4: a supplier advance is adjusted against a later bill in the payment screen, then reversed with a reason.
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

test("supplier advance: adjust against a later bill, then reverse", async ({ page }) => {
  const code = `SA${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Supplier advance");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requirePaymentApproval: false, requirePurchaseApproval: false });
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const sup = await call("POST", "/suppliers", { code: "ADVSUP", name: "Advance supplier", stateCode: "33", paymentTermsDays: 30 });
  const pay = await call("POST", "/supplier-payments", { branchId, supplierId: sup.id, paymentDate: "2026-05-01", paidFromAccountId: acc("1121"), amount: 10000,
    mode: "BankTransfer", reference: "ADV-1" });
  expect((await call("POST", `/supplier-payments/${pay.id}/submit`)).status).toBe("Posted");
  const bill = await call("POST", "/supplier-invoices", { branchId, supplierId: sup.id, supplierInvoiceNumber: "ADV-B1", invoiceDate: "2026-05-10", postingDate: "2026-05-10",
    lines: [{ accountId: acc("5200"), description: "Tooling", quantity: 1, rate: 5000, gstRate: 0 }] });
  await call("POST", `/supplier-invoices/${bill.id}/post`);

  await page.goto(`/c/${companyId}/supplier-payments/${pay.id}`);
  const card = page.getByLabel("Advance adjustments");
  await expect(card).toContainText(/Advance left \S*10,000\.00/);
  await card.getByLabel("Bill to adjust").selectOption(bill.id);
  await expect(card.getByLabel("Adjust amount")).toHaveValue("5000");
  await card.getByLabel("Adjustment date").fill("2026-05-12");
  await card.getByLabel("Adjustment note").fill("Against PO advance");
  await card.getByRole("button", { name: "Adjust advance" }).click();
  await expect(card.getByText("Advance adjusted against the bill.")).toBeVisible();
  await expect(card).toContainText(/Advance left \S*5,000\.00/);
  await expect(card.getByRole("row", { name: /ADV-B1/ })).toContainText("Active");
  expect((await call("GET", `/supplier-invoices/${bill.id}`)).outstanding).toBe(0);
  if (shots) await page.screenshot({ path: `${shots}/supplier-advance.png`, fullPage: true });

  await card.getByRole("row", { name: /ADV-B1/ }).getByRole("button", { name: "Reverse" }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel("Reason").fill("Adjusted against the wrong bill");
  await dialog.getByRole("button", { name: "Reverse" }).click();
  await expect(card.getByText(/Adjustment reversed/)).toBeVisible();
  await expect(card).toContainText(/Advance left \S*10,000\.00/);
  await expect(card.getByRole("row", { name: /ADV-B1/ })).toContainText("Reversed");
  expect((await call("GET", `/supplier-invoices/${bill.id}`)).outstanding).toBe(5000);
});
