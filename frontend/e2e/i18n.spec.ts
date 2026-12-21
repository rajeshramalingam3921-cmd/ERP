import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test } from "@playwright/test";

// Screen languages: every catalogue is complete and keeps the placeholders; the picker on the sign-in page and in the top bar switches
// the menu and shell; the company default (Administration → Localization) applies until a user picks their own; Arabic is right-to-left.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const locales = join(__dirname, "..", "src", "locales");
const codes = ["hi", "ta", "te", "kn", "ml", "mr", "gu", "bn", "ar", "es", "fr", "de", "zh"];

test("every language catalogue has every text with the same placeholders", () => {
  const keys = JSON.parse(readFileSync(join(locales, "_keys.json"), "utf8")) as string[];
  const ph = (s: string) => (s.match(/\{\w+\}/g) ?? []).sort().join(",");
  for (const code of codes) {
    const cat = JSON.parse(readFileSync(join(locales, `${code}.json`), "utf8")) as Record<string, string>;
    const missing = keys.filter((k) => !cat[k]?.trim());
    expect(missing, `${code} missing`).toEqual([]);
    for (const k of keys) expect(ph(cat[k]), `${code}: ${k}`).toBe(ph(k));
  }
});

test("language picker, company default and right-to-left", async ({ page }) => {
  await page.goto("/login");
  await page.locator("#language-select").selectOption("ta");
  await expect(page.getByRole("heading", { name: "உள்நுழை" })).toBeVisible();
  await expect(page.locator("html")).toHaveAttribute("lang", "ta-IN");
  await page.locator("#email").fill(email);
  await page.locator("#password").fill(password);
  await page.locator("button[type=submit]").click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  const code = `I18N${Date.now().toString(36).toUpperCase()}`;
  await page.getByRole("button", { name: "New company" }).click();
  await page.getByRole("textbox", { name: /^Code/ }).fill(code);
  await page.getByLabel("Display name").fill(`Languages ${code}`);
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByRole("button", { name: "Create company" }).click();
  await page.waitForURL(/\/c\/[0-9a-f-]{36}\//);
  await expect(page.getByRole("heading", { name: "டாஷ்போர்டு" })).toBeVisible();
  const nav = page.getByRole("complementary");
  await expect(nav.getByText("நிதி & கணக்கியல்")).toBeVisible();
  await expect(page.getByRole("button", { name: "வெளியேறு" })).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/i18n-tamil.png` });

  // Arabic turns the page right-to-left.
  await page.locator("#language-select").selectOption("ar");
  await expect(page.locator("html")).toHaveAttribute("dir", "rtl");
  await expect(nav.getByText("المالية والمحاسبة")).toBeVisible();
  // Nothing spills sideways in right-to-left (a page wider than the screen would scroll and hide the edge controls).
  const overflow = () => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
  expect(await overflow()).toBeLessThanOrEqual(0);
  await expect(page.getByRole("button", { name: "تسجيل الخروج" })).toBeInViewport();
  if (shots) await page.screenshot({ path: `${shots}/i18n-arabic.png` });

  // Back to the company default (English unless the company chose another).
  await page.locator("#language-select").selectOption("");
  await expect(page.locator("html")).toHaveAttribute("dir", "ltr");
  await expect(page.getByRole("button", { name: "Sign out" })).toBeVisible();
  expect(await overflow()).toBeLessThanOrEqual(0);
});
