#!/usr/bin/env bash
# Pro ERP v1.0.0 — Go-Live Preflight Verification Script
# Validates a staging or production env file and host readiness without printing secret values.
# Usage: ./scripts/preflight-v1.sh deploy/env/production.env [--production]
set -euo pipefail

ENV_FILE="${1:-}"
MODE="${2:-}"

if [[ -z "$ENV_FILE" || ! -f "$ENV_FILE" ]]; then
  echo "Usage: $0 <path-to-env-file> [--production]" >&2
  exit 2
fi

PASS=0
FAIL=0
WARN=0

ok()   { echo "  [PASS] $1"; PASS=$((PASS + 1)); }
warn() { echo "  [WARN] $1"; WARN=$((WARN + 1)); }
fail() { echo "  [FAIL] $1"; FAIL=$((FAIL + 1)); }

echo "=== Pro ERP v1.0.0 Preflight Check: $ENV_FILE ==="

# 1. File permissions (must not be world-readable).
PERM=$(stat -c "%a" "$ENV_FILE" 2>/dev/null || stat -f "%Lp" "$ENV_FILE")
if [[ "$PERM" == "600" || "$PERM" == "400" ]]; then
  ok "Env file permissions restricted ($PERM)"
else
  warn "Env file permissions are $PERM — recommend: chmod 600 $ENV_FILE"
fi

# 2. Load values safely (without echoing).
get_val() {
  local key="$1"
  grep -E "^${key}=" "$ENV_FILE" | tail -n 1 | cut -d= -f2- | sed 's/^[[:space:]]*//;s/[[:space:]]*$//'
}

# 3. Check for placeholder values.
if grep -qi "change-me" "$ENV_FILE"; then
  fail "File still contains 'change-me' placeholder value(s)"
else
  ok "No 'change-me' placeholders detected"
fi

DOMAIN=$(get_val RAJEX_DOMAIN)
TLS=$(get_val RAJEX_TLS)
PG_PW=$(get_val POSTGRES_PASSWORD)
JWT=$(get_val JWT_SIGNING_KEY)
BACKUP_DIR=$(get_val RAJEX_BACKUP_DIR)
BOOT_PW=$(get_val BOOTSTRAP_ADMIN_PASSWORD)
SMTP_HOST=$(get_val SMTP_HOST)
SMTP_FROM=$(get_val SMTP_FROM)

[[ -n "$DOMAIN" && "$DOMAIN" != "erp.example.com" ]] && ok "RAJEX_DOMAIN configured ($DOMAIN)" || fail "RAJEX_DOMAIN missing or still erp.example.com"

if [[ "$MODE" == "--production" ]]; then
  if [[ "$TLS" == *"@"* && "$TLS" != "internal" ]]; then
    ok "RAJEX_TLS set to ACME e-mail for Let's Encrypt"
  else
    fail "Production RAJEX_TLS must be a real e-mail address (got '$TLS')"
  fi
else
  [[ -n "$TLS" ]] && ok "RAJEX_TLS set ($TLS)" || fail "RAJEX_TLS is empty"
fi

if [[ "${#PG_PW}" -ge 16 ]]; then
  ok "POSTGRES_PASSWORD length >= 16 chars"
else
  fail "POSTGRES_PASSWORD must be at least 16 characters"
fi

if [[ "${#JWT}" -ge 32 ]]; then
  ok "JWT_SIGNING_KEY length >= 32 bytes"
else
  fail "JWT_SIGNING_KEY must be at least 32 bytes (use: openssl rand -base64 48)"
fi

if [[ -n "$BOOT_PW" ]]; then
  warn "BOOTSTRAP_ADMIN_PASSWORD is set — remember to remove it from $ENV_FILE right after initial bootstrap"
else
  ok "BOOTSTRAP_ADMIN_PASSWORD not left set"
fi

if [[ -n "$SMTP_HOST" && -z "$SMTP_FROM" ]]; then
  fail "SMTP_HOST is set without SMTP_FROM (API will refuse to start)"
elif [[ -n "$SMTP_HOST" ]]; then
  ok "SMTP relay configured ($SMTP_HOST)"
else
  warn "SMTP relay not configured (password reset & notification e-mails stay queued)"
fi

if [[ -n "$BACKUP_DIR" ]]; then
  if [[ -d "$BACKUP_DIR" && -w "$BACKUP_DIR" ]]; then
    ok "Backup directory exists and is writable ($BACKUP_DIR)"
  else
    warn "Backup directory '$BACKUP_DIR' does not exist yet or is not writable on this host"
  fi
else
  fail "RAJEX_BACKUP_DIR is empty"
fi

# 4. Docker & Compose availability.
if command -v docker >/dev/null 2>&1 && docker compose version >/dev/null 2>&1; then
  ok "Docker and Docker Compose plugin available"
else
  fail "Docker or Docker Compose plugin missing"
fi

echo "=== Summary: $PASS passed, $WARN warnings, $FAIL failed ==="
[[ "$FAIL" -eq 0 ]]
