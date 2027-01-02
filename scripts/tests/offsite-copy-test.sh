#!/usr/bin/env bash
# Tests of the encrypted copy outside the server (deploy/backup/offsite.sh), from the set-up to a restore from a downloaded copy.
# Google is a stand-in that runs the real script of the owner's Google account (google-stand-in.mjs). The source database is only
# read; the one database this test creates is dropped at the end.
#
# Usage: PGHOST=… PGUSER=… PGPASSWORD=… RAJEX_STORAGE_PATH=<source attachment dir> ./offsite-copy-test.sh <source-database>
set -uo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
export PGDATABASE="${1:?usage: offsite-copy-test.sh <source-database>}"
work="$(mktemp -d "${TMPDIR:-/tmp}/rajex-offsite.XXXXXX")"
restored="rajex_offtest_$(date -u +%H%M%S)$$"
passed=0; failed=0
pass() { echo "PASS  $1"; passed=$((passed + 1)); }
fail() { echo "FAIL  $1"; failed=$((failed + 1)); [[ -z "${2:-}" ]] || sed 's/^/      /' <<< "$2"; }
check() { if [[ "$2" == "$3" ]]; then pass "$1"; else fail "$1 (got '$2', expected '$3')"; fi; }
until_true() { local end=$((SECONDS + $1)); while (( SECONDS < end )); do "${@:2}" && return 0; /bin/sleep 0.2; done; return 1; }
cleanup() {
  kill "${google_pid:-}" "${service_pid:-}" 2> /dev/null
  psql -X -d postgres -qc "DROP DATABASE IF EXISTS \"$restored\"" 2> /dev/null
  rm -rf "$work"
}
trap cleanup EXIT

# ---- Google, and curl that finds it there; pauses between two tries are short
drive="$work/drive"; mkdir -p "$drive" "$work/curl" "$work/bin" "$work/opt" "$work/logs"
openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj "/CN=Stand-in for Google" -keyout "$work/google.key" -out "$work/google.pem" \
  -addext "subjectAltName=DNS:script.google.com,DNS:script.googleusercontent.com,DNS:accounts.google.com" 2> /dev/null
node "$root/scripts/tests/google-stand-in.mjs" 0 "$work/google.pem" "$work/google.key" "$drive" > "$work/google.log" 2>&1 & google_pid=$!
until_true 20 grep -q 'on port' "$work/google.log" || { echo "The stand-in for Google does not start:" >&2; cat "$work/google.log" >&2; exit 2; }
port="$(sed -n 's/.*on port //p' "$work/google.log")"
{ printf 'noproxy = "*"\ncacert = "%s"\n' "$work/google.pem"
  for h in script.google.com script.googleusercontent.com accounts.google.com; do printf 'connect-to = "%s:443:127.0.0.1:%s"\n' "$h" "$port"; done
} > "$work/curl/.curlrc"
printf '#!/bin/sh\nexec /bin/sleep 0.2\n' > "$work/bin/sleep"; chmod +x "$work/bin/sleep"
export CURL_HOME="$work/curl" PATH="$work/bin:$PATH"
url="https://script.google.com/macros/s/AKfycbx_secret-address_0123456789/exec"
google() { if [[ -n "$1" ]]; then echo "$1" > "$drive/mode"; else rm -f "$drive/mode"; fi; }   # what goes wrong there
copies() { ls "$drive" | grep -v -e '^mode$' -e '^trash$'; }

