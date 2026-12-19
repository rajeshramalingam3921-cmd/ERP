import { expect, test } from "@playwright/test";

// Verifies the VORNLO Manufacturing Technologies Next-Gen landing page, 9-module interactive suite,
// Request a Demo form, mobile/tablet responsiveness, and Sign In navigation into the real auth flow.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;

test("VORNLO landing page sections, 9-module suite, Request a Demo, Sign In flow, and mobile responsiveness", async ({ page }) => {
  test.setTimeout(120_000);

  // 1. Desktop landing page renders the Next-Gen hero, trust band, 9-module ERP suite, and sections.
  await page.goto("/");
  await expect(page.getByRole("heading", { name: /Next-Gen ERP for\s+Modern Manufacturing/i })).toBeVisible();
  await expect(page.getByRole("heading", { name: /A Complete Manufacturing ERP Suite/i })).toBeVisible();

  for (const modName of [
    "Production Management",
    "Planning & Scheduling",
    "Inventory & Materials",
    "Quality Management",
    "Supply Chain & Procurement",
    "Finance & Accounting",
    "Sales & Distribution",
    "Maintenance (CMMS)",
    "Analytics & AI Insights",
  ]) {
    await expect(page.getByRole("tab", { name: modName })).toBeVisible();
  }

  // Clicking a module tile updates the interactive spotlight panel.
  await page.getByRole("tab", { name: "Quality Management" }).click();
  await expect(page.getByRole("tabpanel", { name: "Quality Management" })).toBeVisible();
  await expect(page.getByText("AI & AUTOMATION", { exact: true })).toBeVisible();
  await expect(page.getByRole("heading", { name: /Build a more connected/i })).toBeVisible();

  const headerLogo = page.locator("header img").first();
  await expect(headerLogo).toBeVisible();
  expect(await headerLogo.evaluate((img: HTMLImageElement) => img.naturalWidth)).toBeGreaterThan(0);

  // 2. Request a Demo form validates and surfaces the documented integration point.
  await page.getByLabel(/Full name/i).fill("Anitha Krishnan");
  await page.getByLabel(/Work email/i).fill("anitha@apexmfg.test");
  await page.getByLabel(/Company name/i).fill("Apex Precision Mfg");
  await page.locator("#request-demo").getByRole("button", { name: /Request a demo/i }).click();
  await expect(page.locator("#request-demo [role='status']")).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/vornlo-landing-desktop.png`, fullPage: true });

  // 3. Mobile viewport (iPhone 390x844) has no horizontal overflow and opens menu drawer.
  await page.setViewportSize({ width: 390, height: 844 });
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow).toBeLessThanOrEqual(1);
  await page.getByRole("button", { name: "Toggle navigation" }).click();
  await expect(page.getByRole("navigation", { name: "Main navigation" }).getByRole("link", { name: "Sign in" })).toBeVisible();

  // 4. Clicking Sign in opens /login with the VORNLO logo and preserves real authentication.
  await page.getByRole("navigation", { name: "Main navigation" }).getByRole("link", { name: "Sign in" }).click();
  await page.waitForURL("**/login");
  await page.setViewportSize({ width: 1440, height: 900 });

  const loginLogo = page.getByRole("img", { name: "VORNLO Manufacturing Technologies logo" });
  await expect(loginLogo).toBeVisible();
  expect(await loginLogo.evaluate((img: HTMLImageElement) => img.naturalWidth)).toBeGreaterThan(0);
  if (shots) await page.screenshot({ path: `${shots}/vornlo-login-desktop.png`, fullPage: true });

  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
});
