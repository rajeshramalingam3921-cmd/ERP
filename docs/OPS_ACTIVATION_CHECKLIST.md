# Vornlo — switching on the optional services

E-mail, copies in Google Drive, an AI service, GST e-invoices, an object store and monitoring are built in, but **off**. The ERP
works without them. Each one needs an account or a decision that only the owner can give. This page is for the server behind
vornloerp.com (`/opt/pro-erp`); the stack in `deploy/` has the same settings in `deploy/env/production.env`.

| | Service | Worth it when | State |
|---|---|---|---|
| 1 | E-mail | users forget passwords, or want notifications, reports and payslips by mail | ready |
| 2 | Copies in Google Drive | always: without them, losing the server means losing everything | ready |
| 3 | AI service | free questions, bills as PDF or photo. **Company figures leave the server** | ready, tried with a stand-in only |
| 4 | GST e-invoice and e-way bill | your turnover makes e-invoices compulsory | **needs work first** |
| 5 | Object store (S3) | the disk of the server becomes too small | ready, not needed now |
| 6 | Monitoring from outside | you want a message when the site is down | needs no setting |

## How a setting gets into the ERP

Passwords and keys belong into the file `.env` on the server only: never into Git, a chat, an e-mail or a screenshot. The nightly
backup does not have this file, so keep them in your password manager as well.

1. On the server, open the file: `nano /opt/pro-erp/.env`
2. Add the lines of the service at the end. Put passwords and keys in **single quotes**, `SMTP_PASSWORD='…'`: without them a `$` or
   a `#` inside changes the value. Save with Ctrl+O and Enter, leave with Ctrl+X.
3. Check them and put them into effect:
   ```bash
   cd /opt/pro-erp && docker compose run --rm --no-deps api --migrate-only && docker compose up -d --no-deps --wait api
   ```
   The first half only checks. When a setting is wrong or missing it ends there with a line that names it, such as
   `Email:Smtp:From must be a valid address`, and the site goes on as it was. The second half replaces the API, and nobody can work
   for a few seconds: choose a quiet moment.
4. Look at **Administration → API & integrations**: the card of the service shows it.

**To switch one off again**: put a `#` in front of its lines and repeat step 3. A deployment checks the settings in the same way
before it replaces anything.

---

## 1. E-mail

**Without it**: nobody can reset a forgotten password alone (an administrator has to), scheduled reports have to be downloaded
by hand, payslips cannot be sent.

You need a mail account for an address of your domain, and from its provider the name of the outgoing server (SMTP).

```env
APP_BASE_URL=https://vornloerp.com
SMTP_HOST=smtp.example.com
SMTP_PORT=587
SMTP_FROM=no-reply@vornloerp.com
SMTP_FROM_NAME=Vornlo ERP
SMTP_USERNAME=no-reply@vornloerp.com
SMTP_PASSWORD='the password of the mail account'
```

- **The port is 587** (STARTTLS). Many providers name 465 first; the ERP does not support that one and says so in step 3.
- `APP_BASE_URL` is the address in the links. Without it a mail has a code to type instead.
- So that the mails do not end up as spam, add the SPF and DKIM records that the provider names to the DNS of the domain.
- Payslips that somebody has queued before go out now. Password links that have expired in the meantime do not.

**Check**: sign out, choose **Forgot password?** and enter your own address. The mail leaves the server within a minute, and its link
starts with `https://vornloerp.com`. When none arrives, look at **Administration → System health**, "E-mail outbox", and at
`docs/RUNBOOK.md` §3.5.

## 2. Copies in Google Drive

This one is **not** set up in `.env`. Follow `docs/DEPLOYMENT.md` §7, "A copy in Google Drive": put the script from
`deploy/backup/google-drive/` into your Google account, then run on the server

```bash
cd /opt/pro-erp && docker compose --profile backup exec backup /opt/rajex/offsite.sh setup
```

It asks for the address of the script and shows a passphrase. **Write the passphrase down on paper**: nobody can open the copies
without it.

**Check**: **Administration → System health** shows the time of the last copy outside the server.

## 3. AI service

**Decide first.** Without an AI service the assistant works on the server alone. With one, this leaves the server:

