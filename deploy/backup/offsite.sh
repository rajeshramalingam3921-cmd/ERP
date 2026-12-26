#!/usr/bin/env bash
# The copy of the backups outside this server: every new backup set, encrypted, in the owner's Google Drive.
#   setup                  asks for the address of the web app in Google (google-drive/Code.gs; the steps: docs/DEPLOYMENT.md §7),
#                          makes a passphrase and sends the first copy. A second time: another address, the same passphrase
#   send                   encrypts the newest set and sends it; run.sh does this after every backup
#   open <file> [folder]   makes a backup set again of a copy downloaded from Google Drive, for restore.sh, in <folder> (default: with
#                          the sets of this server). Of a copy in parts: one of them, with the others next to it
#   off                    no more copies. Those in Google Drive stay, and so does the passphrase that opens them
# <backup folder>/offsite holds the address, the passphrase and, until it has arrived, the encrypted file; only the service can read
# it. The address is never printed or passed as an argument: whoever knows it can add files to that folder in Google Drive.
# .last-offsite in RAJEX_BACKUP_STATUS_DIR has the time (Unix seconds) of the newest set that has a copy, for the system health page.
# Without this script a copy opens with: cat <all parts> | gpg --decrypt | tar -xf -
set -euo pipefail
umask 077
cmd="${1:?usage: offsite.sh setup|send|open <file> [folder]|off}"
dir="${RAJEX_BACKUP_DIR:-/backups}"
conf="$dir/offsite"
stamp="${RAJEX_BACKUP_STATUS_DIR:-$dir}/.last-offsite"
part_bytes=$((4 * 1024 * 1024))   # Google Drive takes at most 5 MB in one simple upload
work="$(mktemp -d /tmp/offsite.XXXXXX)"   # in memory in the container: the passphrase leaves no trace outside its file
trap 'rm -rf "$work"' EXIT
fail() { echo "$*" >&2; exit 1; }
size() { awk -v b="$(stat -c %s "$1")" 'BEGIN { printf "%.1f MB", b / 1048576 }'; }
# gpg starts an agent that lives on for a moment; it must not keep the lock (9).
crypt() { mkdir -p "$work/gnupg"; gpg --homedir "$work/gnupg" --batch --quiet --no-tty --pinentry-mode loopback --passphrase-file "$@" 9>&-; }
# People write it down and type it again: small letters, spaces and missing dashes do not matter.
phrase() { tr -dc 'A-Za-z0-9' <<< "$1" | tr 'a-z' 'A-Z' | sed -E 's/.{5}/&-/g; s/-$//'; }
newest_set() { { find "$dir/sets" -mindepth 2 -maxdepth 2 -path "*/${PGDATABASE:?}_[0-9]*Z/SHA256SUMS" 2> /dev/null || true; } | sort | tail -n 1 | sed 's|/SHA256SUMS$||'; }

encrypt() {   # encrypt <set>: the encrypted file is $file then
  local folder name needed_kb free_kb plain
  folder="$(dirname "$1")"; name="$(basename "$1")"
  (cd "$1" && sha256sum --check --quiet SHA256SUMS) || fail "The backup set $name is damaged; no copy was made of it."
  needed_kb="$(du -sk "$1" | cut -f1)"; free_kb="$(df -Pk "$conf/out" | awk 'NR == 2 { print $4 }')"
  (( free_kb - needed_kb >= ${RAJEX_BACKUP_MIN_FREE_MB:-0} * 1024 )) \
    || fail "Not enough disk space, no copy made: $(( free_kb / 1024 )) MB free, this needs $(( needed_kb / 1024 + 1 )) MB, and ${RAJEX_BACKUP_MIN_FREE_MB:-0} MB must stay free."
  plain="$(tar -C "$folder" -cf - "$name" | sha256sum)"
  tar -C "$folder" -cf - "$name" | crypt "$conf/passphrase" --symmetric --cipher-algo AES256 --s2k-digest-algo SHA512 --s2k-count 65011712 \
    --compress-algo none --output "$conf/out/new"
  [[ "$(crypt "$conf/passphrase" --decrypt "$conf/out/new" | sha256sum)" == "$plain" ]] || fail "The encrypted copy of $name does not open again; it was not sent."
  file="$conf/out/$name.$(sha256sum < "$conf/out/new" | cut -c1-8).tar.gpg"
  mv "$conf/out/new" "$file"
}

