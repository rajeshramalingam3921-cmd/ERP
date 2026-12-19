import { expect, test, type Page } from "@playwright/test";

// Signed-in devices: a phone signed in through the mobile API appears on the account page and can be signed out from there.
const email = process.env.E2E_ADMIN_EMAIL!;
const password = process.env.E2E_ADMIN_PASSWORD!;

async function login(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
}

test("a lost phone is signed out from the account page", async ({ page, request }) => {
  const deviceName = `E2E Phone ${Date.now()}`;
  const signIn = await request.post("/api/v1/auth/mobile/login", {
    data: { email, password, device: { installationId: `e2e-${Date.now()}-device`, deviceName, platform: "android", appVersion: "1.0.0" } },
  });
  expect(signIn.status()).toBe(200);
  const phone = await signIn.json();
  const asPhone = { headers: { authorization: `Bearer ${phone.accessToken}` } };
  expect((await request.get("/api/v1/auth/me", asPhone)).status()).toBe(200);

  await login(page);
  await page.goto("/account");
  await expect(page.getByRole("heading", { name: "Signed-in devices" })).toBeVisible();
  const row = page.getByRole("row").filter({ hasText: deviceName });
  await expect(row).toContainText("Android app 1.0.0");
  await expect(page.getByRole("row").filter({ hasText: "This device" })).toContainText("Browser");

  await row.getByRole("button", { name: "Sign out device" }).click();
  await expect(page.getByText(`Signed out ${deviceName}.`)).toBeVisible();
  await expect(page.getByRole("row").filter({ hasText: deviceName })).toHaveCount(0);

  // The phone's tokens stop working at once; this browser stays signed in.
  expect((await request.get("/api/v1/auth/me", asPhone)).status()).toBe(401);
  expect((await request.post("/api/v1/auth/mobile/refresh", { data: { refreshToken: phone.refreshToken } })).status()).toBe(401);
  await page.reload();
  await expect(page.getByRole("heading", { name: "Signed-in devices" })).toBeVisible();
});

test("signing out this device from the account page returns to sign-in", async ({ page }) => {
  await login(page);
  await page.goto("/account");
  await page.getByRole("row").filter({ hasText: "This device" }).getByRole("button", { name: "Sign out" }).click();
  await expect(page.getByText("You signed out this device.")).toBeVisible();
  await page.goto("/companies");
  await expect(page).toHaveURL(/\/login/);
});