| When | What is sent |
|---|---|
| Somebody asks the business assistant something that it cannot answer by itself | The question, and the figures of this month's dashboard that this user may see: income and expenses, bank and cash accounts with their balances, the largest customers and suppliers with amounts, stock, production, quality, maintenance, open approvals |
| Somebody uploads a bill as PDF or photo | The whole file |

The assistant's own questions, and bills as `.json` or `.txt`, stay on the server. Nothing that the service answers is posted: a
bill that it has read is a draft for a person to check.

Read the provider's terms before you decide. Google, for example, may use what is sent with a **free** key to improve its products,
people may read it, and Google itself asks not to send confidential data with one; with billing switched on it does not use it that
way (<https://ai.google.dev/gemini-api/terms>).

```env
AI_PROVIDER=Gemini
AI_API_KEY='the key from the provider'
AI_MODEL=gemini-flash-latest
```

- `AI_MODEL` has to be the name of a model that the provider offers **today**; they replace them within a year or two.
  `gemini-flash-latest` is Google's name for whatever its current Flash model is.
- OpenAI: `AI_PROVIDER=OpenAi`, and one of its current models that reads files. Another service with the same interface: its address
  as `AI_BASE_URL`.

**Check**: the business assistant shows **AI connected: Gemini (…)**. Ask it something in your own words, and let it read one bill.
"The AI service refused the request" with HTTP 400, 401 or 403 means the key, 404 the model, 429 the limits of the account.
This was tested with a stand-in for both providers, not with a real account.

## 4. GST e-invoice and e-way bill

**Not ready to be switched on.** E-invoices go to the government through an authorised provider (GSP), and each has its own
interface. What is built sends the invoice to addresses of its own (`/einvoice/irn`, `/einvoice/irn/cancel`, `/ewaybill/generate`,
`/ewaybill/cancel`, with the headers `X-Client-Id` and `X-Client-Secret`) and has never talked to a real provider. The way there:

1. Choose a GSP and ask for access to its test system (sandbox) and its interface description.
2. The connection is fitted to that description and tried in the sandbox: an invoice, a rejected one, a cancellation, an e-way bill.
3. Only then the settings, with the access data for the real system:

```env
GST_PORTAL_NAME=name of the provider
GST_PORTAL_BASE_URL=https://address-of-the-provider
GST_PORTAL_CLIENT_ID='client id'
GST_PORTAL_CLIENT_SECRET='client secret'
```

Until then the ERP says that it is not connected, submits nothing, and invents no IRN: register e-invoices in the government's portal.

## 5. Object store (S3)

**Not needed on this server.** Attachments and documents lie on its disk, in the nightly backup and in the Google Drive copies.
New files in an object store are in **neither of the two**; the store then has to keep older versions by itself.

```env
STORAGE_PROVIDER=S3
S3_ENDPOINT=https://<account-id>.r2.cloudflarestorage.com
S3_BUCKET=name-of-the-bucket
S3_REGION=auto
S3_ACCESS_KEY='access key'
S3_SECRET_KEY='secret key'
S3_KEY_PREFIX=prod
```

- `auto` is right for Cloudflare R2. Amazon needs the real region, for example `ap-south-1`, and the endpoint of that region.
- Files from before stay on the disk and are read from there. Keep the volume.
- Going back to the disk later: first copy the files of the store into the attachment folder, under the same names without the
  prefix. Without that they cannot be opened.

**Check**: **Administration → API & integrations** shows `S3 (name-of-the-bucket)`. Then attach a file to a document and open it
again. "The file storage of this server refused the request" means a wrong key, region or bucket: `docker compose logs --tail 50 api`
has the reason of the store. This was tested with an S3-compatible server, not with Amazon or Cloudflare.

## 6. Monitoring from outside

An outside service such as UptimeRobot or Better Stack calls an address every few minutes and sends you a message when the answer
is not 200. Use this one, not the home page:

`https://vornloerp.com/api/v1/mobile/config`

The home page comes from the web server alone and stays there when nobody can sign in. This address goes through the web server
**and** the API. It does not notice when only the database is down.

`METRICS_TOKEN` is for a Prometheus server that runs on the same machine; `/metrics` cannot be reached from outside. Without
Prometheus there is nothing to set.
