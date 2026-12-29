#!/usr/bin/env bash
# VORNLO ERP — Interactive VPS Connector Setup Helper (/opt/pro-erp)
# Safely configures SMTP Email, Gemini/OpenAI AI & OCR, Google Drive Offsite Backup,
# S3/Cloudflare R2 Storage, and GST GSP Gateway in /opt/pro-erp/.env without touching
# POSTGRES_PASSWORD, JWT_SIGNING_KEY, or DineCorePOS.
#
# Usage on Hostinger VPS Browser Terminal / SSH:
#   bash /opt/pro-erp/scripts/setup-vps-connectors.sh

set -euo pipefail

APP_DIR="${VORNLO_APP_DIR:-/opt/pro-erp}"
ENV_FILE="${APP_DIR}/.env"

if [ ! -f "${ENV_FILE}" ]; then
  echo "ERROR: ${ENV_FILE} not found. Run this script on the VORNLO VPS inside /opt/pro-erp." >&2
  exit 1
fi

# Safely write or replace KEY='value' in ENV_FILE (single-quoted so $ and # are preserved literally in Docker Compose).
set_env() {
  local key="$1"
  local val="$2"
  local tmp
  tmp="$(mktemp)"
  awk -v k="${key}" 'index($0, k "=") != 1 && index($0, "export " k "=") != 1 { print }' "${ENV_FILE}" > "${tmp}"
  if [[ "${val}" == *"'"* ]]; then
    local dq="${val//\\/\\\\}"
    dq="${dq//\"/\\\"}"
    dq="${dq//\$/\$\$}"
    printf '%s="%s"\n' "${key}" "${dq}" >> "${tmp}"
  else
    printf "%s='%s'\n" "${key}" "${val}" >> "${tmp}"
  fi
  mv "${tmp}" "${ENV_FILE}"
  chmod 600 "${ENV_FILE}"
}

# Remove/disable a key from ENV_FILE cleanly.
unset_env() {
  local key="$1"
  local tmp
  tmp="$(mktemp)"
  awk -v k="${key}" 'index($0, k "=") != 1 && index($0, "export " k "=") != 1 { print }' "${ENV_FILE}" > "${tmp}"
  mv "${tmp}" "${ENV_FILE}"
  chmod 600 "${ENV_FILE}"
}

ask_yes() {
  local prompt="$1"
  local ans=""
  read -r -p "${prompt} [y/N]: " ans
  case "${ans}" in
    y|Y|yes|YES) return 0 ;;
    *) return 1 ;;
  esac
}

prompt_val() {
  local label="$1"
  local def="${2:-}"
  local val=""
  if [ -n "${def}" ]; then
    read -r -p "  ${label} [${def}]: " val
    printf '%s' "${val:-${def}}"
  else
    read -r -p "  ${label}: " val
    printf '%s' "${val}"
  fi
}

prompt_secret() {
  local label="$1"
  local val=""
  read -r -s -p "  ${label} (hidden): " val
  echo >&2
  printf '%s' "${val}"
}

echo "================================================================"
echo "  VORNLO ERP — VPS Connector Setup (${APP_DIR})"
echo "  Secrets stay ONLY on this server (chmod 600 ${ENV_FILE})."
echo "================================================================"
echo

BACKUP_ENV="${ENV_FILE}.bak.$(date -u +%Y%m%dT%H%M%SZ)"
cp "${ENV_FILE}" "${BACKUP_ENV}"
chmod 600 "${BACKUP_ENV}"
echo "==> Backed up existing .env to ${BACKUP_ENV}"
echo

CHANGED_ENV=0

# 1. SMTP Email
if ask_yes "1) Configure SMTP E-mail (Forgot Password, Alerts, Scheduled Reports)?"; then
  SMTP_HOST="$(prompt_val "SMTP Host (e.g. smtp.hostinger.com / smtp.zoho.in / smtp.gmail.com)")"
  SMTP_PORT="$(prompt_val "SMTP Port (STARTTLS 587 required)" "587")"
  SMTP_FROM="$(prompt_val "From email address" "no-reply@vornloerp.com")"
  SMTP_FROM_NAME="$(prompt_val "From display name" "Vornlo ERP")"
  SMTP_USERNAME="$(prompt_val "SMTP Username" "${SMTP_FROM}")"
  SMTP_PASSWORD="$(prompt_secret "SMTP Password / App Password")"
  APP_BASE_URL="$(prompt_val "Public ERP URL for email links" "https://vornloerp.com")"

  set_env "SMTP_HOST" "${SMTP_HOST}"
  set_env "SMTP_PORT" "${SMTP_PORT}"
  set_env "SMTP_FROM" "${SMTP_FROM}"
  set_env "SMTP_FROM_NAME" "${SMTP_FROM_NAME}"
  set_env "SMTP_USERNAME" "${SMTP_USERNAME}"
  set_env "SMTP_PASSWORD" "${SMTP_PASSWORD}"
  set_env "APP_BASE_URL" "${APP_BASE_URL}"
  CHANGED_ENV=1
  echo "  -> SMTP staged."
  echo
fi

