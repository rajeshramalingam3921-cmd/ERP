import { expect, test, type APIRequestContext, type Page } from "@playwright/test";
import { addDays } from "./days";

// What people meet every day: a refusal while a dialog is open, a server that is busy or restarting, and a list that someone else has changed.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;
const nav = (page: Page, name: string) => page.getByRole("complementary").getByRole("link", { name, exact: true });
const busyText = "The server is busy or restarting. Please try again in a moment.";
const waitingText = "The server does not answer at the moment. This page opens by itself as soon as it does.";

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

/** Stock items made by someone else, that is without the page that is open. */
async function itemMaker(request: APIRequestContext, companyId: string) {
  const login = await request.post("/api/v1/auth/login", { data: { email, password } });
  expect(login.ok()).toBeTruthy();
  const headers = { authorization: `Bearer ${(await login.json()).accessToken}` };
  const base = `/api/v1/companies/${companyId}`;
  const unitId = (await (await request.get(`${base}/units`, { headers })).json()).find((u: { code: string }) => u.code === "NOS").id;
  return async (code: string, name: string) => {
    const r = await request.post(`${base}/items`, { headers, data: { code, name, unitId, type: "Stock", hsnCode: "8481", gstRate: 18 } });
    expect(r.ok(), await r.text()).toBeTruthy();
  };
}

test("a refusal is told in the dialog that is open, not behind it", async ({ page }) => {
  const companyId = await newCompany(page, `DR${Date.now().toString(36).toUpperCase()}`, "E2E Dialogs");
  const item = await itemMaker(page.request, companyId);
  await item("BODY", "Valve body"); await item("LID", "Valve lid"); await item("SCREW", "Screw");
  await page.goto(`/c/${companyId}/boms`);
  const dialog = page.getByRole("dialog");
  const bom = async (code: string, finished: string, component: string) => {
    await dialog.getByLabel("BOM Code").fill(code);
    await dialog.getByLabel("Name").fill(code);
    await dialog.getByLabel("Finished stock item").selectOption({ label: finished });
    await dialog.getByRole("table").getByRole("combobox").first().selectOption({ label: component });
    await dialog.getByRole("button", { name: "Save BOM" }).click();
  };
  await page.getByRole("button", { name: /New BOM/ }).click();
  await bom("B-LID", "LID · Valve lid", "BODY · Valve body");
  await expect(dialog).toBeHidden();

  // The lid needs the body, so the body cannot need the lid. This dialog has no place of its own for a refusal.
  await page.getByRole("button", { name: /New BOM/ }).click();
  await bom("B-BODY", "BODY · Valve body", "LID · Valve lid");
  const refusal = dialog.getByText("This BOM would make BODY a component of itself through LID.");
  await expect(refusal).toBeInViewport();
  await expect(dialog.getByLabel("BOM Code")).toHaveValue("B-BODY");       // nothing typed is lost
  await bom("B-BODY", "BODY · Valve body", "SCREW · Screw");
  await expect(dialog).toBeHidden();
  await expect(page.getByText("BOM saved.")).toBeVisible();
  // The next dialog begins without the old refusal.
  await page.getByRole("button", { name: /New BOM/ }).click();
  await expect(dialog.getByRole("alert")).toHaveCount(0);
  await dialog.getByRole("button", { name: "Cancel" }).click();

  // A dialog that tells it itself tells it once.
  await page.goto(`/c/${companyId}/profit-centres`);
  for (const name of ["North", "South"]) {
    await page.getByRole("button", { name: /New profit centre/ }).click();
    await dialog.getByLabel("Code").fill("PC1");
    await dialog.getByLabel("Name").fill(name);
    await dialog.getByRole("button", { name: "Save" }).click();
    if (name === "North") await expect(dialog).toBeHidden();
  }
  await expect(dialog.getByText("Profit centre code 'PC1' is already used.")).toHaveCount(1);
  await expect(dialog.getByText("Profit centre code 'PC1' is already used.")).toBeInViewport();
});

test("a busy or restarting server does not end the sign-in", async ({ page }) => {
  const companyId = await newCompany(page, `BS${Date.now().toString(36).toUpperCase()}`, "E2E Busy server");
  const list = `/c/${companyId}/items`;
  let state: "busy" | "well" | "ended" = "busy", asked = 0;
  // What the proxy and the API answer while the server is too busy, restarts, or is well again.
  await page.route("**/api/v1/auth/refresh", async (r) => {
    asked++;
    if (state === "busy") await r.fulfill({ status: asked % 2 ? 429 : 502, contentType: "text/plain", body: "" });
    else if (state === "ended") await r.fulfill({ status: 401, contentType: "application/json", body: "{}" });
    else await r.continue();
  });

  // A page that is opened meanwhile waits, says so, and opens by itself.
  await page.goto(list);
  await expect(page.getByText(waitingText)).toBeVisible({ timeout: 20_000 });
  expect(new URL(page.url()).pathname).toBe(list);
  state = "well";
  await expect(page.getByRole("heading", { name: "Items", exact: true })).toBeVisible({ timeout: 15_000 });
  await expect(page.getByText(waitingText)).toHaveCount(0);

  // A page that is open says what is wrong and stays. Its menu entry loads it again when the server is back.
  state = "busy";
  await page.route(`**/api/v1/companies/${companyId}/items*`, (r) => r.fulfill({ status: 401, contentType: "application/json", body: "{}" }));
  await nav(page, "Items & warehouses").click();
  await expect(page.getByText(busyText)).toBeVisible({ timeout: 20_000 });
  expect(new URL(page.url()).pathname).toBe(list);
  state = "well";
  await page.unroute(`**/api/v1/companies/${companyId}/items*`);
  await nav(page, "Items & warehouses").click();
  await expect(page.getByText(busyText)).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "Items", exact: true })).toBeVisible();

  // Only a clear no ends the session.
  state = "ended";
  await page.goto(list);
  await expect(page).toHaveURL(/\/login/);
});