# ---- the server: the scripts in one folder, as in the image of the backup service, and a folder for the backups
cp "$root"/scripts/{backup,restore,verify-restore,backup-drill}.sh "$root"/deploy/backup/{run,offsite}.sh "$work/opt/"
server="$work/server"
at() { local folder="$1"; mkdir -p "$folder/tmp"; shift; env RAJEX_BACKUP_DIR="$folder" TMPDIR="$folder/tmp" "$@"; }
runs=0
run() { runs=$((runs + 1)); out="$work/logs/$runs"; "$@" > "$out" 2>&1; }   # its output is in $out
ends() {   # ends <name> <exit code> <expected in the output> <command...>
  run "${@:4}"; local got=$?
  if [[ $got == "$2" ]] && grep -qF -- "$3" "$out"; then pass "$1"; else fail "$1 (exit $got, expected $2 and '$3')" "$(cat "$out")"; fi
}
newest() { ls "$server/sets" | tail -n 1; }
backup() { at "$server" "$work/opt/run.sh" backup-now > "$work/logs/backup" 2>&1 || fail "a backup" "$(cat "$work/logs/backup")"; }
# setup <folder> <address> [what is typed as the passphrase, "right" for the one that was shown]...
setup() {
  local keys="$work/keys" typed="" shown pid code; rm -f "$keys"; mkfifo "$keys"
  at "$1" "$work/opt/offsite.sh" setup < "$keys" & pid=$!
  exec 8> "$keys"; echo "$2" >&8
  for typed in "${@:3}"; do
    until_true 20 grep -q 'Write this passphrase down' "$out"
    shown="$(sed -n 's/^    \([A-Z0-9-]*\)$/\1/p' "$out")"
    if [[ "$typed" == right ]]; then echo "$shown" | tr 'A-Z-' 'a-z ' >&8; else echo "$typed" >&8; fi
  done
  exec 8>&-; wait "$pid"; code=$?
  passphrase="${shown:-$passphrase}"; return $code
}
passphrase=""

# ---- 1. set-up
ends "no set-up before there is a backup" 1 "There is no backup yet" setup "$server" "$url"
backup
ends "another address is refused" 1 "This is not the address of a web app" setup "$server" "https://example.com/macros/s/AKfycbx_0123456789abcdefgh/exec"
google signin; ends "a web app for people with a Google account only" 1 '"Who has access" has to be "Anyone"' setup "$server" "$url"
google gone; ends "a deployment that is gone" 1 "This is not the answer of the script (status 404)" setup "$server" "$url"
google ""; ends "a passphrase that was not written down" 1 "That is not the same. Nothing was changed." setup "$server" "$url" one two three
google "full 2-"; ends "a Google Drive without space" 1 "Google answers: API call to drive.files.create failed with error: The user's Drive storage quota has been exceeded." setup "$server" "$url" right
google "changed 2-"; ends "a Google Drive that stores something else" 1 "The file did not arrive as it was sent." setup "$server" "$url" right
google ""
[[ -z "$(copies)" && ! -e "$server/offsite" && ! -e "$server/offsite.new" && ! -e "$server/.last-offsite" ]] && pass "a set-up that did not work leaves nothing behind" \
  || fail "a set-up that did not work leaves nothing behind" "$(copies; ls -A "$server" "$server/offsite" 2> /dev/null)"
ends "set-up, the passphrase typed in small letters with one mistake before" 0 "Copy in Google Drive: $(newest)" setup "$server" "$url" mistake right
[[ "$passphrase" =~ ^([A-HJ-NP-Z2-9]{5}-){4}[A-HJ-NP-Z2-9]{5}$ ]] && pass "the passphrase has 25 random characters" || fail "the passphrase has 25 random characters (${#passphrase})"
check "only the service can read the address and the passphrase" "$(stat -c %a "$server/offsite" "$server/offsite/address" "$server/offsite/passphrase" | xargs)" "700 600 600"
[[ "$(cat "$server/.last-offsite")" -ge "$(cat "$server/.last-backup")" && "$(stat -c %a "$server/.last-offsite")" == 644 ]] && pass "the application can read when" || fail "the application can read when"

