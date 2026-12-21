import { createHmac } from "node:crypto";
import { createServer, type Server } from "node:net";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Phase 9 security: password reset by e-mail, two-factor sign-in with an authenticator app, recovery codes, an
// administrator's reset, and a company that requires two-factor sign-in. Requires the same stack and admin as
// accounting.spec.ts. The full e-mail round trip runs only when the API sends through a local test SMTP sink started
// here (E2E_SMTP_PORT, with Email__Smtp__Host=127.0.0.1, Email__Smtp__Port=<same>, Email__Smtp__EnableSsl=false on the API).
const adminEmail = process.env.E2E_ADMIN_EMAIL!;
const adminPassword = process.env.E2E_ADMIN_PASSWORD!;
const smtpPort = process.env.E2E_SMTP_PORT ? Number(process.env.E2E_SMTP_PORT) : null;
const run = Date.now().toString(36);
// Company codes must be unique: a counter, not a random number, so two companies in one run never collide.
let companySeq = 0;
const userPassword = "Security-Pass-2026";

// ------------------------------------------------------------------ TOTP (RFC 6238), as an authenticator app computes it

function base32(s: string): Buffer {
  const alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
  let bits = 0, value = 0;
  const out: number[] = [];
  for (const ch of s.replace(/\s/g, "").toUpperCase()) {
    value = (value << 5) | alphabet.indexOf(ch); bits += 5;
    if (bits >= 8) { out.push((value >>> (bits - 8)) & 0xff); bits -= 8; }
  }
  return Buffer.from(out);
}

function totp(secret: string, step: number): string {
  const counter = Buffer.alloc(8);
  counter.writeBigInt64BE(BigInt(step));
  const h = createHmac("sha1", base32(secret)).update(counter).digest();
  const o = h[h.length - 1] & 0x0f;
  return (((h[o] & 0x7f) << 24 | h[o + 1] << 16 | h[o + 2] << 8 | h[o + 3]) % 1_000_000).toString().padStart(6, "0");
}

/** A code the server has not seen yet: each step is accepted once, so successive sign-ins wait for the next step when needed. */
const lastStep = new Map<string, number>();
async function freshCode(secret: string): Promise<string> {
  for (;;) {
    const now = Math.floor(Date.now() / 30_000);
    const step = Math.max(now, (lastStep.get(secret) ?? 0) + 1);
    if (step <= now + 1) { lastStep.set(secret, step); return totp(secret, step); }
    await new Promise((r) => setTimeout(r, 2_000));
  }
}

// ------------------------------------------------------------------ helpers

async function token(request: APIRequestContext, email: string, password: string) {
  const r = await request.post("/api/v1/auth/login", { data: { email, password } });
  expect(r.status()).toBe(200);
  return { headers: { authorization: `Bearer ${(await r.json()).accessToken}` } };
}

/** A company with one member (role given) and, optionally, a second administrator. Created through the API. */
async function company(request: APIRequestContext, role: string, extraAdminEmail?: string) {
  const admin = await token(request, adminEmail, adminPassword);
  const code = `SEC${run.toUpperCase()}${++companySeq}`;
  const c = await request.post("/api/v1/companies", { ...admin, data: { code, name: `E2E Security ${code}`, stateCode: "33", requireJournalApproval: false, firstFinancialYearStart: "2026-04-01" } });
  expect(c.status()).toBe(201);
  const id = (await c.json()).id as string;
  const roles = await (await request.get(`/api/v1/companies/${id}/roles`, admin)).json() as { id: string; name: string }[];
  const roleId = (n: string) => roles.find((r) => r.name === n)!.id;
  const memberEmail = `sec-${role.toLowerCase()}-${run}-${Math.floor(Math.random() * 1e6)}@e2e.test`;
  const add = async (email: string, r: string) => expect((await request.post(`/api/v1/companies/${id}/users`, { ...admin,
    data: { email, fullName: `Sec ${r} ${run}`, initialPassword: userPassword, roles: [{ roleId: roleId(r) }] } })).status()).toBe(200);
  await add(memberEmail, role);
  if (extraAdminEmail) await add(extraAdminEmail, "Administrator");
  return { id, code, memberEmail, admin };
}

async function signIn(page: Page, email: string, password: string) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
}

async function signOut(page: Page) {
  await page.context().clearCookies();
  await page.goto("/login");
}

/** Turns two-factor on from the account page; returns the secret and the recovery codes shown once. */
async function enableFromAccount(page: Page, password: string) {
  await page.goto("/account");
  const card = page.locator(".card").filter({ has: page.getByRole("heading", { name: "Two-factor sign-in" }) });
  await card.getByRole("button", { name: "Set up two-factor sign-in" }).click();
  await card.getByLabel("Your password").fill(password);
  await card.getByRole("button", { name: "Continue" }).click();
  await expect(card.getByRole("img", { name: "QR code for your authenticator app" })).toBeVisible();
  const secret = (await card.getByTestId("totp-secret").textContent())!.trim();
  await card.getByLabel("Code from your authenticator app").fill(await freshCode(secret));
  await card.getByRole("button", { name: "Turn on" }).click();
  await expect(card.getByText("Two-factor sign-in is on.")).toBeVisible();
  const codes = (await card.getByTestId("recovery-codes").locator("li").allTextContents()).map((c) => c.trim());
  expect(codes).toHaveLength(10);
  return { secret, codes };
}