# 2. AI Business Assistant & PDF/Photo Invoice OCR
if ask_yes "2) Configure AI Assistant & PDF/Photo Supplier Invoice OCR (Gemini / OpenAI)?"; then
  echo "  Note: Free-form questions & uploaded PDF/image bills are sent to the chosen AI provider."
  AI_PROVIDER="$(prompt_val "AI Provider (Gemini or OpenAi)" "Gemini")"
  if [ "${AI_PROVIDER}" = "OpenAi" ]; then
    AI_MODEL="$(prompt_val "Model name" "gpt-4o-mini")"
    AI_BASE_URL="$(prompt_val "Custom OpenAI-compatible Base URL (leave blank for OpenAI)" "")"
  else
    AI_MODEL="$(prompt_val "Gemini model name" "gemini-flash-latest")"
    AI_BASE_URL=""
  fi
  AI_API_KEY="$(prompt_secret "AI API Key")"

  set_env "AI_PROVIDER" "${AI_PROVIDER}"
  set_env "AI_MODEL" "${AI_MODEL}"
  set_env "AI_API_KEY" "${AI_API_KEY}"
  if [ -n "${AI_BASE_URL}" ]; then
    set_env "AI_BASE_URL" "${AI_BASE_URL}"
  else
    unset_env "AI_BASE_URL"
  fi
  CHANGED_ENV=1
  echo "  -> AI (${AI_PROVIDER} / ${AI_MODEL}) staged."
  echo
fi

# 3. Cloud Object Storage (AWS S3 / Cloudflare R2 / MinIO)
if ask_yes "3) Switch File Storage from Local VPS Disk to S3 / Cloudflare R2?"; then
  S3_ENDPOINT="$(prompt_val "S3/R2 Endpoint URL (e.g. https://<account>.r2.cloudflarestorage.com)")"
  S3_BUCKET="$(prompt_val "Bucket name" "vornlo-prod-files")"
  S3_REGION="$(prompt_val "Region (use 'auto' for Cloudflare R2)" "auto")"
  S3_KEY_PREFIX="$(prompt_val "Key prefix" "prod")"
  S3_ACCESS_KEY="$(prompt_val "Access Key ID")"
  S3_SECRET_KEY="$(prompt_secret "Secret Access Key")"

  set_env "STORAGE_PROVIDER" "S3"
  set_env "S3_ENDPOINT" "${S3_ENDPOINT}"
  set_env "S3_BUCKET" "${S3_BUCKET}"
  set_env "S3_REGION" "${S3_REGION}"
  set_env "S3_KEY_PREFIX" "${S3_KEY_PREFIX}"
  set_env "S3_ACCESS_KEY" "${S3_ACCESS_KEY}"
  set_env "S3_SECRET_KEY" "${S3_SECRET_KEY}"
  CHANGED_ENV=1
  echo "  -> S3 storage (${S3_BUCKET}) staged."
  echo
fi

# 4. Live GST E-Invoice / E-Way Bill (GSP Gateway)
if ask_yes "4) Configure GST E-Invoice / E-Way Bill GSP Gateway?"; then
  echo "  Note: Requires an authorised GSP gateway matching /einvoice/irn & /ewaybill/generate (see docs/OPS_ACTIVATION_CHECKLIST.md §4)."
  GST_PORTAL_NAME="$(prompt_val "GSP Provider Name")"
  GST_PORTAL_BASE_URL="$(prompt_val "GSP Base URL (https://...)")"
  GST_PORTAL_CLIENT_ID="$(prompt_val "GSP Client ID")"
  GST_PORTAL_CLIENT_SECRET="$(prompt_secret "GSP Client Secret")"

  set_env "GST_PORTAL_NAME" "${GST_PORTAL_NAME}"
  set_env "GST_PORTAL_BASE_URL" "${GST_PORTAL_BASE_URL}"
  set_env "GST_PORTAL_CLIENT_ID" "${GST_PORTAL_CLIENT_ID}"
  set_env "GST_PORTAL_CLIENT_SECRET" "${GST_PORTAL_CLIENT_SECRET}"
  CHANGED_ENV=1
  echo "  -> GST GSP (${GST_PORTAL_NAME}) staged."
  echo
fi

# Validate and reload API safely if .env changed
if [ "${CHANGED_ENV}" -eq 1 ]; then
  echo "==> Validating new .env settings before restarting live API..."
  cd "${APP_DIR}"
  if ! docker compose run --rm --no-deps api --migrate-only; then
    echo
    echo "ERROR: Configuration validation failed! Restoring previous working .env from ${BACKUP_ENV}..." >&2
    cp "${BACKUP_ENV}" "${ENV_FILE}"
    chmod 600 "${ENV_FILE}"
    echo "Restored previous .env cleanly. Live site was NOT disrupted." >&2
    exit 1
  fi
  echo "==> Validation passed! Reloading API container safely..."
  docker compose up -d --no-deps --wait api
  echo "==> API is healthy with the new connector settings!"
  echo
else
  echo "==> No .env changes requested; removing unused backup ${BACKUP_ENV}."
  rm -f "${BACKUP_ENV}"
  echo
fi

# 5. Google Drive Encrypted Off-Site Backups
if ask_yes "5) Run Google Drive Encrypted Off-Site Backup setup now?"; then
  echo "  Make sure you have deployed deploy/backup/google-drive/Code.gs as a Google Apps Script web app first."
  echo "  Write down the encryption passphrase shown by the setup wizard!"
  echo
  cd "${APP_DIR}"
  docker compose --profile backup exec backup /opt/rajex/offsite.sh setup
  echo
fi

echo "================================================================"
echo "  Done! Verify inside https://vornloerp.com:"
echo "  - Administration -> API & integrations (SMTP / Storage / AI / GST)"
echo "  - Administration -> System health (Backup & Offsite timestamp)"
echo "================================================================"