test("the menu entry of the open page loads it again, and what was typed stays", async ({ page }) => {
  const companyId = await newCompany(page, `OA${Date.now().toString(36).toUpperCase()}`, "E2E Open again");
  const item = await itemMaker(page.request, companyId);
  await nav(page, "Items & warehouses").click();
  await expect(page.getByRole("heading", { name: "Items", exact: true })).toBeVisible();
  await page.waitForLoadState("networkidle");
  const row = (code: string) => page.getByRole("row", { name: new RegExp(code) });
  await item("PIPE", "Steel pipe");
  await expect(row("PIPE")).toHaveCount(0);
  await nav(page, "Items & warehouses").click();
  await expect(row("PIPE")).toBeVisible();

  // On a phone the menu closes as well.
  await item("ELBOW", "Pipe elbow");
  await page.setViewportSize({ width: 390, height: 800 });
  await page.getByRole("button", { name: "Open menu" }).click();
  await nav(page, "Items & warehouses").click();
  await expect(row("ELBOW")).toBeVisible();
  await expect(page.locator("aside.sidebar")).not.toHaveClass(/open/);
  await page.setViewportSize({ width: 1360, height: 900 });

  // A page that is being filled in is left alone; opened from another page it begins afresh.
  await nav(page, "Localization").click();
  await page.getByLabel("Date format").selectOption("IsoDate");
  await nav(page, "Localization").click();
  await page.waitForLoadState("networkidle");
  await expect(page.getByLabel("Date format")).toHaveValue("IsoDate");
  await nav(page, "Items & warehouses").click();
  await expect(page.getByRole("heading", { name: "Items", exact: true })).toBeVisible();
  await nav(page, "Localization").click();
  await expect(page.getByLabel("Date format")).toHaveValue("DayMonthNameYear");
});

test("today is the company's own day, on whatever day the device is", async ({ page }) => {
  const companyId = await newCompany(page, `TD${Date.now().toString(36).toUpperCase()}`, "E2E Today");
  // At 20:00 UTC the next day has begun in India and not yet in London.
  const utcDay = new Date().toISOString().slice(0, 10);
  await page.clock.setFixedTime(new Date(`${utcDay}T20:00:00Z`));
  const today = async () => { await page.goto(`/c/${companyId}/journals/new`); return page.getByLabel("Date", { exact: true }).inputValue(); };
  expect(await today()).toBe(addDays(utcDay, 1));
  await page.goto(`/c/${companyId}/admin/localization`);
  await page.getByLabel("Time zone").selectOption("Europe/London");
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Saved. Pages now show")).toBeVisible();
  // In summer London is an hour ahead of UTC, still on the same day.
  expect(await today()).toBe(utcDay);
});

test("the fields above a report do not cover each other", async ({ page }) => {
  const companyId = await newCompany(page, `FD${Date.now().toString(36).toUpperCase()}`, "E2E Fields");
  for (const [path, title] of [["reports/ledger", "General ledger"], ["reports/cash-book", "Cash and bank book"], ["year-end", "Year-end closing"]]) {
    await page.goto(`/c/${companyId}/${path}`);
    await expect(page.getByRole("heading", { name: title, exact: true })).toBeVisible();
    await page.waitForLoadState("networkidle");
    for (const width of [1360, 1180, 1024, 900, 768, 390]) {
      await page.setViewportSize({ width, height: 900 });
      const covered = await page.locator("main").evaluate((main) => {
        const boxes = [...main.querySelectorAll<HTMLElement>("input:not([type=checkbox]), select, .btn")].filter((e) => e.offsetParent && !e.closest("table"))
          .map((e) => ({ name: (e as HTMLInputElement).labels?.[0]?.firstElementChild?.textContent ?? e.textContent ?? "", r: e.getBoundingClientRect() }));
        const pairs = boxes.flatMap((a, i) => boxes.slice(i + 1).filter((b) => Math.min(a.r.right, b.r.right) - Math.max(a.r.left, b.r.left) > 1
          && Math.min(a.r.bottom, b.r.bottom) - Math.max(a.r.top, b.r.top) > 1).map((b) => `${a.name} and ${b.name}`));
        return { count: boxes.length, pairs };
      });
      expect(covered.count).toBeGreaterThan(0);
      expect(covered.pairs, `${title} at ${width} px`).toEqual([]);
    }
    await page.setViewportSize({ width: 1360, height: 900 });
  }
});