ask() {   # ask <address> <query> [curl option...]: one request. Google's answer is in $work/answer; when it is not ok, $why has the reason.
  local result
  result="$(printf 'url = "%s"\n' "$1$2" | curl --config - --silent --show-error --location --proto =https --connect-timeout 20 --max-time 330 \
    --output "$work/answer" --write-out '%{http_code} %{url_effective}' "${@:3}" 2> "$work/error")" || { why="$(tail -n 1 "$work/error")"; return 1; }
  if grep -q '^{"ok":true' "$work/answer"; then return 0
  elif grep -q '^{"ok":false' "$work/answer"; then why="Google answers: $(sed -E 's/^.*"error":"(.*)"\}.*$/\1/' "$work/answer" | cut -c1-300)"
  elif [[ "$result" == *"//accounts.google.com/"* ]]; then why='Google asks for a sign-in: in the deployment, "Who has access" has to be "Anyone".'
  else why="This is not the answer of the script (status ${result%% *}). Is the address complete, and is the deployment still there?"; fi
  return 1
}

send() {
  local newest name file parts part md5 i try
  [[ -s "$conf/address" && -s "$conf/passphrase" ]] || fail "No Google Drive is connected."
  exec 9> "$dir/.lock-offsite"; flock -w 1800 9 || fail "Another copy is still on its way."
  newest="$(newest_set)"; [[ -n "$newest" ]] || fail "There is no backup yet."
  name="$(basename "$newest")"; mkdir -p "$conf/out"
  find "$conf/out" -mindepth 1 ! -name "$name.*.tar.gpg" -delete   # a copy that has never arrived, and there is a newer set now
  # What did not arrive completely is sent again as it is: encrypted anew, its parts would not belong together.
  file="$(find "$conf/out" -type f)"
  [[ -n "$file" ]] || encrypt "$newest"
  parts=$(( ($(stat -c %s "$file") + part_bytes - 1) / part_bytes ))
  (( parts <= 999 )) || fail "$name is too large for Google Drive: $(size "$file")."
  for (( i = 1; i <= parts; i++ )); do
    part="$(basename "$file")"; (( parts == 1 )) || part+="$(printf '.%03d-of-%03d' "$i" "$parts")"
    dd if="$file" of="$work/part" bs="$part_bytes" skip=$(( i - 1 )) count=1 status=none
    md5="$(md5sum < "$work/part")"; base64 -w 0 "$work/part" > "$work/body"
    for try in 1 2 3; do
      ask "$(cat "$conf/address")" "?name=$part&md5=${md5%% *}" --header 'Content-Type: text/plain' --header 'Expect:' --data-binary "@$work/body" && break
      (( try < 3 )) || fail "$part did not reach Google Drive. $why"
      sleep $(( try * 10 ))
    done
  done
  echo "Copy in Google Drive: $name ($(size "$file")). Copies there now: $(grep -oE '"copies":[0-9]+' "$work/answer" | cut -d: -f2)"
  date -u -d "$(sed -E 's/^.*_(....)(..)(..)T(..)(..)(..)Z$/\1-\2-\3 \4:\5:\6/' <<< "$name")" +%s > "$stamp.new"
  chmod 644 "$stamp.new"; mv -f "$stamp.new" "$stamp"   # the API reads it as another user
  rm -f "$file"
}

