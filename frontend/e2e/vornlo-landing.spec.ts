import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Page } from "@playwright/test";

// Verifies the VORNLO Manufacturing Technologies Next-Gen landing page, 9-module interactive suite,
// Request a Demo form, mobile/tablet responsiveness, and Sign In navigation into the real auth flow.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const catalogue = (code: string) => JSON.parse(readFileSync(join(__dirname, "..", "src", "locales", `${code}.json`), "utf8")) as Record<string, string>;

/** Texts, labels and hints still shown in English although the language has its own words for them. */
async function leftInEnglish(page: Page, words: Record<string, string>) {
  const shown = await page.evaluate(() => {
    const out: string[] = [];
    const walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    for (let n = walk.nextNode(); n; n = walk.nextNode()) if (!n.parentElement!.closest("script, style, noscript")) out.push(n.textContent!.trim());
    for (const e of document.querySelectorAll("[aria-label], [placeholder], [alt], [title]")) for (const a of ["aria-label", "placeholder", "alt", "title"]) out.push(e.getAttribute(a)?.trim() ?? "");
    return [...new Set(out)];
  });
  expect(shown.length).toBeGreaterThan(20);
  return shown.filter((t) => words[t] && words[t] !== t);
}

test("VORNLO landing page sections, 9-module suite, Request a Demo, Sign In flow, and mobile responsiveness", async ({ page }) => {
  test.setTimeout(120_000);

  // 1. Desktop landing page renders the Next-Gen hero, 9-module ERP suite, and sections, and names no customers.
  await page.goto("/");
  await expect(page.getByRole("heading", { name: /Next-Gen ERP for\s+Modern Manufacturing/i })).toBeVisible();
  await expect(page.getByText(/Trusted by/i)).toHaveCount(0);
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

test("the landing page and the sign-in page are translated, and Arabic reads from the right", async ({ page }) => {
  test.setTimeout(120_000);
  const overflow = () => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  const html = page.locator("html"), headline = page.getByRole("heading", { level: 1 });
  await page.goto("/");

  // 1. All 13 languages: the headline, the nine modules and nothing left in English; the phone width does not scroll sideways.
  for (const code of ["hi", "te", "kn", "ml", "mr", "gu", "bn", "es", "fr", "de", "zh", "ar", "ta"]) {
    const words = catalogue(code);
    await page.locator("#language-select").selectOption(code);
    await expect(html).toHaveAttribute("lang", new RegExp(`^${code}`));
    await expect(html).toHaveAttribute("dir", code === "ar" ? "rtl" : "ltr");
    await expect(headline).toHaveText(words["Next-Gen ERP for|Modern *Manufacturing*"].replace(/\*/g, "").replace("|", ""));
    for (const tab of await page.getByRole("tab").all()) {
      await tab.click();
      await expect.poll(() => leftInEnglish(page, words), code).toEqual([]);
    }
    await page.setViewportSize({ width: 390, height: 844 });
    expect(await overflow(), `${code} at 390`).toBeLessThanOrEqual(1);
    await page.setViewportSize({ width: 1360, height: 900 });
  }

  // 2. The form in Tamil: the answer is in Tamil, the choice goes to the sales team in English.
  const ta = catalogue("ta");
  await page.locator("#demo-name").fill("Anitha Krishnan");
  await page.locator("#demo-email").fill("anitha@apexmfg.test");
  await page.locator("#demo-company").fill("Apex Precision Mfg");
  await page.locator("#demo-focus").selectOption({ label: ta["Quality Management (QMS)"] });
  await expect(page.locator("#demo-focus")).toHaveValue("Quality Management (QMS)");
  await page.locator("#request-demo button[type=submit]").click();
  await expect(page.locator("#request-demo [role='status']")).toContainText(ta["Your request has not been sent yet. The link below opens an email with your details, ready to send to us."]);
  await expect(page.locator("#request-demo [role='status'] a")).toHaveAttribute("href", /^mailto:.*Quality%20Management%20\(QMS\)/);
  if (shots) await page.screenshot({ path: `${shots}/vornlo-landing-tamil.png`, fullPage: true });

  // 3. The sign-in page and its demo form keep the language.
  for (const path of ["/login", "/login?mode=demo"]) {
    await page.goto(path);
    await expect(html).toHaveAttribute("lang", "ta-IN");
    await expect.poll(() => leftInEnglish(page, ta), path).toEqual([]);
  }

  // 4. Arabic on a phone: the menu opens, and its own language list leads back to English.
  await page.goto("/");
  await page.setViewportSize({ width: 390, height: 844 });
  await page.getByRole("button", { name: ta["Toggle navigation"] }).click();
  await page.locator("#language-select-menu").selectOption("ar");
  await expect(html).toHaveAttribute("dir", "rtl");
  await expect(page.getByRole("navigation", { name: catalogue("ar")["Main navigation"] }).getByRole("link", { name: catalogue("ar")["Sign in"] })).toBeInViewport();
  expect(await overflow()).toBeLessThanOrEqual(1);
  if (shots) await page.screenshot({ path: `${shots}/vornlo-landing-arabic-mobile.png` });
  await page.locator("#language-select-menu").selectOption("en");
  await expect(headline).toHaveText(/Next-Gen ERP for\s*Modern Manufacturing/);
  await expect(html).toHaveAttribute("dir", "ltr");
});
