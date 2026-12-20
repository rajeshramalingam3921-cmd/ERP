import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// P2.11: PF ECR and ESI files — map components, preview an approved payroll, download the ECR text.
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
test("PF ECR and ESI returns", async ({ page, playwright, baseURL }) => {
  const code = `PF${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E PF ESI");
  const call = await apiClient(page.request, companyId);
  const accounts = await call("GET", "/accounts");
  const acc = (c: string) => accounts.find((a: { code: string }) => a.code === c).id;
  const branchId = (await call("GET", "/branches"))[0].id;
  await call("PUT", "/payroll-settings", { salaryPayableAccountId: acc("2140"), employeeAdvanceAccountId: acc("1150") });
  const comp = (c: string, kind: string, calc: string, bases?: string[], rate?: number) => call("POST", "/pay-components", {
    code: c, name: c, kind, calculation: calc, prorate: true, roundToRupee: true, displayOrder: 0, isActive: true,
    expenseAccountId: kind === "Deduction" ? null : acc("5300"), payableAccountId: kind === "Earning" ? null : acc("2150"),
    baseComponentIds: bases, rates: rate ? [{ effectiveFrom: "2026-04-01", rate }] : undefined });
  const basic = await comp("BASIC", "Earning", "Fixed");
  const pf = await comp("PF", "Deduction", "PercentOfBase", [basic.id], 12);
  const esi = await comp("ESI", "Deduction", "PercentOfBase", [basic.id], 1);
  const emp = await call("POST", "/employees", { branchId, code: "W1", name: "Worker One", employmentType: "Permanent", dateOfJoining: "2026-04-01",
    personal: { uan: "100000000011", esiNumber: "1234500001" } });
  await call("POST", `/employees/${emp.id}/salary`, { effectiveFrom: "2026-06-01", lines: [{ componentId: basic.id, amount: 18000 }, { componentId: pf.id, amount: null }, { componentId: esi.id, amount: null }] });
  await call("POST", "/attendance/months/2026-06-01/lock");
  const run = await call("POST", "/payroll-runs", { month: "2026-06-01" });
  await call("POST", `/payroll-runs/${run.id}/submit`);
  // Approval needs a second person.
  const roles = await call("GET", "/roles");
  const apprEmail = `pa-${code.toLowerCase()}@e2e.vornlo.test`;
  await call("POST", "/users", { email: apprEmail, fullName: "Payroll Approver", initialPassword: "E2e-Approver-Pass-1!", roles: [{ roleId: roles.find((r: { name: string }) => r.name === "Payroll approver").id }] });
  const ctx = await playwright.request.newContext({ baseURL });
  const appr = await apiClient(ctx, companyId, apprEmail, "E2e-Approver-Pass-1!");
  await appr("POST", `/payroll-runs/${run.id}/approve`);
  await ctx.dispose();

  await page.goto(`/c/${companyId}/statutory-returns`);
  await page.getByLabel("PF wages: BASIC").check();
  await page.getByLabel("Employee PF").selectOption({ label: "PF · PF" });
  await page.getByLabel("Employee ESI").selectOption({ label: "ESI · ESI" });
  await page.getByRole("button", { name: "Save mapping" }).click();
  await expect(page.getByText("Mapping saved.")).toBeVisible();
  await expect(page.getByTestId("ecr-rows")).toContainText("100000000011");
  await expect(page.getByTestId("ecr-rows")).toContainText("2,160");
  await expect(page.getByTestId("esi-rows")).toContainText("1234500001");
  const [file] = await Promise.all([page.waitForEvent("download"), page.getByRole("button", { name: "Download ECR (.txt)" }).click()]);
  expect(file.suggestedFilename()).toBe("ECR_202606.txt");
  if (shots) await page.screenshot({ path: `${shots}/statutory-returns.png`, fullPage: true });
});
