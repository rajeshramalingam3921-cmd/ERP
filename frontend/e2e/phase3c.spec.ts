import { expect, test, type Page } from "@playwright/test";

// Ph3-C through the menu: notification templates, localization, master data quality and API keys (the key is used against the
// integration API, then revoked). Placeholder rules, scopes, expiry and revocation are checked against the API in Phase3CTests.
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

test("Notification templates, localization, data quality and API keys", async ({ page, request }) => {
  const code = `P3C${Date.now().toString(36).toUpperCase()}`;
  const companyId = await newCompany(page, code, "Ph3C Works");
  const base = `/c/${companyId}`;

  // 17.8 Notification templates: a bad placeholder is refused, a good one shows in the sample.
  await nav(page, "Notification templates").click();
  await expect(page.getByRole("heading", { name: "Notification templates" })).toBeVisible();
  const row = page.getByRole("row").filter({ hasText: "Approval request" });
  await row.getByRole("button", { name: "Edit" }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel("Title").fill("Check {document} {secret}");
  await dialog.getByRole("button", { name: "Save" }).click();
  await expect(dialog.getByText("{secret} is not available here")).toBeVisible();
  await dialog.getByLabel("Title").fill("Please check {document}");
  await dialog.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Template saved.")).toBeVisible();
  await expect(row.getByText("Please check Purchase order")).toBeVisible();
  await expect(row.getByText("Custom")).toBeVisible();

  // 17.9 Localization: ISO dates and international grouping are shown at once.
  await nav(page, "Localization").click();
  await expect(page.getByText("server messages, notifications and e-mails are translated")).toBeVisible();
  await page.getByLabel("Date format").selectOption("IsoDate");
  await page.getByLabel("Number grouping").selectOption("International");
  await page.getByLabel("Time zone").selectOption("Asia/Dubai");
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Saved. Pages now show")).toBeVisible();
  await expect(page.getByText(/Now shown as: \d{4}-\d{2}-\d{2} .*₹1,234,567\.89/)).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/ph3c-localization.png`, fullPage: true });

  // 17.10 Master data quality: a customer without a state code and an item without HSN are listed.
  const token = (await (await request.post("/api/v1/auth/login", { data: { email, password } })).json()).accessToken as string;
  const auth = { authorization: `Bearer ${token}` };
  const apiBase = `/api/v1/companies/${companyId}`;
  expect((await request.post(`${apiBase}/customers`, { headers: auth, data: { code: "NOSTATE", name: "No State Traders", paymentTermsDays: 30 } })).ok()).toBeTruthy();
  const units = await (await request.get(`${apiBase}/units`, { headers: auth })).json() as { id: string; code: string }[];
  expect((await request.post(`${apiBase}/items`, { headers: auth, data: { code: "NOHSN", name: "Loose part", unitId: units.find((u) => u.code === "NOS")!.id, type: "Stock", gstRate: 18 } })).ok()).toBeTruthy();
  await nav(page, "Master data quality").click();
  await expect(page.getByRole("row").filter({ hasText: "NOSTATE" }).getByText("State code missing")).toBeVisible();
  await expect(page.getByRole("row").filter({ hasText: "NOHSN" }).getByText("HSN missing")).toBeVisible();

  // 17.11 API & integrations: create a key, see it once, use it, revoke it.
  await nav(page, "API & integrations").click();
  const service = (name: string) => page.locator(".card.stat").filter({ hasText: name }).locator(".badge");
  await expect(service("E-mail (SMTP)")).toHaveText(/^(Not configured|Configured)$/);
  await expect(service("GST E-Invoice / GSP")).toHaveText("Not configured");
  await page.getByRole("button", { name: "New API key" }).click();
  await page.getByRole("dialog").getByRole("textbox", { name: /^Name/ }).fill("Warehouse app");
  await page.getByRole("dialog").getByRole("checkbox", { name: /customers\.read/ }).check();
  await page.getByRole("dialog").getByRole("button", { name: "Create key" }).click();
  const secret = (await page.getByTestId("api-key-secret").textContent())!.trim();
  expect(secret).toMatch(/^vk_[0-9a-f]{8}_[0-9a-f]{64}$/);
  if (shots) await page.screenshot({ path: `${shots}/ph3c-api-key.png`, fullPage: true });
  const call = () => request.get("/api/v1/integration/customers", { headers: { "X-Api-Key": secret } });
  const ok = await call();
  expect(ok.status()).toBe(200);
  expect(JSON.stringify(await ok.json())).toContain("NOSTATE");
  expect((await request.get("/api/v1/integration/items", { headers: { "X-Api-Key": secret } })).status()).toBe(401);
  await page.getByRole("button", { name: "I have saved it" }).click();
  await expect(page.getByTestId("api-key-secret")).toHaveCount(0);
  await page.reload();
  await expect(page.getByText(secret)).toHaveCount(0);
  page.once("dialog", (d) => void d.accept());
  await page.getByRole("row").filter({ hasText: "Warehouse app" }).getByRole("button", { name: "Revoke" }).click();
  await expect(page.getByRole("row").filter({ hasText: "Warehouse app" }).getByText("Revoked")).toBeVisible();
  expect((await call()).status()).toBe(401);
  await page.goto(`${base}/admin/localization`);
});