setup() {
  local url="" new="" typed try
  [[ -n "$(newest_set)" ]] || fail "There is no backup yet. Make one first: run.sh backup-now"
  printf 'The backups of this server get an encrypted copy in your Google Drive. The script for Google has to be there first:\n'
  printf 'docs/DEPLOYMENT.md §7, "A copy in Google Drive".\n\nAddress of the web app: '
  read -r url || true; url="$(tr -d '[:space:]' <<< "$url")"
  [[ "$url" =~ ^https://script\.google\.com/(a/)?macros/([A-Za-z0-9.-]+/)?s/[A-Za-z0-9_-]{20,}/exec$ ]] \
    || fail "This is not the address of a web app; it looks like https://script.google.com/macros/s/.../exec. Nothing was changed."
  ask "$url" "" || fail "$why Nothing was changed."
  grep -q '"service":"vornlo-backup-copies"' "$work/answer" || fail "Another script answers at this address. Nothing was changed."
  echo "Google answers."
  # The new settings count only when the first copy has arrived.
  rm -rf "$conf.new"; mkdir -p "$conf.new"; echo "$url" > "$conf.new/address"
  if [[ -s "$conf/passphrase" ]]; then
    cp "$conf/passphrase" "$conf.new/passphrase"; echo "The passphrase stays the same as before."
  else
    while (( ${#new} < 25 )); do new="$(head -c 400 /dev/urandom | tr -dc 'A-HJ-NP-Z2-9' | cut -c1-25)"; done
    new="$(phrase "$new")"; echo "$new" > "$conf.new/passphrase"
    printf '\nWrite this passphrase down, on paper or in a password manager, and not only on this server:\n\n    %s\n\n' "$new"
    printf 'The copies cannot be opened without it, and nobody can find it again when this server is lost.\n'
    for try in 1 2 3; do
      printf 'Type it in from what you have written down: '; typed=""; read -r typed || true
      [[ "$(phrase "$typed")" != "$new" ]] || break
      (( try < 3 )) || { rm -rf "$conf.new"; fail "That is not the same. Nothing was changed."; }
      echo "That is not the same. Compare it letter by letter."
    done
  fi
  echo "Sending the first copy..."
  "${BASH_SOURCE[0]}" send "$conf.new" || { rm -rf "$conf.new"; fail "Nothing was changed."; }
  mkdir -p "$conf"; mv "$conf.new/passphrase" "$conf.new/address" "$conf/"; rm -rf "$conf.new"
  echo "Done. A copy follows every backup from now on; Administration > System health shows the last one."
}

open_copy() {
  local file="${1:?usage: offsite.sh open <file> [folder]}" folder="${2:-$dir/sets}" files name new typed=""
  [[ -f "$file" && -r "$file" ]] || fail "There is no file $file, or this service may not read it."
  name="$(basename "$file")"; files=("$file")
  [[ "$name" =~ ^([A-Za-z0-9_]+_[0-9]{8}T[0-9]{6}Z)\.[0-9a-f]{8}\.tar\.gpg(\.[0-9]{3}-of-([0-9]{3}))?$ ]] || fail "This is not the name of a copy: $name"
  name="${BASH_REMATCH[1]}"; new="$folder/.$name.new"
  if [[ -n "${BASH_REMATCH[2]}" ]]; then
    files=("${file%"${BASH_REMATCH[2]}"}".[0-9][0-9][0-9]-of-"${BASH_REMATCH[3]}")
    (( ${#files[@]} == 10#${BASH_REMATCH[3]} )) || fail "Not all parts are here: ${#files[@]} of $(( 10#${BASH_REMATCH[3]} ))."
  fi
  [[ ! -e "$folder/$name" ]] || fail "$folder/$name is there already."
  unpack() { rm -rf "$new"; mkdir -p "$new"; cat "${files[@]}" | crypt "$1" --decrypt 2> "$work/error" | tar -C "$new" -xf - --no-same-owner 2> /dev/null; }
  if ! { [[ -s "$conf/passphrase" ]] && unpack "$conf/passphrase"; }; then   # none here, or that of other copies
    printf 'Passphrase of the copies: '; read -r typed || true; phrase "$typed" > "$work/phrase"
    unpack "$work/phrase" || { rm -rf "$new"; fail "It does not open: another passphrase, or the file is damaged ($(tail -n 1 "$work/error"))."; }
  fi
  (cd "$new/$name" && sha256sum --check --quiet SHA256SUMS) || { rm -rf "$new"; fail "The copy is damaged."; }
  mv "$new/$name" "$folder/$name"; rmdir "$new"
  touch "$folder/$name"   # run.sh removes old sets: the days count from now
  [[ -s "$conf/passphrase" ]] || { mkdir -p "$conf"; cp "$work/phrase" "$conf/passphrase"; }   # a new server: its own copies get the same one
  echo "Backup set: $folder/$name"
}

case "$cmd" in
  setup) setup ;;
  send) conf="${2:-$conf}"; send ;;
  open) open_copy "${@:2}" ;;
  off) rm -f "$conf/address" "$stamp"; rm -rf "$conf/out"; echo "No more copies. Those in Google Drive stay, and $conf/passphrase still opens them." ;;
  *) fail "Unknown: $cmd" ;;
esac