// ------------------------------------------------------------------ password reset

test("forgot password answers the same for any address and a bad reset code is refused", async ({ page, request }) => {
  const { memberEmail } = await company(request, "Viewer");
  await page.goto("/login");
  await page.getByRole("link", { name: "Forgot password?" }).click();
  await expect(page.getByRole("heading", { name: "Forgot password" })).toBeVisible();
  await page.getByLabel("Email").fill(`nobody-${run}@e2e.test`);
  await page.getByRole("button", { name: "Send reset link" }).click();
  const unknown = await page.getByRole("status").first().textContent();
  expect(unknown).toContain("If an account exists for that address");

  await page.goto("/forgot-password");
  await page.getByLabel("Email").fill(memberEmail);
  await page.getByRole("button", { name: "Send reset link" }).click();
  await expect(page.getByRole("status").first()).toHaveText(unknown!);
  if (!smtpPort) await expect(page.getByText(/This server cannot send e-mail yet/)).toBeVisible();

  await page.getByRole("link", { name: "I have a reset code" }).click();
  await page.getByLabel("Reset code").fill("not-a-real-code-000000000000000000000000000");
  await page.getByLabel(/^New password/).fill("Another-Pass-2026");
  await page.getByLabel("Confirm new password").fill("Another-Pass-2026");
  await page.getByRole("button", { name: "Set new password" }).click();
  await expect(page.getByText(/This reset link is invalid, already used or expired/)).toBeVisible();
});

test("password reset through the e-mailed link", async ({ page, request }) => {
  test.skip(!smtpPort, "Needs the API sending to the local SMTP sink (E2E_SMTP_PORT).");
  test.setTimeout(120_000);
  const mails: string[] = [];
  const sink: Server = createServer((socket) => {
    let data = false, buf = "";
    socket.write("220 sink ESMTP\r\n");
    socket.on("data", (chunk) => {
      buf += chunk.toString("latin1");
      let i: number;
      while ((i = buf.indexOf("\r\n")) >= 0) {
        const line = buf.slice(0, i); buf = buf.slice(i + 2);
        if (data) { if (line === ".") { data = false; socket.write("250 queued\r\n"); } else mails[mails.length - 1] += line + "\n"; continue; }
        if (/^EHLO/i.test(line)) socket.write("250-sink\r\n250 OK\r\n");
        else if (/^DATA/i.test(line)) { data = true; mails.push(""); socket.write("354 go\r\n"); }
        else if (/^QUIT/i.test(line)) { socket.write("221 bye\r\n"); socket.end(); }
        else socket.write("250 OK\r\n");
      }
    });
  });
  await new Promise<void>((r) => sink.listen(smtpPort!, "127.0.0.1", r));
  try {
    const { memberEmail } = await company(request, "Viewer");
    await page.goto("/forgot-password");
    await page.getByLabel("Email").fill(memberEmail);
    await page.getByRole("button", { name: "Send reset link" }).click();
    await expect(page.getByText("If an account exists for that address")).toBeVisible();
    // The e-mail worker sends within its polling interval. The body is base64 (UTF-8) after the headers.
    const decoded = () => mails.map((m) => {
      const [head, ...rest] = m.split("\n\n");
      const body = rest.join("\n\n");
      return /base64/i.test(head) ? head + "\n" + Buffer.from(body.replace(/\s/g, ""), "base64").toString("utf8") : m.replace(/=\n/g, "").replace(/=3D/g, "=");
    });
    await expect.poll(() => decoded().find((m) => m.includes("reset-password#token=") && m.includes(memberEmail)) ?? "", { timeout: 60_000 }).toContain("#token=");
    const token = /#token=([A-Za-z0-9_-]+)/.exec(decoded().find((m) => m.includes(memberEmail) && m.includes("#token="))!)![1];
    await page.goto(`/reset-password#token=${token}`);
    await expect(page.getByLabel("Reset code")).toHaveCount(0);
    await page.getByLabel(/^New password/).fill("Reset-Pass-2026x");
    await page.getByLabel("Confirm new password").fill("Reset-Pass-2026x");
    await page.getByRole("button", { name: "Set new password" }).click();
    await expect(page.getByText("Your password was reset. Sign in with the new password.")).toBeVisible();
    await signIn(page, memberEmail, "Reset-Pass-2026x");
    await page.waitForURL((u) => !u.pathname.startsWith("/login"));
    // The link worked once.
    await signOut(page);
    await page.goto(`/reset-password#token=${token}`);
    await page.getByLabel(/^New password/).fill("Reset-Pass-2026y");
    await page.getByLabel("Confirm new password").fill("Reset-Pass-2026y");
    await page.getByRole("button", { name: "Set new password" }).click();
    await expect(page.getByText(/This reset link is invalid, already used or expired/)).toBeVisible();
  } finally {
    sink.close();
  }
});