# ---- 2. the copy: nobody can read it without the passphrase, and with it gpg and tar are enough
copy="$drive/$(copies)"
if grep -qaE 'PGDMP|manifest|SHA256SUMS|dataprotection' "$copy"; then fail "the copy is encrypted"; else pass "the copy is encrypted"; fi
mkdir "$work/by-hand"
echo "$passphrase" | gpg --batch --quiet --pinentry-mode loopback --passphrase-fd 0 --decrypt "$copy" 2> /dev/null | tar -C "$work/by-hand" -xf -
diff -r "$server/sets/$(newest)" "$work/by-hand/$(newest)" > "$work/logs/diff" 2>&1 && pass "gpg and tar open it, and it is the backup set" || fail "gpg and tar open it, and it is the backup set" "$(cat "$work/logs/diff")"

# ---- 3. the service copies every backup by itself, and tries again when Google did not take it
env RAJEX_BACKUP_DIR="$server" TMPDIR="$server/tmp" RAJEX_BACKUP_AT="$(date -u -d '+12 hours' +%H:%M)" RAJEX_DRILL_WEEKDAY="$(date -u -d '+12 hours' +%u)" \
  RAJEX_BACKUP_RETRY_SECONDS=1 "$work/opt/run.sh" schedule > "$work/logs/service" 2>&1 & service_pid=$!
before="$(cat "$server/.last-offsite")"
/bin/sleep 1.1; google full; backup
until_true 40 grep -q 'COPY FAILED' "$work/logs/service" && pass "a copy that failed is told in the log" || fail "a copy that failed is told in the log" "$(cat "$work/logs/service")"
check "and does not count" "$(copies | wc -l) $(cat "$server/.last-offsite")" "1 $before"
waiting="$(ls "$server/offsite/out")"; google ""
arrived() { [[ -e "$drive/$1" ]]; }
until_true 40 arrived "$waiting" && pass "it is sent later, by itself" || fail "it is sent later, by itself" "$(cat "$work/logs/service")"
until_true 10 test ! -e "$server/offsite/out/$waiting"
[[ "$waiting" == "$(newest)".* && "$(cat "$server/.last-offsite")" -gt "$before" && -z "$(ls "$server/offsite/out")" ]] && pass "and counts then" || fail "and counts then"
kill "$service_pid"; wait "$service_pid" 2> /dev/null

# ---- 4. a large backup goes in parts
mkdir "$work/attachments"; cp -r "${RAJEX_STORAGE_PATH:?}/." "$work/attachments/"; head -c 9000000 /dev/urandom > "$work/attachments/large"
export RAJEX_STORAGE_PATH="$work/attachments"
send() { at "$server" "$work/opt/offsite.sh" send; }
parts() { copies | grep -c "^$(newest)\..*-of-003$"; }
/bin/sleep 1.1; backup; google "cut 2-2"
ends "an answer that is lost on the way" 0 "Copy in Google Drive: $(newest)" send
check "nothing is stored twice" "$(parts)" "3"
/bin/sleep 1.1; backup; google "cut 2-"
ends "a connection that breaks in the middle" 1 ".002-of-003 did not reach Google Drive" send
google ""; ends "is made up for" 0 "Copy in Google Drive: $(newest)" send
check "with the parts of one and the same file" "$(parts) $(copies | grep "^$(newest)" | cut -d. -f2 | sort -u | wc -l)" "3 1"
/bin/sleep 1.1; backup; missed="$(newest)"; google full; run send; /bin/sleep 1.1; backup; google ""
touch -d '-40 days' "$server/sets/$(newest)"   # for part 5, where it is opened again
ends "a newer backup takes the place of one that has not arrived" 0 "Copy in Google Drive: $(newest)" send
check "which is not sent any more" "$(copies | grep -c "^$missed") $(ls "$server/offsite/out" | wc -l)" "0 0"
ends "no copy when the disk would run low" 1 "Not enough disk space, no copy made" at "$server" env RAJEX_BACKUP_MIN_FREE_MB=999999999 "$work/opt/offsite.sh" send
cp -r "$server" "$work/damaged"; printf x >> "$work/damaged/sets/$(newest)/database.dump"
ends "no copy of a damaged backup" 1 "The backup set $(newest) is damaged" at "$work/damaged" "$work/opt/offsite.sh" send

