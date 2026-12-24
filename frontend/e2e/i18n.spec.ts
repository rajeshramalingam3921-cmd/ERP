import { readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test } from "@playwright/test";

// Screen languages: every catalogue is complete and keeps the placeholders; the picker on the sign-in page and in the top bar switches
// the menu and shell; the company default (Administration → Localization) applies until a user picks their own; Arabic is right-to-left.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const locales = join(__dirname, "..", "src", "locales");
/** A sentence of the API in one of the languages, from the API's own catalogue. */
const server = (code: string, english: string) => {
  const file = join(__dirname, "..", "..", "backend", "src", "Rajex.Infrastructure", "Localization", "Messages", `${code}.json`);
  return (JSON.parse(readFileSync(file, "utf8")) as { sentences: Record<string, string> }).sentences[english];
};
const codes = ["hi", "ta", "te", "kn", "ml", "mr", "gu", "bn", "ar", "es", "fr", "de", "zh"];

test("every language catalogue has every text with the same placeholders", () => {
  const keys = JSON.parse(readFileSync(join(locales, "_keys.json"), "utf8")) as string[];
  // {placeholders}, and the marks in the home page headings: "|" starts a new line, *words* are gold.
  const ph = (s: string) => (s.match(/\{\w+\}|[|*]/g) ?? []).sort().join(",");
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
  await expect(page).toHaveTitle("VORNLO | உற்பத்தி ERP & AI");
  // What the API says is in the language of the screen as well.
  await page.locator("#email").fill("nobody@ci.test");
  await page.locator("#password").fill("not-the-password");
  await page.locator("button[type=submit]").click();
  await expect(page.getByText(server("ta", "Invalid email or password."))).toBeVisible();
  await page.locator("#email").fill(email);
  await page.locator("#password").fill(password);
  await page.locator("button[type=submit]").click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/companies");
  const code = `I18N${Date.now().toString(36).toUpperCase()}`;
  await page.getByRole("button", { name: "புதிய நிறுவனம்" }).click();
  await page.getByRole("textbox", { name: /^குறியீடு/ }).fill(code);
  await page.getByLabel("காட்டும் பெயர்").fill(`Languages ${code}`);
  await page.getByRole("textbox", { name: /GST மாநிலக் குறியீடு/ }).fill("33");
  await page.getByRole("button", { name: "நிறுவனத்தை உருவாக்கு" }).click();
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
  // So do Purchase, Inventory and Sales pages: the heading, and the status filter, whose values stay English for the API.
  for (const [path, heading] of [["purchase-orders", "கொள்முதல் ஆணைகள்"], ["stock-transfers", "இருப்பு மாற்றங்கள்"], ["sales-orders", "விற்பனை ஆணைகள்"]]) {
    await page.goto(`${companyPath}/${path}`);
    await expect(page.getByRole("heading", { name: heading })).toBeVisible();
  }
  await page.goto(`${companyPath}/purchase-orders`);
  await expect(page.locator("option[value=PendingApproval]")).toHaveText("ஒப்புதலுக்காகக் காத்திருக்கிறது");
  // Production, Quality, HR and CRM pages (L3) as well.
  for (const [path, heading] of [["production-orders", "உற்பத்தி ஆணைகள்"], ["inspection-lots", "ஆய்வுத் தொகுதிகள்"], ["employees", "பணியாளர்கள்"], ["complaints", "புகார்கள்"]]) {
    await page.goto(`${companyPath}/${path}`);
    await expect(page.getByRole("heading", { name: heading, exact: true })).toBeVisible();
  }
  await page.goto(`${companyPath}/crm`);
  await expect(page.getByRole("heading", { level: 1 })).toHaveText(/வாய்ப்பு/);
  // And Projects, PLM, EHS, Transport, Maintenance and Administration pages (L4).
  for (const [path, heading] of [["projects", "திட்டப்பணிகளும் வேலைச் செலவும்"], ["shipments", "சரக்கு அனுப்புதல்கள்"], ["equipment", "உபகரணம்"], ["ehs/permits", "பணி அனுமதிகள்"], ["users", "பயனர்களும் பாத்திரங்களும்"], ["my-tasks", "எனது பணிகள்"]]) {
    await page.goto(`${companyPath}/${path}`);
    await expect(page.getByRole("heading", { level: 1 })).toContainText(heading);
  }
  // A sentence with a value in it, and lines the API writes on a page: these are fetched again when the language changes.
  await page.goto("/companies");
  await page.getByRole("button", { name: "புதிய நிறுவனம்" }).click();
  await page.getByRole("textbox", { name: /^குறியீடு/ }).fill(code);
  await page.getByLabel("காட்டும் பெயர்").fill(`Languages ${code}`);
  await page.getByRole("textbox", { name: /GST மாநிலக் குறியீடு/ }).fill("33");
  await page.getByRole("button", { name: "நிறுவனத்தை உருவாக்கு" }).click();
  await expect(page.getByText(server("ta", "A company with code '{0}' already exists.").replace("{0}", code))).toBeVisible();
  await page.goto(`${companyPath}/year-end`);
  const closed = "Every income and expense ledger is already closed for this year.";
  await expect(page.getByText(server("ta", closed))).toBeVisible();
  await page.locator("#language-select").selectOption("hi");
  await expect(page.getByText(server("hi", closed))).toBeVisible();
  await page.locator("#language-select").selectOption("ta");
  await expect(page.getByText(server("ta", closed))).toBeVisible();
  // Dates name the month in the reader's language, with the digits and the order used everywhere else in the app.
  await page.goto(`${companyPath}/audit`);
  await expect(page.locator("main tbody td").first()).toHaveText(/^\d{2}\s[\u0B80-\u0BFF.]+\s\d{4}, \d{2}:\d{2}\s[AP]M$/);
  // The assistant shows its suggested questions in Tamil, but sends the English question it understands.
  await page.goto(`${companyPath}/assistant`);
  const asked = page.waitForRequest((r) => r.url().endsWith("/assistant/ask"));
  await page.getByRole("button", { name: "எந்த வாடிக்கையாளர்களின் நிலுவை காலம் கடந்தது?" }).click();
  expect((await asked).postDataJSON()).toEqual({ question: "Which customers are overdue?" });
  await page.goto(`${companyPath}/employees`);
  await expect(page.locator("option[value=Exited]")).toHaveText(/[\u0B80-\u0BFF]/);
  if (shots) await page.screenshot({ path: `${shots}/i18n-tamil-employees.png` });
  // Statements, invoices and other papers for a customer or supplier print in English; the screen itself stays in Tamil.
  await page.goto(`${companyPath}/reports/customer-ledger`);
  await expect(page.getByRole("heading", { name: "வாடிக்கையாளர் பேரேடு" })).toBeVisible();
  await page.evaluate(() => window.dispatchEvent(new Event("beforeprint")));
  await expect(page.getByRole("heading", { name: "Customer ledger" })).toBeVisible();
  await page.evaluate(() => window.dispatchEvent(new Event("afterprint")));
  await expect(page.getByRole("heading", { name: "வாடிக்கையாளர் பேரேடு" })).toBeVisible();
  await page.goto(`${companyPath}/journals`);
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

  // A date with an Arabic month reads from right to left like the rest of the page, so it needs no left-to-right mark.
  await page.goto(`${companyPath}/audit`);
  await expect(page.locator("main tbody td").first()).toHaveText(/^\d{2}\s\p{Script=Arabic}+\s\d{4}، \d{2}:\d{2}\s[صم]$/u);
  if (shots) await page.screenshot({ path: `${shots}/i18n-arabic-audit.png` });

  // Back to the company default (English unless the company chose another).
  await page.locator("#language-select").selectOption("");
  await expect(page.locator("html")).toHaveAttribute("dir", "ltr");
  await expect(page.getByRole("button", { name: "Sign out" })).toBeVisible();
  expect(await overflow()).toBeLessThanOrEqual(0);
});
