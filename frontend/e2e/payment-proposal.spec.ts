import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.2: payment proposal from the due list, approved as a batch and executed into posted supplier payments.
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
test("payment proposal: pick due bills, approve, execute into one payment per supplier", async ({ page }) => {
  const code = `PP${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Payment proposal");
  const call = await apiClient(page.request, companyId);
  const company = await call("GET", "");
  await call("PUT", "", { ...company, requirePaymentApproval: false, requirePurchaseApproval: false });
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const supA = await call("POST", "/suppliers", { code: "PPA", name: "Alpha Castings", stateCode: "33", paymentTermsDays: 30 });
  const supB = await call("POST", "/suppliers", { code: "PPB", name: "Beta Tools", stateCode: "33", paymentTermsDays: 0 });
  const bill = async (supplierId: string, no: string, d: string, rate: number) => {
    const b = await call("POST", "/supplier-invoices", { branchId, supplierId, supplierInvoiceNumber: no, invoiceDate: d, postingDate: d,
      lines: [{ accountId: acc("5200"), description: "Work", quantity: 1, rate, gstRate: 0 }] });
    await call("POST", `/supplier-invoices/${b.id}/post`);
    return b.id as string;
  };
  const a1 = await bill(supA.id, "PA-1", "2026-05-01", 4000);
  const a2 = await bill(supA.id, "PA-2", "2026-05-05", 1000);
  const b1 = await bill(supB.id, "PB-1", "2026-05-10", 2500);
  await bill(supB.id, "PB-LATER", "2026-12-15", 999); // not due by the cut-off

  await page.goto(`/c/${companyId}/payment-proposals/new`);
  await page.getByLabel("Bills due on or before").fill("2026-06-30");
  const due = page.getByTestId("due-bills");
  await expect(due.getByRole("row")).toHaveCount(5); // header + 3 bills + footer
  await expect(due).not.toContainText("PB-LATER");
  await expect(page.getByTestId("proposal-total")).toHaveText("7,500.00");
  await page.getByLabel("Pay PA-2").uncheck();
  await page.getByLabel("Amount for PA-1").fill("3000");
  await expect(page.getByTestId("proposal-total")).toHaveText("5,500.00");
  await page.getByRole("button", { name: "Create proposal" }).click();
  await expect(page.getByRole("heading", { name: /^PP/ })).toBeVisible();
  await expect(page.getByTestId("proposal-lines").getByRole("row")).toHaveCount(3);

  await page.getByRole("button", { name: "Approve" }).click();
  await expect(page.getByText("Approved; ready to pay.")).toBeVisible();
  await page.getByRole("button", { name: "Execute payments" }).click();
  await expect(page.getByText("Paid: 2 supplier payment(s) posted.")).toBeVisible();
  await expect(page.getByTestId("proposal-lines").getByRole("link", { name: /^PV/ })).toHaveCount(2);
  if (shots) await page.screenshot({ path: `${shots}/payment-proposal.png`, fullPage: true });

  expect((await call("GET", `/supplier-invoices/${a1}`)).outstanding).toBe(1000);
  expect((await call("GET", `/supplier-invoices/${a2}`)).outstanding).toBe(1000);
  expect((await call("GET", `/supplier-invoices/${b1}`)).outstanding).toBe(0);
  const pays = (await call("GET", `/supplier-payments?supplierId=${supA.id}`)).items;
  expect(pays).toHaveLength(1);
  expect(pays[0].status).toBe("Posted");
  expect(pays[0].amount).toBe(3000);
  // Clicking execute again (e.g. a retry) does not pay twice.
  await call("POST", `/payment-proposals/${page.url().split("/").pop()}/execute`);
  expect((await call("GET", `/supplier-payments?supplierId=${supA.id}`)).items).toHaveLength(1);
});