# ---- 5. the server is lost: a new one, the downloaded copy and the passphrase
new="$work/new-server"; mkdir "$work/download" "$new"; cp "$drive/$(newest)".* "$work/download/"
part="$(ls "$work/download/"* | head -n 1)"
open() { at "$new" "$work/opt/offsite.sh" open "$@"; }
# turn_over <file> <position>: that byte becomes another one. A letter of our own choice is there already in one file of 256, which is encrypted anew each time.
turn_over() { printf "\\$(printf %o $((255 - $(od -An -tu1 -j "$2" -N 1 "$1"))))" | dd of="$1" bs=1 seek="$2" conv=notrunc status=none; }
mkdir "$work/incomplete"; cp "$part" "${part/001-of/003-of}" "$work/incomplete/"
ends "a part is missing" 1 "Not all parts are here: 2 of 3" open "$work/incomplete/$(basename "$part")" < /dev/null
ends "another passphrase" 1 "It does not open" open "$part" <<< "AAAAA-BBBBB-CCCCC-DDDDD-EEEEE"
cp -r "$work/download" "$work/broken"; turn_over "$work/broken/$(basename "$part")" 3000000
ends "a file that was changed" 1 "It does not open" open "$work/broken/$(basename "$part")" <<< "$passphrase"
[[ ! -e "$new/offsite" && -z "$(ls -A "$new/sets")" ]] && pass "nothing is left of what did not open" || fail "nothing is left of what did not open" "$(ls -A "$new" "$new/sets")"
ends "the copy opens" 0 "Backup set: $new/sets/$(newest)" open "$part" <<< "$(tr 'A-Z-' 'a-z ' <<< "$passphrase")"
diff -r "$server/sets/$(newest)" "$new/sets/$(newest)" > "$work/logs/diff" 2>&1 && pass "it is the backup set" || fail "it is the backup set" "$(cat "$work/logs/diff")"
at "$new" "$work/opt/run.sh" backup-now > "$work/logs/backup" 2>&1
[[ -d "$new/sets/$(newest)" && "$(ls "$new/sets" | wc -l)" == 2 ]] && pass "the next backup does not remove it, however old it is" || fail "the next backup does not remove it, however old it is" "$(ls "$new/sets")"
ends "it is not unpacked over another one" 1 "is there already" open "$part" < /dev/null
ends "it restores" 0 "Restored into database '$restored'" "$work/opt/restore.sh" "$new/sets/$(newest)" "$restored" "$new/files"
run "$work/opt/verify-restore.sh" "$restored" --manifest "$new/sets/$(newest)/manifest.txt" --storage "$new/files" && ! grep -q '^FAIL' "$out" && pass "database and files are complete" || fail "database and files are complete" "$(cat "$out")"
ends "the new server connects to Google with the passphrase it has now" 0 "The passphrase stays the same as before." setup "$new" "$url"
check "and it is the one from the paper" "$(cat "$new/offsite/passphrase")" "$passphrase"

# ---- 6. off
ends "copies can be switched off" 0 "No more copies" at "$server" "$work/opt/offsite.sh" off
check "the passphrase stays" "$(ls -A "$server/offsite") $(cat "$server/offsite/passphrase")" "passphrase $passphrase"
[[ ! -e "$server/.last-offsite" ]] && pass "the application no longer shows one" || fail "the application no longer shows one"
if grep -rlF -e "AKfycbx_secret" "$work/logs" > "$work/told"; then fail "the address is never told" "$(cat "$work/told")"; else pass "the address is never told"; fi

echo "$passed passed, $failed failed"
[[ $failed -eq 0 ]]
