# Phase 9 — Security: password reset by e-mail and two-factor sign-in

Delivers two items from the STATUS.md "Known limitations" list: *Password reset by email is not implemented* and
*Multi-factor authentication is not implemented*. Migration: `P9Security` (new tables only, no permission changes —
the features use the existing `users.view`, `users.manage`, `company.view` and `company.manage` permissions).

| Area | Delivered |
|---|---|
| Forgot password | "Forgot password?" on the sign-in page → e-mail address → **always the same answer** (`202`, same body for unknown, inactive and real accounts; no account enumeration). The answer also says, server-wide, whether an e-mail provider is configured |
| Reset token | 256-bit random, single-use, only its **SHA-256 hash** stored; expires after `PasswordReset:TokenMinutes` (default 30, 5–1440). A newer request ends older unused tokens and withdraws their still-queued e-mails; a password change or reset ends all open tokens. Use is claimed with a conditional update, so two concurrent uses cannot both succeed |
| Limits | Per client address: `RateLimits:PasswordResetPerHour` (default 10, `429`). Per account: `PasswordReset:MaxPerAccountPerHour` (default 3) — further requests get the same answer, send nothing and are audited (`auth.password_reset_throttled`) |
| E-mail | Queued in the existing outbox (`email_messages`, no company) and sent by the e-mail worker through the configured SMTP sender, with its retries. **With no provider configured the message stays `Pending`** — nothing is marked sent, and the page tells the user the server cannot send e-mail yet. The link is `<Notifications:AppBaseUrl>/reset-password#token=…` (token in the URL fragment: never sent to a server or in a referrer); without `AppBaseUrl` the e-mail carries the code to type on the reset page ("I have a reset code") |
| Reset page | `/reset-password`: new password + confirmation, **same password policy** as everywhere (`password.too_short`/`too_weak`…; a refused password leaves the token usable). Success: password set, failed-login counter and lock-out cleared, **every session and refresh token of the user revoked** (browsers and devices), audited `auth.password_reset`. Invalid, used or expired → `422 password_reset.invalid`. A reset does not turn off two-factor sign-in |
| Two-factor (TOTP) | RFC 6238: HMAC-SHA1, 30-second steps, 6 digits, ±1 step window. Each code is accepted **once** (last accepted step stored; conditional update, so even concurrent replays fail). 160-bit secrets |
| Enrolment | Account page → *Two-factor sign-in* → password asked again → QR code of the `otpauth://` URI (**generated on the server with QRCoder, MIT; no outside service**) plus the Base32 key to type → confirm with a code before it is on → **10 one-time recovery codes**, shown once (copy/download), stored as SHA-256 hashes. An unconfirmed setup expires after `TwoFactor:SetupMinutes` (30) |
| Secret at rest | Encrypted with **ASP.NET Core Data Protection** (purpose `Rajex.TwoFactor.Secret.v1`, application name `rajex-erp`). Never returned after setup and never shown to administrators |
| Two-step sign-in | Password right + two-factor on → no tokens and no cookie; the answer is `{ twoFactorRequired, enrolmentRequired, challengeToken, challengeExpiresAt }`. The challenge (hash stored, single use, `TwoFactor:ChallengeMinutes` = 5) is answered with a code or a recovery code: `POST auth/2fa/verify` (browser: cookie + access token) or `POST auth/mobile/2fa/verify` (app: tokens in the body). A challenge is bound to the client type it was issued for |
| Lock-out | `TwoFactor:MaxAttemptsPerChallenge` (5) wrong codes end the challenge (password again); `TwoFactor:MaxFailedCodes` (10) wrong codes in a row lock the account for `Jwt:LockoutMinutes` and end open challenges (`auth.locked_out` with reason). The sign-in endpoints keep the existing per-address `auth` rate limit |
| Turn off / new codes | Needs the **password and a current code** (or a recovery code to turn off). New recovery codes replace all old ones. Turning off is refused while a company requires two-factor (`two_factor.required_by_company`) |
| Administrator reset | Users page → *Two-factor* column (on/off) and **Reset two-factor** (`users.manage`, member of the company, not oneself): removes the authenticator and recovery codes, ends open challenges and **signs the user out everywhere**; audited on the company (`user.two_factor_reset`) without any secret. `users.view` sees the on/off list only |
| Company requirement | Company setup → **Security** tab: "Require two-factor sign-in for all users" (`company.manage`; view with `company.view`). Turning it on needs the administrator's own two-factor first (`two_factor.enable_own_first`) and **ends the sessions of members without it**. Enforced on the server: a member without two-factor gets an *enrolment* challenge after the password (web: QR, code, recovery codes, then signed in); a refresh by such a user (e.g. added to the company later) ends the session (`401`). Audited `company.security_policy_changed` with before/after |
| Mobile app | Sign-in handles the challenge: a **code screen** (authentication code, "Use a recovery code", back); an expired/exhausted challenge returns to the password with the server's message; a company that requires setup shows the server's message (setup is done on the web). App lock and session behaviour unchanged (the lock starts only once tokens are issued) |
| Audit | `auth.password_reset_requested`, `auth.password_reset_throttled`, `auth.password_reset`, `auth.password_verified`, `auth.two_factor_setup_started`, `auth.two_factor_enabled`, `auth.two_factor_verified` (method), `auth.two_factor_failed`, `auth.two_factor_disabled`, `auth.two_factor_recovery_codes_replaced`, `auth.session_ended_two_factor_required`, `user.two_factor_reset`, `company.security_policy_changed` |
| Fix found by testing | The browser suite showed a refresh token rotation that could be split by an aborted request (page reload): the old token was marked rotated but its replacement never stored, so the next refresh looked like token theft and ended the session. Rotation and the new token now commit in one transaction |

