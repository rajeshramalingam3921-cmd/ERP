# RAJEX ERP — API for the mobile app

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

## Keeping the session
- Send `Authorization: Bearer <accessToken>` on every request. Access tokens last `Jwt:AccessTokenMinutes` (15).
- On `401`, refresh once and retry:
  ```http
  POST /api/v1/auth/mobile/refresh   { "refreshToken": "...", "appVersion": "1.2.0" }
  200 same body as sign-in (a NEW refresh token: replace the stored one)
  ```
  If the refresh also answers `401`, the session has ended (signed out elsewhere, password changed, access removed,
  expired): clear stored tokens and show the sign-in screen.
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
  "sessionDays": 90, "serverTime": "..." }`. Check it at start-up and ask the user to update when the app is older.
- With `Mobile:MinimumAppVersion` set, sign-in and refresh from an older app (or one that reports no version) answer
  `426 app.update_required`. Versions compare numerically (`1.10.0` > `1.9.0`); `-beta`/`+build` suffixes are ignored.

## What the app uses
Everything else is the web app's API, with the same permissions: `GET /api/v1/auth/me` (companies and permissions),
the company dashboard, approval queues and approve/reject actions of each document type, notifications, and attachments
(download and upload). Push notifications are not part of the server yet: notifications are read by polling until a
push provider (with its own credentials) is chosen.