// ------------------------------------------------------------------ two-factor

test("two-factor sign-in: set up on the account page, code and recovery code at sign-in, administrator reset", async ({ page, request }) => {
  test.setTimeout(240_000);
  const { id, memberEmail } = await company(request, "Accountant");
  await signIn(page, memberEmail, userPassword);
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  const { secret, codes } = await enableFromAccount(page, userPassword);

  // The password alone is no longer enough.
  await signOut(page);
  await signIn(page, memberEmail, userPassword);
  await expect(page.getByRole("heading", { name: "Two-factor sign-in" })).toBeVisible();
  await page.getByLabel("Authentication code").fill(totp(secret, lastStep.get(secret)!)); // the code already used: refused
  await page.getByRole("button", { name: "Verify" }).click();
  await expect(page.getByText(/That code is not right/)).toBeVisible();
  await page.getByLabel("Authentication code").fill(await freshCode(secret));
  await page.getByRole("button", { name: "Verify" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));

  // A recovery code instead of the app, once.
  await signOut(page);
  await signIn(page, memberEmail, userPassword);
  await page.getByRole("button", { name: "Use a recovery code" }).click();
  await page.getByLabel("Recovery code").fill(codes[0]);
  await page.getByRole("button", { name: "Verify" }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/account");
  await expect(page.getByText("Recovery codes left: 9")).toBeVisible();

  // An administrator resets it (lost phone): the member signs in with the password only.
  await signOut(page);
  await signIn(page, adminEmail, adminPassword);
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto(`/c/${id}/users`);
  const row = page.getByRole("row").filter({ hasText: memberEmail });
  await expect(row.getByText("On", { exact: true })).toBeVisible();
  await row.getByRole("button", { name: "Reset two-factor" }).click();
  await page.getByRole("dialog").getByRole("button", { name: "Reset two-factor" }).click();
  await expect(row.getByText("Off", { exact: true })).toBeVisible();
  await signOut(page);
  await signIn(page, memberEmail, userPassword);
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
});

test("a company that requires two-factor sign-in: members set it up right after their password", async ({ page, request }) => {
  test.setTimeout(240_000);
  // The company's own administrator (not the shared e2e administrator, whose sign-in other specs rely on).
  const ownerEmail = `sec-owner-${run}@e2e.test`;
  const { id, memberEmail, admin } = await company(request, "Viewer", ownerEmail);
  const me = await (await request.get("/api/v1/auth/me", admin)).json();
  const owner = await token(request, ownerEmail, userPassword);
  expect((await request.delete(`/api/v1/companies/${id}/users/${me.user.id}`, owner)).status()).toBe(204);

  await signIn(page, ownerEmail, userPassword);
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto(`/c/${id}/settings`);
  await page.getByRole("tab", { name: "Security" }).click();
  await page.getByRole("button", { name: "Require two-factor sign-in" }).click();
  await expect(page.getByText(/Turn on two-factor sign-in for your own account first/)).toBeVisible();
  await enableFromAccount(page, userPassword);
  await page.goto(`/c/${id}/settings`);
  await page.getByRole("tab", { name: "Security" }).click();
  await page.getByRole("button", { name: "Require two-factor sign-in" }).click();
  await expect(page.getByText(/Two-factor sign-in is now required/)).toBeVisible();
  await expect(page.getByText("Require two-factor sign-in for all users: Yes")).toBeVisible();

  // The member: password, then setup, recovery codes, then in.
  await signOut(page);
  await signIn(page, memberEmail, userPassword);
  await expect(page.getByRole("heading", { name: "Set up two-factor sign-in" })).toBeVisible();
  const secret = (await page.getByTestId("totp-secret").textContent())!.trim();
  await page.getByLabel("Code from your authenticator app").fill(await freshCode(secret));
  await page.getByRole("button", { name: "Turn on and sign in" }).click();
  await expect(page.getByRole("heading", { name: "Two-factor sign-in is on" })).toBeVisible();
  await expect(page.getByTestId("recovery-codes").locator("li")).toHaveCount(10);
  await page.getByRole("button", { name: /I have saved my recovery codes/ }).click();
  await page.waitForURL((u) => !u.pathname.startsWith("/login"));
  await page.goto("/account");
  await expect(page.getByText(/Required by E2E Security/)).toBeVisible();
  await expect(page.getByRole("button", { name: "Turn off" })).toHaveCount(0);
});
