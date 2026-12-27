# VORNLO ERP — Production Ops Activation Checklist (Owner Credentials)

All code, database tables, adapters, background workers, and UI screens are already deployed and live.
External third-party connectors stay safely **off** until you add your own credentials to the VPS environment file (never commit secrets to Git).

---

## 1. E-Mail Relay (SMTP) — Password Reset, Approval Alerts & Scheduled Reports

Add to your VPS env file (`/opt/pro-erp/.env` or `deploy/env/production.env`):

```env
SMTP_HOST=smtp.yourprovider.com
SMTP_PORT=587
SMTP_FROM=no-reply@vornloerp.com
SMTP_FROM_NAME=Vornlo ERP
SMTP_USERNAME=your-smtp-user
SMTP_PASSWORD=your-smtp-password
```

Verify in ERP: **Administration → API & Integrations** → `E-mail (SMTP)` shows **Configured**.

---

## 2. Encrypted Offsite Backups to Google Drive

Follow `deploy/backup/google-drive/Code.gs` and `docs/DEPLOYMENT.md` §7:
1. Deploy `deploy/backup/google-drive/Code.gs` as a Google Apps Script web app bound to your Drive backup folder.
2. Add the Apps Script URL, token, and encryption passphrase to the VPS backup env file.
3. Run a test copy and confirm **Administration → System health** shows a green offsite timestamp.

---

## 3. Cloud Object Storage (AWS S3 / Cloudflare R2 / MinIO)

By default, attachments and DMS files are stored on the mounted VPS volume (`/data/attachments`) and backed up nightly.
To switch to S3 / Cloudflare R2:

```env
STORAGE_PROVIDER=S3
S3_ENDPOINT=https://<account-id>.r2.cloudflarestorage.com
S3_BUCKET=vornlo-prod-files
S3_REGION=auto
S3_ACCESS_KEY=your-access-key
S3_SECRET_KEY=your-secret-key
S3_KEY_PREFIX=prod
```

Verify in ERP: **Administration → API & Integrations** → `File storage` shows `S3 (vornlo-prod-files)`.

---

## 4. AI Business Assistant & Supplier Invoice PDF/Image OCR

Indian e-Invoice `.json` and `.txt` extraction works immediately with zero external keys.
To enable free-form LLM answers and PDF/image invoice OCR (e.g. Google Gemini):

```env
AI_PROVIDER=Gemini
AI_API_KEY=your-gemini-api-key
AI_MODEL=gemini-2.5-flash
```
*(Or set `AI_PROVIDER=OpenAi`, `AI_API_KEY=...`, optional `AI_BASE_URL=...`, `AI_MODEL=gpt-4o-mini`.)*

Verify in ERP: **Reports & Analytics → Business Assistant** shows **AI connected: Gemini (gemini-2.5-flash)**.

---

## 5. Live Indian GST E-Invoice / E-Way Bill (GSP Gateway)

```env
GST_PORTAL_NAME=YourGSP
GST_PORTAL_BASE_URL=https://api.your-authorised-gsp.in
GST_PORTAL_CLIENT_ID=your-client-id
GST_PORTAL_CLIENT_SECRET=your-client-secret
```

Verify in ERP: **Administration → API & Integrations** → `GST E-Invoice / GSP` shows **YourGSP**.

---

## 6. External Uptime Monitoring & Metrics

Set `METRICS_TOKEN=<random-48-char-secret>` and point UptimeRobot / BetterStack at `https://vornloerp.com` (HTTP 200 alert on downtime).
After any env change on the VPS, reload containers with:

```bash
cd /opt/pro-erp && docker compose up -d api
```
