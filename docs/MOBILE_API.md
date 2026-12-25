# Vornlo — API for the mobile app

The mobile app uses the same REST API as the web app (`/api/v1/...`) with a bearer access token. Every permission is
enforced by the server exactly as for the browser; the app only decides what to show. This page covers what differs
for the app: signing in, keeping the session, devices, and version control.

## Signing in
```http
POST /api/v1/auth/mobile/login
{ "email": "...", "password": "...",
  "device": { "installationId": "<random id, 8–64 of A-Z a-z 0-9 _ ->", "deviceName": "Asha's Pixel 8",
              "platform": "android" | "ios", "appVersion": "1.2.0" } }

200 { "accessToken": "...", "expiresAt": "...", "refreshToken": "...", "refreshTokenExpiresAt": "...",
      "sessionId": "...", "user": { "id", "email", "fullName", "isSystemAdmin" } }
```
- `installationId`: generate once per installation (random UUID) and keep it in app storage. Signing in again with
  the same id replaces that installation's previous session, so reinstalling or re-signing in does not pile up sessions.
- Tokens come back in the body only; no cookie is set. Store the **refresh token in the platform's secure storage**
  (Android Keystore / iOS Keychain) and keep the access token in memory.
- Errors: `422 auth.invalid_credentials` (same message for unknown user and wrong password), `403` while the account is
  locked after repeated failures, `400 validation` for a malformed device description, `426 app.update_required` when the
  app is older than the server's minimum, `429` when sign-ins from the address are rate-limited.

### Two-factor sign-in (Phase 9)
When the account has two-factor sign-in (authenticator app, TOTP) turned on, the right password does **not** return
tokens. Instead:
```http
200 { "twoFactorRequired": true, "enrolmentRequired": false, "challengeToken": "...", "challengeExpiresAt": "..." }
```
Check for `twoFactorRequired` before reading `accessToken`. Ask for the 6-digit code (or a recovery code) and send:
```http
POST /api/v1/auth/mobile/2fa/verify
{ "challengeToken": "...", "code": "123456" }            // or { "challengeToken": "...", "recoveryCode": "ABCDE-FGHJK" }
200 same body as sign-in (tokens, session, user)
```
- The challenge lasts `TwoFactor:ChallengeMinutes` (5) and works once. Codes: RFC 6238, 30 s, 6 digits, ±1 step; each
  code is accepted once (a replay is refused). Recovery codes work once.
- Errors: `422 auth.invalid_code` (wrong or reused code: ask again), `422 auth.challenge_expired` (expired, used, a
  challenge from another endpoint, or `TwoFactor:MaxAttemptsPerChallenge` (5) wrong codes: go back to the password),
  `403` when the account is locked after `TwoFactor:MaxFailedCodes` (10) wrong codes in a row, `426` as for sign-in, `429`.
