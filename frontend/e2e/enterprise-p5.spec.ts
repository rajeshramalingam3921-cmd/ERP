import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Phase 5 enterprise upgrade: workforce, project WBS, supply chain, PLM, transport and service contracts.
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


const todayIso = () => new Date().toISOString().slice(0, 10);

test("workforce: shift roster, WBS, timesheet booking, training", async ({ page }) => {
  const code = `WF${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E Workforce");
  const call = await apiClient(page.request, companyId);
  const branch = (await call("GET", "/branches"))[0].id;
  const emp = await call("POST", "/employees", { branchId: branch, code: "E1", name: "Kavya S", employmentType: "Permanent", dateOfJoining: "2025-01-01" });
  const proj = await call("POST", "/projects", { code: "PLANT-1", name: "Plant extension", status: "Active", startDate: "2025-04-01" });
  const dlg = page.getByRole("dialog");

  // Shift and assignment.
  await page.goto(`/c/${companyId}/shifts`);
  await page.getByRole("button", { name: "New shift" }).click();
  await dlg.getByRole("textbox", { name: /^Code/ }).fill("N");
  await dlg.getByRole("textbox", { name: /^Name/ }).fill("Night");
  await dlg.getByLabel("Starts").fill("22:00");
  await dlg.getByLabel(/^Ends/).fill("06:00");
  await dlg.getByLabel("Break (minutes)").fill("30");
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Shift saved.")).toBeVisible();
  await expect(page.getByRole("row", { name: /Night/ }).locator(".badge", { hasText: "Overnight" })).toBeVisible();
  await page.getByRole("button", { name: "Assign shift" }).click();
  await dlg.getByRole("button", { name: "Assign" }).click();
  await expect(page.getByText("Shift assigned.")).toBeVisible();
  await expect(page.getByRole("row", { name: /Kavya S/ }).getByText("N", { exact: true })).toBeVisible();

  // WBS through the projects page.
  await page.goto(`/c/${companyId}/projects`);
  await page.getByRole("row", { name: /PLANT-1/ }).getByRole("link", { name: "WBS" }).click();
  await page.getByRole("button", { name: "Add element" }).click();
  await dlg.getByRole("textbox", { name: /^Code/ }).fill("1.0");
  await dlg.getByRole("textbox", { name: /^Name/ }).fill("Design");
  await dlg.getByLabel("Budget hours").fill("40");
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("WBS element saved.")).toBeVisible();

  // Timesheet: 6 h on the design WBS, submitted. The same person cannot approve it.
  await page.goto(`/c/${companyId}/timesheets`);
  await page.getByRole("button", { name: "Enter timesheet" }).click();
  await dlg.getByLabel("Project 1").selectOption(proj.id);
  await dlg.getByLabel("WBS 1").selectOption({ label: "1.0 · Design" });
  await dlg.getByLabel("Hours 1").fill("6");
  await dlg.getByRole("button", { name: "Save and submit" }).click();
  await expect(page.getByText("Timesheet submitted.")).toBeVisible();
  const row = page.getByRole("row", { name: /Kavya S/ });
  await expect(row.locator(".badge", { hasText: "Submitted" })).toBeVisible();
  await row.getByRole("button", { name: "Approve" }).click();
  await expect(page.getByText("Someone other than the person who submitted it must decide.")).toBeVisible();
  await page.goto(`/c/${companyId}/projects/${proj.id}/wbs`);
  await expect(page.locator(".stat", { hasText: "Hours awaiting approval" }).getByText("6")).toBeVisible();

  // Training with a 12-month validity, recorded 11 months and 20 days ago: expiring soon.
  await page.goto(`/c/${companyId}/training`);
  await page.getByRole("button", { name: "New course" }).click();
  await dlg.getByRole("textbox", { name: /^Code/ }).fill("FORK");
  await dlg.getByRole("textbox", { name: /^Name/ }).fill("Forklift operation");
  await dlg.getByLabel(/Valid for/).fill("12");
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Course saved.")).toBeVisible();
  await page.goto(`/c/${companyId}/employees/${emp.id}`);
  await page.getByRole("tab", { name: "Training" }).click();
  await page.getByRole("button", { name: "Record training" }).click();
  const d = new Date(`${todayIso()}T00:00:00Z`); d.setUTCMonth(d.getUTCMonth() - 12); d.setUTCDate(d.getUTCDate() + 20);
  await dlg.getByLabel("Completed on").fill(d.toISOString().slice(0, 10));
  await dlg.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Training recorded.", { exact: true })).toBeVisible();
  await page.goto(`/c/${companyId}/training`);
  await expect(page.getByRole("row", { name: /Kavya S/ }).locator(".badge", { hasText: "Expiring" })).toBeVisible();
});