## API

| Endpoint | Notes |
|---|---|
| `POST auth/login`, `POST auth/mobile/login` | Unchanged for accounts without two-factor; otherwise the challenge body above. Mobile: `422 auth.two_factor_setup_required` when a company requires setup |
| `POST auth/2fa/verify` · `POST auth/mobile/2fa/verify` | `{ challengeToken, code? , recoveryCode? }` |
| `POST auth/2fa/enrol/start` · `POST auth/2fa/enrol/confirm` | Forced setup during a browser sign-in: `{ challengeToken }` → `{ secret, otpAuthUri, qrCodeDataUrl }`; `{ challengeToken, code }` → `{ recoveryCodes, auth }` |
| `GET auth/2fa` | `{ enabled, enabledAt, recoveryCodesLeft, requiredBy[], available, setupPending }` |
| `POST auth/2fa/setup` `{password}` · `enable` `{code}` · `disable` `{password, code?, recoveryCode?}` · `recovery-codes` `{password, code}` | Own account |
| `POST auth/password-reset/request` `{email}` → `202 { message, emailConfigured }` · `POST auth/password-reset/confirm` `{token, newPassword}` → `204` | Anonymous |
| `GET companies/{id}/users/two-factor` · `POST companies/{id}/users/{userId}/two-factor/reset` | `users.view` / `users.manage` |
| `GET/PUT companies/{id}/security-policy` `{ requireTwoFactor }` | `company.view` / `company.manage` |

Error codes: `auth.invalid_code`, `auth.challenge_expired`, `auth.two_factor_setup_required`, `two_factor.already_enabled`,
`two_factor.setup_expired`, `two_factor.not_enabled`, `two_factor.required_by_company`, `two_factor.self_reset`,
`two_factor.enable_own_first`, `password.current_invalid`, `password_reset.invalid`, `503 two_factor.unavailable`.

## Deployment: Data Protection keys (required for two-factor)

