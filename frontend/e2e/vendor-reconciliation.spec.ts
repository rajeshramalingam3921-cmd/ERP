import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.12: supplier statement reconciliation — paste a statement, see matches and the explained difference, complete.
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
    return r.status() === 204 ? null : r.json();
  };
}
test("supplier statement reconciliation", async ({ page }) => {
  const code = `VR${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Supplier recon");
  const call = await apiClient(page.request, companyId);
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const sup = await call("POST", "/suppliers", { code: "RECSUP", name: "Recon Supplier", stateCode: "33", paymentTermsDays: 30 });
  for (const [no, d] of [["INV/0002", "2026-05-05"], ["INV/0003", "2026-05-10"]]) {
    const b = await call("POST", "/supplier-invoices", { branchId, supplierId: sup.id, supplierInvoiceNumber: no, invoiceDate: d, postingDate: d,
      lines: [{ accountId: acc("5200"), description: "Work", quantity: 1, rate: 1180, gstRate: 0 }] });
    await call("POST", `/supplier-invoices/${b.id}/post`);
  }

  await page.goto(`/c/${companyId}/vendor-reconciliations`);
  await page.getByLabel("Supplier", { exact: true }).selectOption({ label: "RECSUP · Recon Supplier (state 33)" });
  await page.getByLabel("From", { exact: true }).fill("2026-05-01");
  await page.getByLabel("To", { exact: true }).fill("2026-05-31");
  await page.getByLabel("Closing balance per statement").fill("2860");
  await page.getByLabel("Statement rows").fill("Date,Ref,Description,Debit,Credit\n05/05/2026,INV-0002,Invoice,1180,\n10/05/2026,INV-0003,Invoice,1180,\n25/05/2026,INV-0004,Invoice,500,");
  await page.getByRole("button", { name: "Reconcile" }).click();
  await expect(page.getByTestId("statement-lines")).toContainText("Not in our books");
  await expect(page.getByTestId("difference")).toContainText("500");
  await expect(page.getByTestId("unexplained")).toHaveText(/^₹?\s?0(\.00)?$/);
  await page.getByRole("button", { name: "Complete" }).click();
  await expect(page.getByText("Reconciliation completed.")).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/vendor-reconciliation.png`, fullPage: true });
});
