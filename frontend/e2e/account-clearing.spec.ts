import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.14: open-item reconciliation of a balance-sheet ledger.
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
test("account open-item reconciliation", async ({ page }) => {
  const code = `GC${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Account clearing");
  const call = await apiClient(page.request, companyId);
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  const post = async (journalDate: string, reference: string, dr: string, cr: string, amount: number) => {
    const j = await call("POST", "/journals", { branchId, journalDate, narration: `Entry ${reference}`, reference, type: "Manual",
      lines: [{ accountId: acc(dr), debit: amount, credit: 0 }, { accountId: acc(cr), debit: 0, credit: amount }] });
    await call("POST", `/journals/${j.id}/post`);
  };
  await post("2026-04-05", "ADV-1", "1150", "1110", 5000);
  await post("2026-04-25", "ADV-1", "5600", "1150", 5000);
  await post("2026-05-03", "X1", "1150", "1110", 1200);
  await post("2026-05-09", "X2", "1110", "1150", 1200);
  await post("2026-06-01", "ADV-2", "1150", "1110", 800);

  await page.goto(`/c/${companyId}/account-clearing`);
  await page.getByLabel("Account").selectOption({ label: "1150 · Advances and Prepayments" });
  await page.getByLabel("As of").fill("2026-06-30");
  await expect(page.getByTestId("open-count")).toHaveText("5");
  await expect(page.getByTestId("balance")).toContainText("800.00");

  // The same-reference pair is suggested; clear it from the suggestion.
  await page.getByTestId("suggestions").getByRole("row", { name: /ADV-1/ }).getByRole("button", { name: "Clear" }).click();
  await expect(page.getByText("Items cleared.")).toBeVisible();
  await expect(page.getByTestId("open-count")).toHaveText("3");

  // Pick the 1,200 pair by hand.
  const rows = page.getByTestId("open-items").getByRole("row");
  await rows.filter({ hasText: "X1" }).getByRole("checkbox").check();
  await expect(page.getByRole("button", { name: "Clear selected" })).toBeDisabled();
  await rows.filter({ hasText: "X2" }).getByRole("checkbox").check();
  await expect(page.getByTestId("selected-net")).toContainText("0.00");
  await page.getByLabel("Notes").fill("Refunded");
  await page.getByRole("button", { name: "Clear selected" }).click();
  await expect(page.getByTestId("open-count")).toHaveText("1");
  await expect(page.getByTestId("open-items")).toContainText("ADV-2");
  if (shots) await page.screenshot({ path: `${shots}/account-clearing.png`, fullPage: true });

  // Undo the manual clearing with a reason.
  await page.getByTestId("clearings").getByRole("row", { name: /Refunded/ }).getByRole("button", { name: "Undo…" }).click();
  await page.getByLabel("Reason for undoing").fill("Wrong pair");
  await page.getByRole("button", { name: "Undo", exact: true }).click();
  await expect(page.getByText("Clearing undone")).toBeVisible();
  await expect(page.getByTestId("open-count")).toHaveText("3");
});
