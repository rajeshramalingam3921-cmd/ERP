import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Ph3-B through the menu: CRM contacts and follow-ups, HIRA controls rule, safety-training gaps, dispatch board and freight cost.
// Allocation limits, second-person approvals and the freight arithmetic are checked against the API in Phase3BTests.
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
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
  return page.url().match(/\/c\/([0-9a-f-]{36})/)![1];
}

async function apiClient(request: APIRequestContext, companyId: string) {
  const login = await request.post("/api/v1/auth/login", { data: { email, password } });
  expect(login.ok(), await login.text()).toBeTruthy();
  const token = (await login.json()).accessToken as string;
  const base = `/api/v1/companies/${companyId}`;
  return async (method: "GET" | "POST" | "PUT", path: string, data?: unknown) => {
    const r = await request.fetch(`${base}${path}`, { method, data, headers: { authorization: `Bearer ${token}` } });
    expect(r.ok(), `${method} ${path}: ${r.status()} ${await r.text()}`).toBeTruthy();
    return r.json();
  };
}

test("CRM accounts, HIRA, safety training, dispatch board and freight cost", async ({ page }) => {
  const code = `P3B${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "Ph3B Works");
  const call = await apiClient(page.request, companyId);
  await call("POST", "/customers", { code: "ACME", name: "Acme Pumps", stateCode: "33", paymentTermsDays: 30 });

  // 13 CRM: add a contact, log a call with a follow-up, close it with an outcome.
  await nav(page, "Accounts & contacts").click();
  await expect(page.getByRole("heading", { name: "Accounts & contacts" })).toBeVisible();
  await page.getByTestId("crm-accounts").getByRole("row", { name: /Acme Pumps/ }).getByRole("button", { name: "Open" }).click();
  await page.getByRole("button", { name: "Add contact" }).click();
  await page.getByLabel("Contact name").fill("Priya Raman");
  await page.getByLabel("Designation").fill("Purchase head");
  await page.getByRole("dialog").getByLabel("Primary contact").check();
  await page.getByRole("button", { name: "Save contact" }).click();
  await expect(page.getByTestId("crm-contacts").getByRole("row", { name: /Priya Raman/ })).toContainText("Primary");
  await page.getByRole("button", { name: "Log activity" }).click();
  await page.getByLabel("Activity contact").selectOption({ label: "Priya Raman" });
  await page.getByLabel("Subject").fill("Quote follow-up call");
  const tomorrow = new Date(Date.now() + 86_400_000).toISOString().slice(0, 10);
  await page.getByLabel("Follow up on").fill(tomorrow);
  await page.getByRole("button", { name: "Save activity" }).click();
  const actRow = page.getByTestId("crm-activities").getByRole("row", { name: /Quote follow-up call/ });
  await expect(actRow).toContainText("Priya Raman");
  if (shots) await page.screenshot({ path: `${shots}/crm-account.png`, fullPage: true });
  await page.keyboard.press("Escape");
  await page.getByRole("tab", { name: "Open follow-ups" }).click();
  const fu = page.getByTestId("crm-activities").getByRole("row", { name: /Quote follow-up call/ });
  await fu.getByRole("button", { name: "Mark done" }).click();
  await fu.getByLabel("Outcome").fill("PO promised");
  await fu.getByRole("button", { name: "Done" }).click();
  await expect(page.getByText("No open follow-ups.")).toBeVisible();

  // 16 HIRA: a very high hazard cannot be submitted without controls that bring it down.
  await nav(page, "Risk assessment (HIRA)").click();
  await page.getByRole("button", { name: "New assessment" }).click();
  await page.getByLabel("Activity", { exact: true }).fill("Press shop operation");
  await page.getByLabel("Hazard 1").fill("Hand caught in press");
  await page.getByLabel("Likelihood 1", { exact: true }).selectOption("4");
  await page.getByLabel("Severity 1", { exact: true }).selectOption("5");
  await expect(page.getByTestId("hira-lines")).toContainText("20 · Very high");
  await page.getByRole("button", { name: "Save draft" }).click();
  await page.getByRole("button", { name: "Submit for approval" }).click();
  await expect(page.getByText(/is rated 20: add the additional controls/)).toBeVisible();
  await page.getByRole("button", { name: "Edit" }).click();
  await page.getByLabel("Additional controls 1").fill("Light curtain and two-hand control");
  await page.getByLabel("Residual likelihood 1").selectOption("1");
  await page.getByLabel("Residual severity 1").selectOption("5");
  await page.getByRole("button", { name: "Save draft" }).click();
  await page.getByRole("button", { name: "Submit for approval" }).click();
  await expect(page.getByRole("dialog")).toContainText("Approve");
  if (shots) await page.screenshot({ path: `${shots}/hira.png`, fullPage: true });
  await page.keyboard.press("Escape");
  await expect(page.getByTestId("hira-list").getByRole("row", { name: /Press shop operation/ })).toContainText("Submitted");

  // 16 Safety training: a safety course with nobody trained shows every active employee as a gap.
  await call("POST", "/employees", { branchId: (await call("GET", "/branches"))[0].id, code: "W1", name: "Worker One", employmentType: "Permanent", dateOfJoining: "2025-01-01" });
  await call("POST", "/workforce/courses", { code: "FIRE", name: "Fire safety", validityMonths: 12, isActive: true, isSafety: true });
  await nav(page, "Safety training").click();
  await expect(page.getByTestId("safety-courses").getByRole("row", { name: /Fire safety/ })).toContainText("0%");
  await expect(page.getByTestId("safety-gaps").getByRole("row", { name: /Worker One/ })).toContainText("Not trained");

  // 17 Dispatch board and freight cost on a new company: honest empty states.
  await nav(page, "Dispatch planning").click();
  await expect(page.getByText("Nothing waiting.")).toBeVisible();
  await expect(page.getByText("No open trips.")).toBeVisible();
  await nav(page, "Freight & transport cost").click();
  await expect(page.getByText("No shipments in this period.")).toBeVisible();
  await expect(page.getByTestId("freight-totals")).toContainText("₹0.00");
});
