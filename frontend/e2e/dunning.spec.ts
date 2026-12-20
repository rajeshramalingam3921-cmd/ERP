import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.3: dunning run issues an escalating reminder; a promise to pay is logged and holds the customer back.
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
test("collections: issue a reminder, print the letter, log a promise to pay", async ({ page }) => {
  const code = `DN${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Dunning");
  const call = await apiClient(page.request, companyId);
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const cust = await call("POST", "/customers", { code: "SLOWPAY", name: "Slow Payer Industries", stateCode: "33", paymentTermsDays: 30 });
  const inv = await call("POST", "/sales-invoices", { branchId, customerId: cust.id, invoiceDate: "2026-05-01",
    lines: [{ accountId: acc("4200"), description: "Machining", hsnCode: "998311", quantity: 1, uom: "nos", rate: 10000, discountPercent: 0, gstRate: 18 }] });
  const posted = await call("POST", `/sales-invoices/${inv.id}/post`);

  await page.goto(`/c/${companyId}/collections`);
  await expect(page.getByRole("heading", { name: "Collections and dunning" })).toBeVisible();
  const row = page.getByTestId("dunning-candidates").getByRole("row", { name: /Slow Payer Industries/ });
  await expect(row).toContainText("11,800.00");
  await expect(row).toContainText("Friendly reminder");
  await row.getByLabel("Remind Slow Payer Industries").check();
  await page.getByRole("button", { name: "Issue reminders (1)" }).click();
  await expect(page.getByText(/1 reminder\(s\) issued/)).toBeVisible();
  // Reminded today: held back until the interval passes.
  await expect(row).toContainText(/Reminded on/);
  await expect(row.getByLabel("Remind Slow Payer Industries")).toBeDisabled();

  await page.getByRole("link", { name: /^RM/ }).first().click();
  const letter = page.getByTestId("dunning-letter");
  await expect(letter).toContainText("Slow Payer Industries");
  await expect(letter).toContainText("Subject: Friendly reminder");
  await expect(letter).toContainText(posted.number);
  if (shots) await page.screenshot({ path: `${shots}/dunning-letter.png`, fullPage: true });

  await page.goto(`/c/${companyId}/collections/customers/${cust.id}`);
  await page.getByLabel("Type").selectOption("Promise");
  await page.getByLabel("Promised date").fill("2099-01-31");
  await page.getByLabel("Promised amount").fill("11800");
  await page.getByLabel("What happened").fill("Accounts head promised payment after audit");
  await page.getByRole("button", { name: "Save note" }).click();
  const log = page.getByTestId("collection-notes");
  await expect(log).toContainText("Accounts head promised payment after audit");
  await expect(log).toContainText("11,800.00 by");
});
