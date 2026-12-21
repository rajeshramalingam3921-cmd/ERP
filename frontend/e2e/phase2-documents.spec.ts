import { expect, test, type Page } from "@playwright/test";

// 5.2 Sales enquiries, 8.9 Complaints and 9.2 Maintenance requests through the numbered menu. Quoting an enquiry, raising an NCR from a
// complaint and the permission rules are covered against the API in Phase2DocumentTests.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `PD${Date.now().toString(36).toUpperCase()}`;
const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });

test("sales enquiry, complaint and maintenance request", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`Docs Works ${code}`);
  await page.getByRole("button", { name: "Create company" }).click();
  await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();

  // 5.2: a prospect's enquiry, then closed as lost with a reason.
  await nav(page, "Sales enquiries").click();
  await expect(page.getByRole("heading", { name: "Sales Enquiries" })).toBeVisible();
  await expect(page.getByText("No enquiries.")).toBeVisible();
  await page.getByRole("button", { name: "New enquiry" }).click();
  const form = page.getByRole("dialog");
  await form.getByLabel("Prospect", { exact: true }).check();
  await form.getByLabel("Prospect name").fill("Lakeview Pumps");
  await form.getByLabel("Subject").fill("Pump sets for new plant");
  await form.getByLabel("Line 1 description").fill("Centrifugal pump 5 HP");
  await form.getByLabel("Line 1 quantity").fill("4");
  await form.getByRole("button", { name: "Save enquiry" }).click();
  const row = page.getByRole("row", { name: /Lakeview Pumps/ });
  await expect(row).toContainText("Open");
  if (shots) await page.screenshot({ path: `${shots}/sales-enquiries.png`, fullPage: true });
  await row.click();
  await expect(page.getByRole("button", { name: "Prepare quotation" })).toBeVisible();
  await page.getByRole("button", { name: "Mark lost" }).click();
  await page.getByRole("dialog").getByRole("button", { name: "Mark lost" }).click();
  await expect(page.getByText("Give the reason.")).toBeVisible();
  await page.getByLabel("Reason").fill("Bought from a competitor");
  await page.getByRole("dialog").getByRole("button", { name: "Mark lost" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByText("No enquiries.")).toBeVisible();
  await page.getByLabel("Status").selectOption("");
  await expect(page.getByRole("row", { name: /Lakeview Pumps/ })).toContainText("Lost");

  // An existing customer's enquiry becomes a draft quotation with the enquiry's lines and target rate.
  await nav(page, "Customers").click();
  await page.getByRole("button", { name: "New customer" }).click();
  await page.getByRole("textbox", { name: "Code", exact: true }).fill("ACMEW");
  await page.getByLabel("Name", { exact: true }).fill("Acme Wires");
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Customer created.")).toBeVisible();
  await nav(page, "Sales enquiries").click();
  await page.getByRole("button", { name: "New enquiry" }).click();
  const f2 = page.getByRole("dialog");
  await f2.getByRole("combobox", { name: "Customer", exact: true }).selectOption({ label: "ACMEW · Acme Wires (state 33)" });
  await f2.getByLabel("Subject").fill("Copper wire, monthly");
  await f2.getByLabel("Line 1 description").fill("Copper wire 2.5 sq mm");
  await f2.getByLabel("Line 1 quantity").fill("200");
  await f2.getByLabel("Line 1 target rate").fill("120");
  await f2.getByRole("button", { name: "Save enquiry" }).click();
  await page.getByRole("row", { name: /Copper wire, monthly/ }).click();
  await page.getByRole("button", { name: "Prepare quotation" }).click();
  const qf = page.getByRole("dialog");
  await expect(qf.getByLabel("Line 1 description")).toHaveValue("Copper wire 2.5 sq mm");
  await expect(qf.getByLabel("Line 1 rate")).toHaveValue("120");
  await qf.getByRole("button", { name: "Save draft" }).click();
  await page.waitForURL(/\/quotations\/[0-9a-f-]{36}$/);
  await expect(page.getByText(/From enquiry ENQ/)).toBeVisible();
  await nav(page, "Sales enquiries").click();
  await page.getByLabel("Status").selectOption("Quoted");
  await expect(page.getByRole("row", { name: /Copper wire, monthly/ })).toContainText(/QT/);

  // 8.9: no customers yet, so the form asks for one.
  await nav(page, "Complaints").click();
  await expect(page.getByRole("heading", { name: "Complaints", exact: true })).toBeVisible();
  await expect(page.getByText("No complaints.")).toBeVisible();
  await page.getByRole("button", { name: "New complaint" }).click();
  await page.getByRole("dialog").getByLabel("Title").fill("Cracked housings");
  await page.getByRole("button", { name: "Save complaint" }).click();
  await expect(page.getByText("Choose the customer who complained.")).toBeVisible();
  await page.getByRole("dialog").getByRole("button", { name: "Close", exact: true }).last().click();

  // 9.2: set up a machine, report a problem with it, approve the request into a work order.
  await nav(page, "Equipment").click();
  await page.getByRole("button", { name: "New equipment" }).click();
  const eq = page.getByRole("dialog");
  await eq.getByRole("textbox", { name: "Code", exact: true }).fill("CNC1");
  await eq.getByRole("textbox", { name: "Name", exact: true }).fill("CNC lathe");
  await eq.getByRole("button", { name: "Save" }).click();
  await expect(page.getByRole("cell", { name: "CNC1" })).toBeVisible();

  await nav(page, "Maintenance requests").click();
  await expect(page.getByRole("heading", { name: "Maintenance Requests" })).toBeVisible();
  await page.getByRole("button", { name: "Report a problem" }).click();
  const req = page.getByRole("dialog");
  await req.getByLabel("Equipment").selectOption({ label: "CNC1 — CNC lathe" });
  await req.getByLabel("Problem").fill("Spindle vibrates above 2000 rpm");
  await req.getByRole("button", { name: "Send request" }).click();
  const reqRow = page.getByRole("row", { name: /Spindle vibrates/ });
  await expect(reqRow).toContainText("Waiting");
  await reqRow.click();
  await page.getByRole("button", { name: "Approve into work order" }).click();
  await page.getByLabel("Assigned to").fill("Fitter A");
  await page.getByRole("button", { name: "Open work order" }).click();
  await expect(page.getByRole("dialog").getByText("Approved")).toBeVisible();
  await expect(page.getByRole("dialog").getByRole("link", { name: /^MWO/ })).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/maintenance-requests.png`, fullPage: true });
});
