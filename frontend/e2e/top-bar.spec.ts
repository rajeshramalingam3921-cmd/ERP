import { readFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Page } from "@playwright/test";

// The top bar of the app: everything in it stays inside the window in every language and at every width, and in a narrow window
// (tablet, phone, zoomed page) the user's name opens language, theme, account and sign out as a menu.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const shots = process.env.E2E_SCREENSHOTS;
const code = `TB${Date.now().toString(36).toUpperCase()}`;
const locale = (lang: string) => JSON.parse(readFileSync(join(__dirname, "..", "src", "locales", `${lang}.json`), "utf8")) as Record<string, string>;
let companyPath = "";

async function login(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
}

/** What does not fit: items outside the bar, squeezed below a usable size or over their neighbour, and a page wider than its window. */
const misfits = (page: Page) => page.evaluate(() => {
  const bar = document.querySelector(".topbar")!, edge = bar.getBoundingClientRect();
  const flat = (e: Element): Element[] => [...e.children].flatMap((c) => (getComputedStyle(c).display === "contents" ? flat(c) : [c]));
  const items = flat(bar).filter((e) => e.getClientRects().length > 0 && !e.matches(".sr-only, .spacer"))
    .map((e) => ({ name: e.id || e.className, box: (e.querySelector("#company-select") ?? e).getBoundingClientRect() }));
  const found = items.filter(({ box }) => box.left < edge.left || box.right > edge.right || box.width < 32).map(({ name }) => name);
  const inOrder = [...items].sort((a, b) => a.box.left - b.box.left);
  inOrder.slice(1).forEach((item, i) => { if (inOrder[i].box.right > item.box.left) found.push(`${inOrder[i].name} over ${item.name}`); });
  if (document.documentElement.scrollWidth > window.innerWidth) found.push("page");
  return found;
});

/** An open menu or list lies completely inside the window. */
async function expectInside(page: Page, selector: string) {
  const box = (await page.locator(selector).boundingBox())!;
  expect(box.x).toBeGreaterThanOrEqual(0);
  expect(box.x + box.width).toBeLessThanOrEqual(page.viewportSize()!.width);
}

test.describe.serial("top bar", () => {
  test("fits every window width in every language", async ({ page }) => {
    await login(page);
    await page.goto("/companies");
    await page.getByRole("button", { name: "New company" }).click();
    await page.getByRole("textbox", { name: /^Code/ }).fill(code);
    await page.getByLabel("Display name").fill(`Top Bar Precision Components Private Limited ${code}`);
    await page.getByRole("button", { name: "Create company" }).click();
    await expect(page.getByRole("heading", { name: "Dashboard" })).toBeVisible();
    companyPath = new URL(page.url()).pathname.replace(/\/dashboard$/, "");
    await page.goto(`${companyPath}/modules`);
    await expect(page.locator(".topbar .context-chip")).toBeVisible();
    // A scroll bar takes up to 17 pixels from the page, which the width conditions of the style sheet do not see.
    await page.addStyleTag({ content: "body { width: calc(100vw - 17px); }" });

    const found: Record<string, string[]> = {};
    for (const lang of ["en", "hi", "ta", "te", "kn", "ml", "mr", "gu", "bn", "ar", "es", "fr", "de", "zh"]) {
      await page.setViewportSize({ width: 1400, height: 800 });
      await page.locator("#language-select").selectOption(lang);
      await expect(page.locator(".user-menu-panel .btn")).toHaveText(lang === "en" ? "Sign out" : locale(lang)["Sign out"]);
      for (const width of [320, 360, 600, 900, 901, 1024, 1280, 1281, 1366, 1367, 1920]) {
        await page.setViewportSize({ width, height: 800 });
        const bad = await misfits(page);
        if (bad.length) found[`${lang} ${width}`] = bad;
      }
    }
    expect(found).toEqual({});
  });

  test("a narrow window has language, theme, account and sign out behind the user's name", async ({ page }) => {
    await login(page);
    await page.setViewportSize({ width: 1024, height: 768 });
    await page.goto(`${companyPath}/modules`);
    const menu = page.locator(".user-menu-btn"), panel = page.locator(".user-menu-panel");
    await expect(menu).toHaveAccessibleName(/: Language, Theme, Sign out$/);
    await expect(panel).toBeHidden();
    // The button for the sliding menu belongs to the phone layout; here the menu stands beside the page.
    await expect(page.getByRole("button", { name: "Open menu" })).toBeHidden();

    await menu.click();
    await expect(menu).toHaveAttribute("aria-expanded", "true");
    await expectInside(page, ".user-menu-panel");
    await panel.getByLabel("Theme").selectOption("dark");
    await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
    if (shots) await page.screenshot({ path: `${shots}/top-bar-menu.png` });
    await panel.getByLabel("Theme").selectOption("system");
    await expect(page.locator("html")).not.toHaveAttribute("data-theme");
    // Escape closes it and gives the focus back to its button; so does a press elsewhere, without moving the focus.
    await page.keyboard.press("Escape");
    await expect(panel).toBeHidden();
    await expect(menu).toBeFocused();
    await menu.click();
    await page.getByRole("heading", { name: "All modules", exact: true }).click();
    await expect(panel).toBeHidden();

    // On a phone: the sliding menu has its button, and the notifications and the user's menu open inside the screen.
    await page.setViewportSize({ width: 360, height: 740 });
    await expect(page.getByRole("button", { name: "Open menu" })).toBeVisible();
    await page.getByRole("button", { name: /^Notifications/ }).click();
    await expectInside(page, ".bell-panel");
    await menu.click();
    await expect(page.locator(".bell-panel")).toHaveCount(0);
    await expectInside(page, ".user-menu-panel");
    // Right-to-left the bar is mirrored, and the choice made here applies at once.
    await panel.getByLabel("Language").selectOption("ar");
    await expect(page.locator("html")).toHaveAttribute("dir", "rtl");
    await expectInside(page, ".user-menu-panel");
    await page.locator(".bell .icon-btn").click();
    await expectInside(page, ".bell-panel");
    if (shots) await page.screenshot({ path: `${shots}/top-bar-phone-arabic.png` });
    await menu.click();
    await panel.locator("#language-select").selectOption("");
    await expect(page.locator("html")).toHaveAttribute("dir", "ltr");

    await panel.getByRole("link", { name: "Account and signed-in devices" }).click();
    await expect(page).toHaveURL(/\/account$/);
    await page.goto(`${companyPath}/modules`);
    await menu.click();
    await panel.getByRole("button", { name: "Sign out" }).click();
    await expect(page).toHaveURL(/\/login/);
  });
});