The key ring that encrypts the TOTP secrets must **survive restarts and be shared by every API instance**:
`DataProtection__KeysPath=<persistent directory>`. The compose files set it to `/data/attachments/.dataprotection-keys`
(on the attachment volume, so it is kept across upgrades and is included in `files.tar.gz` of every backup set — the
attachment checks ignore it). CI's e2e job sets it to a temp folder. Development and Testing fall back to
`App_Data/keys` under the content root. In any other environment **without a path, two-factor setup is refused**
(`503 two_factor.unavailable`, the account page and the Security tab say so) because keys kept in memory would be lost on
restart and lock every enrolled user out.

The API writes the folder as 0750 and the key files as 0640 (owner `app`, uid/gid 1654), and existing owner-only key
files are opened up to the group at startup (`BackupReadableKeyRepository`). The backup container joins group 1654
(`group_add` in `deploy/compose.yml`) so the backup can read them; other users cannot. Without this the backup's
`tar` failed on the owner-only key files, which also stopped every upgrade (an upgrade takes a backup first). The
deployment test caught it and now passes.

- Losing the key ring makes all stored secrets unreadable: affected users get `503` at the code step until an
  administrator resets their two-factor (they then set it up again). Restore the key directory together with the database.
- The keys are stored unencrypted in that directory (ASP.NET logs "No XML encryptor configured"). Protect the volume and
  backups as secrets; a certificate- or KMS-based key encryptor (`ProtectKeysWith…`) can be added where the host has one.
- Password reset needs a working SMTP relay (`Email__Smtp__*`) and `Notifications__AppBaseUrl` for clickable links.

## Left out (and why)

- **SMS/e-mail one-time codes, WebAuthn/passkeys, "remember this device"**: not asked for; SMS needs a paid provider.
- **Two-factor setup inside the mobile app**: the app answers challenges; setup (QR scan) is on the web, and the app says so.
- **Expiry of queued reset e-mails by the dispatcher**: the shared e-mail dispatcher was not changed. A reset e-mail
  still queued when SMTP is configured later is withdrawn when the user asks again or changes/resets the password;
  otherwise it may be sent after its link has expired (the link then shows "invalid or expired"; the e-mail states its expiry time).
- No new permissions: existing user/company permissions cover the administration screens.

## Known limitations

- Response time of "forgot password" is not padded: a known address does a few more database writes than an unknown one.
- The per-address limits are per API instance (in-memory rate limiter, as for sign-in); the per-account limit is in the database.
- An administrator of any company the user belongs to can reset the user's two-factor (the account is global), as with "sign out of all devices".
- Old app versions cannot complete a two-factor sign-in; raise `Mobile__MinimumAppVersion` when two-factor is in use.

## Tests run (results seen)

| Suite | Result |
|---|---|
| Backend `dotnet test` (full, PostgreSQL) | **319 passed**, 0 failed (300 existing + 19 new), run again after the refresh-rotation fix: 319 passed |
| New backend tests | `SecurityTests` (10 integration: reset flow and single use, no-provider queue, per-account limit and supersede, per-address 429, TOTP setup/sign-in/replay/recovery/expiry, challenge exhaustion and lock-out, disable and new codes, mobile two-step, administrator reset and permissions, company requirement incl. enrolment and refresh enforcement) + `TotpTests` (9 unit incl. RFC 6238 vectors) |
| `dotnet build -warnaserror` | 0 warnings |
| Frontend `npm run lint`, `npx tsc --noEmit`, `npm run build` | clean |
| Playwright `p9-security.spec.ts` | 4/4 passed with the API sending to a local SMTP sink (`E2E_SMTP_PORT`); without it the e-mail round trip is skipped (as in CI) and the other 3 pass |
| Playwright full suite (fresh database, CI-like settings) | **22 passed, 1 skipped** (the SMTP round trip). With SMTP configured for the whole run, `notifications.spec.ts` fails by design (it asserts "No e-mail provider is set up"), so the SMTP round trip is run on its own |
| Flutter `flutter analyze` / `flutter test` | no issues / **45 passed**, 12 live skipped (3 new tests) |
| Flutter live tests against the published API | **12/12 passed** (1 new: two-step sign-in with a real TOTP) |