- A challenge from `mobile/login` is answered only here (`/api/v1/auth/2fa/verify` is the browser's endpoint and refuses it).
- If a company the user belongs to **requires** two-factor sign-in and the user has not set it up, `mobile/login`
  answers `422 auth.two_factor_setup_required` with a message telling the user to set it up in the web app (Your account →
  Two-factor sign-in); setup with a QR code is web-only. Sessions of such users end at their next refresh (`401`).
- Apps older than this contract read the challenge as a malformed sign-in answer; raise `Mobile__MinimumAppVersion`
  once two-factor sign-in is in use.

## Keeping the session
- Send `Authorization: Bearer <accessToken>` on every request. Access tokens last `Jwt:AccessTokenMinutes` (15).
- On `401`, refresh once and retry:
  ```http
  POST /api/v1/auth/mobile/refresh   { "refreshToken": "...", "appVersion": "1.2.0" }
  200 same body as sign-in (a NEW refresh token: replace the stored one)
  ```
  If the refresh also answers `401`, the session has ended (signed out elsewhere, password changed or reset, access
  removed, two-factor reset by an administrator or newly required by a company, expired): clear stored tokens and show the sign-in screen.
- Refresh tokens rotate on every use and a used one is rejected (with all of that session ended) when replayed after
  `Jwt:RefreshReuseGraceSeconds` (30 s). Allow only one refresh in flight at a time in the app.
- Lifetimes: a refresh token is valid for `Jwt:MobileRefreshTokenDays` (30) from its issue; the session ends after
  `Jwt:MobileSessionDays` (90) whatever the activity, and the user signs in again.
- Sign out: `POST /api/v1/auth/logout { "refreshToken": "..." }` ends this device's session only.

## Devices
| Call | Who | What |
|---|---|---|
| `GET /api/v1/auth/sessions` | the user | Their signed-in browsers and devices (`client` web/mobile, `deviceName`, `platform`, `appVersion`, `createdAt`, `lastSeenAt`, `lastIp`, `expiresAt`, `current`) |
| `DELETE /api/v1/auth/sessions/{id}` | the user | Ends one of their sessions (e.g. a lost phone) |
| `POST /api/v1/auth/sessions/revoke-others` | the user | Ends every session except the calling one |
| `GET /api/v1/companies/{c}/users/{u}/sessions` | `users.view` in the company | A member's sessions |
| `POST /api/v1/companies/{c}/users/{u}/sessions/revoke` | `users.manage` in the company | Signs the member out everywhere |

Ending a session revokes its refresh tokens and its access tokens stop working within 10 seconds (at once on the API
instance that ended it). Changing a password or removing a user's access ends all their sessions. Each user has at most
`Jwt:MaxSessionsPerUser` (20) live sessions; signing in beyond that ends the least recently used one.

## App versions
- `GET /api/v1/mobile/config` (no sign-in) → `{ "minimumAppVersion": "1.2.0" | null, "accessTokenMinutes": 15,
  "sessionDays": 90, "serverTime": "...", "requireAppLock": false, "appLockMinutes": 5, "allowScreenshots": false }`.
  Check it at start-up and ask the user to update when the app is older.
- App protection (`Mobile:RequireAppLock`, `Mobile:AppLockMinutes` 1–60, `Mobile:AllowScreenshots`) is applied by the app:
  the server cannot see the device, so these are device-side measures on top of the server's access control, never instead
  of it.
- With `Mobile:MinimumAppVersion` set, sign-in and refresh from an older app (or one that reports no version) answer
  `426 app.update_required`. Versions compare numerically (`1.10.0` > `1.9.0`); `-beta`/`+build` suffixes are ignored.

## Approvals
One inbox for everything the signed-in user may decide, under `/api/v1/companies/{companyId}/approvals`:

| Call | Answer |
|---|---|
| `GET ?kind=` | `{ items, webOnly, truncated }`. `items`: documents waiting for a decision that this user may approve, oldest first, at most 50 per kind (`truncated` when more exist), each with `kind`, `kindLabel`, `id`, `reference`, `date`, `title`, `subtitle`, `amount`, `status`, `branchCode`, `createdByName`, `createdAt`, `createdByMe`, `attachmentType` (the attachment `entityType`, or null), `step` and `pageId` (see below). `webOnly`: counts of approvals that are decided in the web app only (budgets, depreciation runs, year-end closing, supplier debit notes, contra vouchers, customer refunds, payment proposals, supplier bank accounts, standard costs, engineering changes) |
| `GET {kind}/{id}` | `{ item, fields: [{label, value}], lines: [{description, detail, amount}] }`: the summary the app shows before a decision. Values are already formatted text |
| `POST {kind}/{id}/approve` | Optional body `{ "note": "..." }` (kept for leave, advances, claims, asset transactions and every step of an approval chain). Answers the detail after the decision |
| `POST {kind}/{id}/reject` | Body `{ "reason": "..." }`, required for every kind (400 `validation` without it). Answers the detail |

Kinds: `journals`, `purchase-requisitions`, `purchase-orders`, `po-amendments`, `supplier-invoices`, `supplier-payments`,
`tds-challans`, `sales-orders`, `sales-invoices`, `customer-notes`, `stock-adjustments`, `production-orders`, `leave`, `advances`,
`reimbursements`, `asset-transactions`, `payroll`. More kinds may be added; an app can show and decide any kind it finds in `items`.

`step` is null for the ordinary approval by one person. Under an approval chain it is `{ chain, number, of, label, roleName, yourTurn }`: the step
the document waits for. The list holds only documents whose next step is this user's. Approving a step that is not the last answers the detail with
`status` still `PendingApproval` and the next `step`, usually with `yourTurn: false`: then only people with `roleName` decide.

`pageId` is the document the item belongs to when that is another one (for `po-amendments` the purchase order), otherwise null. The notification of
an amendment links to its purchase order, so the app looks up the waiting amendment by `pageId`.

The inbox adds no rules of its own: each decision goes through the same service as the web app's button, so permissions,
branch access, maker-checker (for example `403` when the person who prepared a journal tries to approve it), period locks and
posting all behave the same. A repeated approval (a retry after a lost answer) does not post twice. An unknown kind, or an id
that is not a document of that kind in this company, answers 404.

## Language of messages
The texts the server writes (the `title` of an error, reasons, notifications) are in English unless the request names another language:
`Accept-Language: ta` (one of `hi ta te kn ml mr gu bn ar es fr de zh`), or `*` for the default language of the company. The app does
not send this header yet, so it gets English. The `code` of an error is the same in every language: decide by `code`, show `title`.
PDF and Excel files are always in English.

## What else the app uses
The web app's API, with the same permissions: `GET /api/v1/auth/me` (companies and permissions), `GET /companies/{id}`
(financial-year start), the executive dashboard `GET /companies/{id}/reports/executive?from=&to=`, notifications
(`/notifications`, `/notifications/summary`, mark read) and attachments (`/attachments?entityType=&entityId=`, download,
upload). Push notifications are not part of the server yet: the app reads notifications when opened and on refresh until a
push provider (with its own credentials) is chosen.
