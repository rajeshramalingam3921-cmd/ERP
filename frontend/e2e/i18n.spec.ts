import { readdirSync, readFileSync } from "node:fs";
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
    // One check per language: an expect for each of the ~26,000 texts takes 17 seconds.
    expect(keys.filter((k) => ph(cat[k]) !== ph(k)), `${code} placeholders`).toEqual([]);
  }
});

test("a translated drop-down option keeps its English value", () => {
  // <option>Text</option> submits its text, so a translated option without a value would send e.g. Tamil text to the API.
  const walk = (dir: string): string[] => readdirSync(dir, { withFileTypes: true }).flatMap((f) =>
    f.isDirectory() ? walk(join(dir, f.name)) : f.name.endsWith(".tsx") ? [join(dir, f.name)] : []);
  const bad = walk(join(__dirname, "..", "src")).flatMap((file) =>
    [...readFileSync(file, "utf8").matchAll(/<option(?![^>]*\bvalue=)[^>]*>\s*\{t[tl]?\([^<]*<\/option>/g)].map((m) => `${file}: ${m[0]}`));
  expect(bad).toEqual([]);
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
  await page.getByRole("textbox", { name: /^(Code|குறியீடு)/ }).fill(code);
  await page.getByLabel("Display name").fill(`Languages ${code}`);
  await page.getByRole("textbox", { name: /GST state code/ }).fill("33");
  await page.getByRole("button", { name: "Create company" }).click();
  await page.waitForURL(/\/c\/[0-9a-f-]{36}\//);
  await expect(page.getByRole("heading", { name: "டாஷ்போர்டு" })).toBeVisible();
  const nav = page.getByRole("complementary");
  await expect(nav.getByText("நிதி & கணக்கியல்")).toBeVisible();
  await expect(page.getByRole("button", { name: "வெளியேறு" })).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/i18n-tamil.png` });

  // Finance pages translate their own text too (L2): the journals page heading and its action button.
  const companyPath = new URL(page.url()).pathname.split("/").slice(0, 3).join("/");
  await page.goto(`${companyPath}/journals`);
  await expect(page.getByRole("heading", { name: "ஜர்னல்கள்" })).toBeVisible();
  await expect(page.getByRole("button", { name: "புதிய ஜர்னல்" })).toBeVisible();
  await expect(page.getByLabel("தேடு", { exact: true })).toBeVisible();
  if (shots) await page.screenshot({ path: `${shots}/i18n-tamil-journals.png` });
  // The longer Tamil words must not push the financial-year label over the company picker.
  const picker = (await page.locator("#company-select").boundingBox())!, year = (await page.locator(".topbar .context-chip").boundingBox())!;
  expect(picker.x + picker.width).toBeLessThanOrEqual(year.x);
  await page.goto(`${companyPath}/journals/new`);
  await expect(page.locator(".breadcrumbs [aria-current=page]")).toHaveText("புதியது");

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
