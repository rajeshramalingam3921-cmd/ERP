import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// EHS: incident → investigation → action → close; permit to work approved by a second person; inspection; environmental exceedance; overview.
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

test("EHS incidents, permits, inspections and environmental monitoring", async ({ page, playwright, baseURL }) => {
  const code = `EH${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "E2E EHS");
  const call = await apiClient(page.request, companyId);
  const branchId = (await call("GET", "/branches"))[0].id;
  await call("POST", "/employees", { branchId, code: "E1", name: "Arun K", employmentType: "Permanent", dateOfJoining: "2026-04-01" });
  await call("POST", "/maintenance/equipment", { code: "BOILER", name: "Boiler 1", branchId, criticality: "High" });

  // The module appears in the menu.
  await page.goto(`/c/${companyId}/modules`);
  await expect(page.getByText("EHS (Health & Safety)").first()).toBeVisible();

  // Report an injury, investigate, act, close.
  await page.goto(`/c/${companyId}/ehs/incidents`);
  await page.getByRole("button", { name: "Report an incident" }).click();
  await page.getByLabel("Type").selectOption("Injury");
  await page.getByLabel("Severity").selectOption("Major");
  await page.getByLabel("Title").fill("Hand caught at press guard");
  await page.getByLabel("What happened").fill("Operator reached past the guard while the press was running");
  await page.getByLabel("Employee").selectOption({ label: "E1 · Arun K" });
  await page.getByLabel("Nature of injury").fill("Laceration");
  await page.getByText("Off work at least one shift after the day").click();
  await page.getByLabel("Lost days").fill("2");
  await page.getByRole("button", { name: "Report", exact: true }).click();
  await expect(page.getByRole("heading", { name: /^Incident INC/ })).toBeVisible();
  await expect(page.getByTestId("incident-details")).toContainText("Arun K");
  await expect(page.getByTestId("incident-details")).toContainText("lost time, 2 day(s)");
  await page.getByLabel("Root cause").fill("Guard interlock bypassed with a wire link");
  await page.getByRole("button", { name: "Start investigation" }).click();
  await expect(page.getByText("Root cause recorded.")).toBeVisible();
  await expect(page.getByText("Under investigation", { exact: true })).toBeVisible();
  await page.getByLabel("Action", { exact: true }).fill("Remove link, repair interlock, retrain operators");
  await page.getByLabel("Owner").fill("Maintenance lead");
  await page.getByRole("button", { name: "Add action" }).click();
  await expect(page.getByTestId("ehs-actions")).toContainText("Remove link");
  await page.getByRole("button", { name: "Close incident" }).click();
  await expect(page.getByText(/Finish or cancel every corrective action/)).toBeVisible();
  await page.getByTestId("ehs-actions").getByRole("button", { name: "Done…" }).click();
  await page.getByLabel("What was done").fill("Interlock repaired, 12 operators retrained");
  await page.getByRole("button", { name: "Mark done" }).click();
  await expect(page.getByTestId("ehs-actions")).toContainText("Interlock repaired");
  await page.getByLabel("Closing note").fill("Verified on site");
  await page.getByRole("button", { name: "Close incident" }).click();
  await expect(page.getByText("Incident closed.")).toBeVisible();
  await expect(page.getByText("Closed", { exact: true }).first()).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/ehs-incident.png`, fullPage: true });

  // The report builder offers exactly the statuses an incident can have, and finds the incident by its status.
  await page.goto(`/c/${companyId}/reports/builder`);
  await page.getByLabel("Data source").selectOption("ehs-incidents");
  const status = page.getByRole("combobox", { name: "Status", exact: true });
  await expect(status.locator("option")).toHaveText(["All statuses", "Reported", "Under investigation", "Closed", "Cancelled"]);
  await status.selectOption("Closed");
  await expect(page.getByRole("cell", { name: /^INC\/HO\// })).toBeVisible();
  await status.selectOption("Cancelled");
  await expect(page.getByText("No matching records found.")).toBeVisible();

  // Permit to work: drafted and requested by the administrator, approved by a second person.
  await page.goto(`/c/${companyId}/ehs/permits`);
  await page.getByRole("button", { name: "New permit" }).click();
  await page.getByLabel("Location").fill("Boiler house");
  await page.getByLabel("Equipment").selectOption({ label: "BOILER · Boiler 1" });
  await page.getByLabel("Work to be done").fill("Weld repair on feed line");
  // Hot work needs hazards and precautions before the draft can be saved.
  await expect(page.getByRole("button", { name: "Save draft" })).toBeDisabled();
  await page.getByLabel("Hazards").fill("Fire, burns, fumes");
  await page.getByLabel("Precautions").fill("Fire watch, extinguisher, gas test 0% LEL");
  await page.getByRole("button", { name: "Save draft" }).click();
  await expect(page.getByRole("heading", { name: "Permit (draft)" })).toBeVisible();
  const permitUrl = page.url();
  await page.getByRole("button", { name: "Request approval" }).click();
  await expect(page.getByRole("heading", { name: /^Permit PTW/ })).toBeVisible();
  await expect(page.getByText("You requested this permit, so someone else must approve it.")).toBeVisible();
  const permitId = permitUrl.split("/").pop()!;
  const managerEmail = `ehs-${code.toLowerCase()}@e2e.vornlo.test`;
  const roles = await call("GET", "/roles");
  await call("POST", "/users", { email: managerEmail, fullName: "EHS Manager", initialPassword: "E2e-Ehs-Manager-1!", roles: [{ roleId: roles.find((r: { name: string }) => r.name === "EHS manager").id }] });
  const ctx = await playwright.request.newContext({ baseURL });
  const manager = await apiClient(ctx, companyId, managerEmail, "E2e-Ehs-Manager-1!");
  await manager("POST", `/ehs/permits/${permitId}/approve`, { note: "Gas test done" });
  await ctx.dispose();
  await page.reload();
  await expect(page.getByText("Active", { exact: true })).toBeVisible();
  await page.getByLabel("Closure note").fill("Work complete, area checked after 30 minutes");
  await page.getByRole("button", { name: "Close permit" }).click();
  await expect(page.getByText("Permit closed.")).toBeVisible();

  // Safety inspection against a checklist: a failed line raises an action.
  await page.goto(`/c/${companyId}/ehs/inspections`);
  await page.getByRole("tab", { name: "Checklists" }).click();
  await page.getByRole("button", { name: "New checklist" }).click();
  await page.getByLabel("Checklist code").fill("FIRE");
  await page.getByLabel("Checklist name").fill("Monthly fire safety");
  await page.getByLabel("Checklist items").fill("Extinguishers charged\nExits clear");
  await page.getByRole("button", { name: "Save checklist" }).click();
  await expect(page.getByTestId("checklists")).toContainText("Monthly fire safety");
  await page.getByRole("tab", { name: "Inspections" }).click();
  await page.getByLabel("Checklist").selectOption({ label: "FIRE · Monthly fire safety" });
  await page.getByLabel("Area").fill("Stores");
  await page.getByRole("button", { name: "Start inspection" }).click();
  await expect(page.getByRole("heading", { name: /^Inspection SIN/ })).toBeVisible();
  expect((await page.getByLabel("Line 1 Pass").boundingBox())!.height).toBeLessThan(20);
  await page.getByLabel("Line 1 Pass").check();
  await page.getByLabel("Line 2 Fail").check();
  await page.getByLabel("Line 2 remarks").fill("Pallets blocking exit B");
  await page.getByRole("button", { name: "Complete inspection" }).click();
  await expect(page.getByText("Inspection completed.")).toBeVisible();
  await expect(page.getByText("Score 50%")).toBeVisible();
  await expect(page.getByTestId("inspection-items")).toContainText("Action raised");

  // Environmental reading above its limit is an exceedance.
  await page.goto(`/c/${companyId}/ehs/environment`);
  await expect(page.getByText("Readings are entered by hand.")).toBeVisible();
  await page.getByRole("button", { name: "New parameter" }).click();
  await page.getByLabel("Parameter code").fill("ETP-PH");
  await page.getByLabel("Parameter name").fill("ETP outlet pH");
  await page.getByLabel("Unit").fill("pH");
  await page.getByLabel("Lower limit").fill("6.5");
  await page.getByLabel("Upper limit").fill("8.5");
  await page.getByRole("button", { name: "Save parameter" }).click();
  await expect(page.getByTestId("env-parameters")).toContainText("6.5 – 8.5 pH");
  await page.getByLabel("Parameter", { exact: true }).selectOption({ label: "ETP-PH · ETP outlet pH (pH)" });
  await page.getByLabel("Value").fill("9.1");
  await page.getByLabel("Reference").fill("Lab 102");
  await page.getByRole("button", { name: "Record reading" }).click();
  await expect(page.getByTestId("env-readings")).toContainText("Exceeded");
  await page.getByTestId("env-readings").getByRole("button", { name: "Raise action…" }).click();
  await page.getByLabel("Action", { exact: true }).fill("Check dosing pump");
  await page.getByRole("button", { name: "Raise action", exact: true }).click();
  await expect(page.getByTestId("env-readings")).toContainText("Action raised");

  // Overview: rates only with hours worked.
  await page.goto(`/c/${companyId}/ehs`);
  const summary = page.getByTestId("ehs-summary");
  await expect(summary).toContainText("Lost-time injuries1");
  await expect(page.getByText("Frequency rates are shown only when you enter the hours worked")).toBeVisible();
  await page.getByLabel("Hours worked").fill("200000");
  await expect(summary).toContainText("LTIFR (per million hours)5");
  if (shots) await page.screenshot({ path: `${shots}/ehs-overview.png`, fullPage: true });
});
