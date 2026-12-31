#!/usr/bin/env bash
# Checks the decisions of the deploy scripts that could lose data or lock somebody out, without a server:
# every path is under a temporary directory and every server tool is stand-in.sh. Runs in Git Bash:
#
#   deploy/tests/run.sh [part of a test's name]
#
# What it cannot show: that the real tools take these options, and anything systemd, ufw, Caddy, sshd or
# SQL Server on Linux do by themselves.
set -uo pipefail
export MSYS=winsymlinks:sys # otherwise Git Bash copies instead of linking

TESTS="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY="$(cd "$TESTS/.." && pwd)"
ONLY="${1:-}"
PASSED=0
FAILED=0
FINISHED_SERVER=""
TOOLS=(id chown sync sleep flock systemctl curl age age-keygen rclone dpkg dpkg-query apt-get dotnet gpg caddy
  timedatectl useradd getent runuser sshd ssh-keygen journalctl ss ufw ssh scp)
REAL_PATH="$PATH"
IDENTITY=AGE-SECRET-KEY-1GOODKEY123456

# ---- Tools of the tests ----

new_server() { # an empty Ubuntu 24.04
  local tool
  FAKE="$(mktemp -d)"
  export FAKE OTOMASYON_ROOT="$FAKE/root" PATH="$FAKE/bin:$REAL_PATH" HEALTH_PAUSE=0 HEALTH_TIMEOUT=5 SQL_TRIES=2 SQL_PAUSE=0
  export SUDO_USER=owner
  ROOT="$OTOMASYON_ROOT"
  mkdir -p "$FAKE/bin" "$ROOT"/{etc/{apt/{sources.list.d,preferences.d,apt.conf.d},systemd/system,ssh/sshd_config.d},usr/share/keyrings,proc,root,home/owner/.ssh}
  for tool in "${TOOLS[@]}"; do cp "$TESTS/stand-in.sh" "$FAKE/bin/$tool"; done
  chmod +x "$FAKE/bin"/*
  printf 'ID=ubuntu\nVERSION_ID="24.04"\n' > "$ROOT/etc/os-release"
  printf 'MemTotal:        4015000 kB\n' > "$ROOT/proc/meminfo"
  echo Etc/UTC > "$FAKE/zone"
  echo 10.0.16 > "$FAKE/runtime-offered"
  echo "SQL_Latin1_General_CP1_CI_AS|1|1" > "$FAKE/database-options"
  echo "120|5000|7" > "$FAKE/counts"
  printf 'objects|400|2026-12-31T10:00:00\ninventory|20261231_Last\n' > "$FAKE/schema"
  echo owner > "$FAKE/users"
  touch "$FAKE/packages" "$FAKE/databases" "$FAKE/calls" "$FAKE/sql"
}

# The answers of a first setup in the order they are asked.
first_answers() { # work address, confirmation if any
  printf '%s\n' stok.example.com.tr "Örnek Rulman & Kayış Ltd. Şti." yonetici "Ayşe Yılmaz" "${1:-}"
  if [[ -n "${2:-}" ]]; then echo "$2"; fi
  printf '%s\n' "" 123456 "KABUL EDİYORUM"
}

run() { # command...: output in $OUT, exit code in $CODE; standard input is passed on
  OUT="$("$@" 2>&1)"
  CODE=$?
}

finish_setup() { # one setup for all: a run takes ten seconds in Git Bash
  new_server
  first_answers > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  [[ $CODE == 0 ]] || { echo "$OUT"; echo "setup itself failed"; exit 1; }
  printf '%s' "$OUT" > "$FAKE/output"
  FINISHED_SERVER="$FAKE"
}

setup_server() { # a copy of the finished setup
  FAKE="$(mktemp -d)"
  cp -a "$FINISHED_SERVER/." "$FAKE/"
  export FAKE OTOMASYON_ROOT="$FAKE/root" PATH="$FAKE/bin:$REAL_PATH"
  ROOT="$OTOMASYON_ROOT"
  OUT="$(cat "$FAKE/output")"
}

add_release() { # stamp: puts a release in use by hand
  mkdir -p "$ROOT/opt/otomasyon/releases/$1/wwwroot"
  touch "$ROOT/opt/otomasyon/releases/$1/Otomasyon.Api.dll"
  rm -f "$ROOT/opt/otomasyon/current"
  ln -s "$ROOT/opt/otomasyon/releases/$1" "$ROOT/opt/otomasyon/current"
  touch "$FAKE/running"
}

upload_release() { # makes the archive of a release and its digest
  local folder="$FAKE/build"
  mkdir -p "$folder/wwwroot"
  touch "$folder/Otomasyon.Api.dll" "$folder/Otomasyon.Api.runtimeconfig.json" "$folder/wwwroot/index.html"
  tar -czf "$FAKE/upload.tar.gz" -C "$folder" .
  DIGEST="$(sha256sum "$FAKE/upload.tar.gz" | cut -d ' ' -f 1)"
}

live_release() { basename "$(readlink "$ROOT/opt/otomasyon/current")"; }
days_ago() { printf 'otomasyon-%s-020000.tar.gz.age' "$(date -d "-$1 days" +%Y%m%d)"; }
archives() { find "$1" -maxdepth 1 -name 'otomasyon-*.age' | wc -l; }
set_remote() { sed -i 's/^BACKUP_REMOTE=.*/BACKUP_REMOTE="yedek:otomasyon"/' "$ROOT/etc/otomasyon/backup.env"; }

problem() { PROBLEMS+=("$*"); }
expect_code() { [[ $CODE == "$1" ]] || problem "exit code $CODE, expected $1"; }
expect_failure() { [[ $CODE != 0 ]] || problem "succeeded, should have failed"; }
expect_output() { [[ "$OUT" == *"$1"* ]] || problem "output lacks: $1"; }
expect_no_output() { [[ "$OUT" != *"$1"* ]] || problem "output has: $1"; }
expect_call() { grep -qF -- "$1" "$FAKE/calls" || problem "never called: $1"; }
expect_no_call() { ! grep -qF -- "$1" "$FAKE/calls" || problem "called: $1"; }
expect_sql() { grep -qF -- "$1" "$FAKE/sql" || problem "no T-SQL with: $1"; }
expect_no_sql() { ! grep -qF -- "$1" "$FAKE/sql" || problem "T-SQL with: $1"; }
expect_file() { [[ -e "$1" ]] || problem "missing file: ${1#"$FAKE"}"; }
expect_no_file() { [[ ! -e "$1" ]] || problem "file is there: ${1#"$FAKE"}"; }
expect_equal() { [[ "$1" == "$2" ]] || problem "'$1', expected '$2'"; }

# Every test has a server directory of its own, so a few run side by side; the results are printed in order.
RESULTS="$(mktemp -d)"
PROCESSORS="$(nproc)"
JOBS="${JOBS:-$((PROCESSORS < 8 ? PROCESSORS : 8))}"
NAMES=()

run_check() { # function file: writes the problems on standard output; the file shows that it got to its end
  PROBLEMS=()
  OUT=""
  "$1"
  if ((${#PROBLEMS[@]})); then
    printf '        %s\n' "${PROBLEMS[@]}"
    printf '%s\n' "$OUT" | tail -n 15 | sed 's/^/        | /'
  fi
  if [[ "$FAKE" == */tmp.* ]]; then rm -rf "$FAKE"; fi
  echo finished > "$2"
}

check() { # name function
  [[ -z "$ONLY" || "$1" == *"$ONLY"* ]] || return 0
  local file="$RESULTS/${#NAMES[@]}"
  NAMES+=("$1")
  while (($(jobs -rp | wc -l) >= JOBS)); do wait -n; done
  run_check "$2" "$file.finished" > "$file" 2>&1 &
}

report() {
  local index
  wait
  for index in "${!NAMES[@]}"; do
    [[ -e "$RESULTS/$index.finished" ]] || echo "        the test itself broke off" >> "$RESULTS/$index"
    if [[ -s "$RESULTS/$index" ]]; then
      FAILED=$((FAILED + 1))
      printf 'FAIL  %s\n' "${NAMES[index]}"
      cat "$RESULTS/$index"
    else
      PASSED=$((PASSED + 1))
      printf 'ok    %s\n' "${NAMES[index]}"
    fi
  done
  rm -rf "$RESULTS"
  printf '\n%d passed, %d failed\n' "$PASSED" "$FAILED"
  ((FAILED == 0))
}

# ---- Setup ----

first_setup() {
  local env password
  setup_server
  env="$ROOT/etc/otomasyon/otomasyon.env"
  expect_file "$env"
  grep -qx 'Site__Origin="https://stok.example.com.tr"' "$env" || problem "origin missing"
  grep -qx 'AllowedHosts="stok.example.com.tr"' "$env" || problem "allowed hosts missing"
  grep -qx 'Organization__CompanyName="Örnek Rulman & Kayış Ltd. Şti."' "$env" || problem "company name spoilt"
  expect_sql "CREATE DATABASE [Otomasyon] COLLATE SQL_Latin1_General_CP1_CI_AS"
  expect_sql "SET READ_COMMITTED_SNAPSHOT ON"
  expect_no_sql "sysadmin"
  # No password on a command line or on the screen.
  for password in "$(cat "$ROOT/etc/otomasyon/sa.password")" "$(sed -nE 's/.*Password=([^;]+);.*/\1/p' "$env")" \
    "$(sed -nE 's/^Bootstrap__Admin__Password="(.*)"$/\1/p' "$env")"; do
    [[ ${#password} -ge 16 ]] || problem "short or missing password"
    expect_no_output "$password"
    expect_no_call "$password"
  done
  # The private half of the backup key is shown and kept nowhere.
  expect_output "$IDENTITY"
  ! grep -rqF --exclude=sqlcmd --exclude=mssql-conf "$IDENTITY" "$ROOT" "$FAKE/calls" || problem "private key was written down"
  expect_call "ufw --force enable"
  grep -q 1433 "$FAKE/rules" && problem "1433 has a rule"
  grep -q '^stok.example.com.tr {' "$ROOT/etc/caddy/Caddyfile" || problem "Caddyfile without the domain"
  expect_equal "$(grep -c '^ipaddress = 127.0.0.1$' "$ROOT/var/opt/mssql/mssql.conf")" 1
}

second_setup() {
  local before after
  setup_server
  add_release 20270101-100000
  echo "<key/>" > "$ROOT/var/lib/otomasyon/keys/key-1.xml"
  echo '# edited by the owner' >> "$ROOT/etc/otomasyon/otomasyon.env"
  set_remote
  before="$(cd "$ROOT" && find etc var opt -type f -exec sha256sum {} + | sort -k 2)"
  : > "$FAKE/calls"
  : > "$FAKE/sql"
  run "$DEPLOY/server-setup.sh" <<< ""
  expect_code 0
  after="$(cd "$ROOT" && find etc var opt -type f -exec sha256sum {} + | sort -k 2)"
  expect_equal "$(diff <(echo "$before") <(echo "$after"))" ""
  expect_no_sql "CREATE DATABASE"
  expect_no_sql "ALTER DATABASE"
  expect_no_call "mssql-conf"
  expect_no_call "apt-get install"
  expect_no_call "ufw --force enable"
  for unit in otomasyon.service mssql-server.service caddy.service; do
    expect_no_call "systemctl restart $unit"
    expect_no_call "systemctl stop $unit"
  done
  expect_no_call "systemctl reload-or-restart caddy.service"
  expect_no_output "KABUL EDİYORUM"
}

licence_refused() {
  new_server
  first_answers | sed 's/^KABUL.*/evet/' > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_failure
  expect_output "Lisans kabul edilmedi"
  expect_no_call "mssql-server"
}

licence_not_from_settings() {
  new_server
  printf 'DOMAIN="stok.example.com.tr"\nCOMPANY_NAME="Firma"\nADMIN_USER="yonetici"\nADMIN_FULL_NAME="Ad Soyad"\nBACKUP_AGE_RECIPIENT="age1mine"\nACCEPT_EULA="Y"\n' > "$FAKE/setup.env"
  run "$DEPLOY/server-setup.sh" --settings "$FAKE/setup.env" <<< "" # answers only the work address
  expect_failure
  expect_output "Lisans kabul edilmedi"
}

lost_sa_password() {
  setup_server
  rm "$ROOT/etc/otomasyon/sa.password"
  : > "$FAKE/calls"
  run "$DEPLOY/server-setup.sh" <<< ""
  expect_failure
  expect_no_file "$ROOT/etc/otomasyon/sa.password"
  expect_no_call "mssql-conf"
}

old_runtime() {
  new_server
  echo 10.0.15 > "$FAKE/runtime-offered"
  first_answers > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_failure
  expect_output "10.0.16"
}

other_collation() {
  setup_server
  echo "Turkish_CI_AS|1|1" > "$FAKE/database-options"
  : > "$FAKE/sql"
  run "$DEPLOY/server-setup.sh" <<< ""
  expect_failure
  expect_no_sql "ALTER DATABASE"
}

sql_open_to_the_world() {
  new_server
  echo 0.0.0.0 > "$FAKE/sql-address"
  first_answers > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_failure
  expect_output "dışarıya da açık"
}

wrong_company_name() {
  new_server
  { echo stok.example.com.tr; echo 'Fir"ma'; printf 'Fir\033ma\n'; echo 'Fir$(id)ma'; first_answers | tail -n +2; } > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  expect_output 'Geçersiz değer: Fir"ma'
  grep -qx 'Organization__CompanyName="Örnek Rulman & Kayış Ltd. Şti."' "$ROOT/etc/otomasyon/otomasyon.env" || problem "wrong name"
}

# ---- SSH ----

ssh_without_key() {
  setup_server
  expect_no_file "$ROOT/etc/ssh/sshd_config.d/10-otomasyon.conf"
  expect_output "SSH anahtarı yok"
}

ssh_key_never_used() {
  new_server
  echo "ssh-ed25519 AAAA owner" > "$ROOT/home/owner/.ssh/authorized_keys"
  echo "Accepted password for owner from 203.0.113.9 port 5" > "$FAKE/sshlog"
  first_answers > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  expect_no_file "$ROOT/etc/ssh/sshd_config.d/10-otomasyon.conf"
}

ssh_key_works() {
  new_server
  echo "ssh-ed25519 AAAA owner" > "$ROOT/home/owner/.ssh/authorized_keys"
  echo "Accepted publickey for owner from 203.0.113.9 port 5 ssh2" > "$FAKE/sshlog"
  first_answers > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  grep -qx "PasswordAuthentication no" "$ROOT/etc/ssh/sshd_config.d/10-otomasyon.conf" || problem "password still on"
  expect_call "systemctl try-restart ssh.service"
  expect_output "Parolayla giriş kapatıldı"
}

ssh_setting_refused() {
  new_server
  echo "ssh-ed25519 AAAA owner" > "$ROOT/home/owner/.ssh/authorized_keys"
  echo "Accepted publickey for owner from 203.0.113.9 port 5 ssh2" > "$FAKE/sshlog"
  touch "$FAKE/fail-sshd"
  first_answers > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_failure
  expect_no_file "$ROOT/etc/ssh/sshd_config.d/10-otomasyon.conf"
  expect_no_call "systemctl try-restart ssh.service"
}

ssh_no_address() {
  setup_server
  grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "SSH is closed to everybody"
}

ssh_address_from_there() {
  new_server
  echo "0 0 10.0.0.5:22 [::ffff:203.0.113.9]:51000" > "$FAKE/peers"
  first_answers 203.0.113.9 > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  grep -q '^ufw allow from 203.0.113.9 to any port 22 proto tcp' "$FAKE/rules" || problem "no rule for the address"
  ! grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "SSH still open to all"
}

ssh_address_from_elsewhere() {
  new_server
  echo "0 0 10.0.0.5:22 198.51.100.7:51000" > "$FAKE/peers"
  first_answers 203.0.113.9 hayir > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "locked out"
  ! grep -q 'from 203.0.113.9' "$FAKE/rules" || problem "restricted without confirmation"
}

ssh_rerun_keeps_restriction() {
  new_server
  echo "0 0 10.0.0.5:22 203.0.113.9:51000" > "$FAKE/peers"
  first_answers 203.0.113.9 > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < /dev/null
  expect_code 0
  ! grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "second run opened SSH to all"
}

# ---- Backup ----

backup_without_remote() {
  setup_server
  run "$DEPLOY/backup.sh"
  expect_code 0
  expect_output "YEDEK YALNIZ BU SUNUCUDA"
  expect_equal "$(archives "$ROOT/var/backups/otomasyon")" 1
  expect_sql "WITH CHECKSUM"
  expect_sql "RESTORE VERIFYONLY"
  grep -qx 'RESULT="local"' "$ROOT/var/backups/otomasyon/status" || problem "status is not 'local'"
  expect_equal "$(find "$ROOT/var/opt/mssql/backup" -type f | wc -l)" 0
  expect_equal "$(find "$ROOT/var/backups/otomasyon" -name '.work*' | wc -l)" 0
}

backup_with_remote() {
  local content
  setup_server
  set_remote
  echo "<key/>" > "$ROOT/var/lib/otomasyon/keys/key-1.xml"
  sed -i 's|^BACKUP_PING_URL=.*|BACKUP_PING_URL="https://ping.example/secret"|' "$ROOT/etc/otomasyon/backup.env"
  run "$DEPLOY/backup.sh"
  expect_code 0
  expect_equal "$(archives "$FAKE/remote/otomasyon")" 1
  content="$(tail -n +2 "$FAKE/remote/otomasyon"/*.age | tar -tz)"
  for part in manifest otomasyon.env database.bak keys/key-1.xml; do
    [[ "$content" == *"$part"* ]] || problem "archive lacks $part"
  done
  grep -q 'https://ping.example/secret' "$FAKE/pings" || problem "monitor not called"
  expect_no_call "ping.example"
  run "$DEPLOY/backup.sh" --status
  expect_code 0
  expect_output "sunucu dışına gönderildi"
}

old_copies() {
  setup_server
  set_remote
  mkdir -p "$FAKE/remote/otomasyon"
  for day in 5 6 8 20 29 31 45; do echo old > "$FAKE/remote/otomasyon/$(days_ago $day)"; done
  for day in 5 6 8 20 29 31 45; do echo old > "$ROOT/var/backups/otomasyon/$(days_ago $day)"; done
  echo mine > "$FAKE/remote/otomasyon/holiday.jpg"
}

retention() {
  old_copies
  run "$DEPLOY/backup.sh"
  expect_code 0
  expect_no_file "$FAKE/remote/otomasyon/$(days_ago 31)"
  expect_no_file "$FAKE/remote/otomasyon/$(days_ago 45)"
  expect_file "$FAKE/remote/otomasyon/$(days_ago 29)"
  expect_file "$FAKE/remote/otomasyon/holiday.jpg"
  expect_equal "$(archives "$FAKE/remote/otomasyon")" 6
  expect_no_file "$ROOT/var/backups/otomasyon/$(days_ago 8)"
  expect_file "$ROOT/var/backups/otomasyon/$(days_ago 6)"
  expect_equal "$(archives "$ROOT/var/backups/otomasyon")" 3
}

retention_after_a_long_gap() {
  setup_server
  set_remote
  mkdir -p "$FAKE/remote/otomasyon"
  for day in 60 61 62 63; do echo old > "$FAKE/remote/otomasyon/$(days_ago $day)"; done
  run "$DEPLOY/backup.sh"
  expect_code 0
  expect_equal "$(archives "$FAKE/remote/otomasyon")" 3
  expect_file "$FAKE/remote/otomasyon/$(days_ago 60)"
}

backup_fails() { # the file in $FAKE that makes one step fail
  old_copies
  run "$DEPLOY/backup.sh"
  local remote_before local_before last_success
  remote_before="$(archives "$FAKE/remote/otomasyon")"
  local_before="$(archives "$ROOT/var/backups/otomasyon")"
  last_success="$(grep LAST_SUCCESS "$ROOT/var/backups/otomasyon/status")"
  echo old > "$FAKE/remote/otomasyon/$(days_ago 50)"
  echo old > "$ROOT/var/backups/otomasyon/$(days_ago 50)"
  sed -i 's|^BACKUP_PING_URL=.*|BACKUP_PING_URL="https://ping.example/x"|' "$ROOT/etc/otomasyon/backup.env"
  touch "$FAKE/$1"
  run "$DEPLOY/backup.sh" --stamp 20300101-020000
  expect_failure
  expect_output "HATA: YEDEK"
  grep -qx 'RESULT="failed"' "$ROOT/var/backups/otomasyon/status" || problem "status is not 'failed'"
  grep -qxF "$last_success" "$ROOT/var/backups/otomasyon/status" || problem "last success was lost"
  expect_no_file "$FAKE/pings"
  expect_file "$FAKE/remote/otomasyon/$(days_ago 50)"
  expect_file "$ROOT/var/backups/otomasyon/$(days_ago 50)"
  [[ "$(archives "$FAKE/remote/otomasyon")" -gt "$remote_before" && "$(archives "$ROOT/var/backups/otomasyon")" -gt "$local_before" ]] \
    || problem "an old copy was deleted"
  expect_equal "$(find "$ROOT/var/opt/mssql/backup" "$ROOT/var/backups/otomasyon" -name '*.bak' -o -name '*.partial' | wc -l)" 0
  run "$DEPLOY/backup.sh" --status
  expect_failure
}
backup_sql_fails() { backup_fails fail-backup; }
backup_verify_fails() { backup_fails fail-verify; }
backup_encryption_fails() { backup_fails fail-age; }
backup_upload_fails() { backup_fails fail-upload; }
backup_upload_cut() { backup_fails cut-upload; }

backup_no_key() {
  setup_server
  sed -i 's/^BACKUP_AGE_RECIPIENT=.*/BACKUP_AGE_RECIPIENT=""/' "$ROOT/etc/otomasyon/backup.env"
  run "$DEPLOY/backup.sh"
  expect_failure
  expect_no_sql "BACKUP DATABASE"
}

backup_disk_full() {
  setup_server
  echo 900000000 > "$FAKE/size"
  run "$DEPLOY/backup.sh"
  expect_failure
  expect_output "Disk alanı yetmiyor"
  expect_no_sql "BACKUP DATABASE"
}

backup_already_running() {
  setup_server
  touch "$FAKE/locked"
  run "$DEPLOY/backup.sh"
  expect_failure
  expect_no_sql "BACKUP DATABASE"
}

# ---- Restore ----

restore_trial() {
  setup_server
  add_release 20270101-100000
  run "$DEPLOY/backup.sh"
  : > "$FAKE/sql"
  run "$DEPLOY/restore.sh" latest <<< "$IDENTITY"
  expect_code 0
  expect_output "DENEME BAŞARILI"
  expect_sql "RESTORE DATABASE [Otomasyon_Deneme_"
  expect_sql "DBCC CHECKDB (N'Otomasyon_Deneme_"
  expect_no_sql "RESTORE DATABASE [Otomasyon]"
  expect_equal "$(cat "$FAKE/databases")" "Otomasyon"
  expect_no_call "systemctl stop otomasyon.service"
  expect_no_output "$IDENTITY"
  expect_no_call "$IDENTITY"
  expect_equal "$(find "$ROOT/var" -name '*.bak' -o -name '.restore*' | wc -l)" 0
}

restore_trial_corrupt() {
  setup_server
  run "$DEPLOY/backup.sh"
  touch "$FAKE/corrupt"
  run "$DEPLOY/restore.sh" latest <<< "$IDENTITY"
  expect_failure
  expect_equal "$(cat "$FAKE/databases")" "Otomasyon"
}

restore_trial_fewer_movements() {
  setup_server
  run "$DEPLOY/backup.sh"
  echo "120|4999|7" > "$FAKE/trial-counts"
  run "$DEPLOY/restore.sh" latest <<< "$IDENTITY"
  expect_failure
  expect_output "Kayıt sayıları tutmuyor"
}

restore_from_remote() {
  setup_server
  set_remote
  run "$DEPLOY/backup.sh"
  rm "$ROOT"/var/backups/otomasyon/*.age
  run "$DEPLOY/restore.sh" --from-remote latest <<< "$IDENTITY"
  expect_code 0
  expect_output "DENEME BAŞARILI"
}

restore_wrong_key() {
  setup_server
  run "$DEPLOY/backup.sh"
  run "$DEPLOY/restore.sh" latest <<< "AGE-SECRET-KEY-1OTHER"
  expect_failure
  expect_output "anahtar yanlış"
}

restore_real_unconfirmed() {
  setup_server
  add_release 20270101-100000
  run "$DEPLOY/backup.sh"
  run "$DEPLOY/restore.sh" --real latest <<< "$IDENTITY"$'\nevet'
  expect_failure
  expect_output "hiçbir şey değişmedi"
  expect_no_sql "RESTORE DATABASE [Otomasyon]"
  expect_no_call "systemctl stop otomasyon.service"
}

restore_real() {
  setup_server
  add_release 20270101-100000
  echo "old key" > "$ROOT/var/lib/otomasyon/keys/key-old.xml"
  echo "both" > "$ROOT/var/lib/otomasyon/keys/key-both.xml"
  run "$DEPLOY/backup.sh"
  rm "$ROOT/var/lib/otomasyon/keys/key-old.xml"
  echo "newer content" > "$ROOT/var/lib/otomasyon/keys/key-both.xml"
  cp "$ROOT/etc/otomasyon/otomasyon.env" "$FAKE/env-before"
  : > "$FAKE/calls"
  run "$DEPLOY/restore.sh" --real latest <<< "$IDENTITY"$'\nstok.example.com.tr'
  expect_code 0
  expect_sql "RESTORE DATABASE [Otomasyon] FROM DISK"
  expect_sql "ALTER USER [otomasyon] WITH LOGIN = [otomasyon]"
  expect_equal "$(archives "$ROOT/var/backups/otomasyon")" 2
  expect_equal "$(cat "$ROOT/var/lib/otomasyon/keys/key-old.xml")" "old key"
  expect_equal "$(cat "$ROOT/var/lib/otomasyon/keys/key-both.xml")" "newer content"
  cmp -s "$FAKE/env-before" "$ROOT/etc/otomasyon/otomasyon.env" || problem "settings were overwritten"
  expect_equal "$(grep -nE 'systemctl (stop|start) otomasyon.service' "$FAKE/calls" | cut -d ' ' -f 2 | tr '\n' ' ')" "stop start "
  expect_file "$FAKE/running"
}

restore_real_no_safety_backup() {
  setup_server
  add_release 20270101-100000
  run "$DEPLOY/backup.sh"
  touch "$FAKE/fail-backup"
  run "$DEPLOY/restore.sh" --real latest <<< "$IDENTITY"$'\nstok.example.com.tr'
  expect_failure
  expect_no_sql "RESTORE DATABASE [Otomasyon]"
  expect_file "$FAKE/running"
}

restore_real_with_release() {
  setup_server
  add_release 20270101-100000
  add_release 20270102-100000
  run "$DEPLOY/backup.sh"
  run "$DEPLOY/restore.sh" --real --release 20270101-100000 latest <<< "$IDENTITY"$'\nstok.example.com.tr'
  expect_code 0
  expect_equal "$(live_release)" 20270101-100000
}

# ---- Release ----

release() { run "$DEPLOY/server/release.sh" "$FAKE/upload.tar.gz" "$1" "${2:-$DIGEST}"; }

first_release() {
  setup_server
  upload_release
  release 20270101-100000
  expect_code 0
  expect_equal "$(live_release)" 20270101-100000
  ! grep -q Bootstrap__Admin__ "$ROOT/etc/otomasyon/otomasyon.env" || problem "first password still in the settings"
  grep -q ConnectionStrings__Otomasyon "$ROOT/etc/otomasyon/otomasyon.env" || problem "settings damaged"
  expect_call "systemctl restart otomasyon.service"
}

first_release_without_user() {
  setup_server
  upload_release
  echo "0|0|0" > "$FAKE/counts"
  release 20270101-100000
  expect_code 0
  grep -q Bootstrap__Admin__Password "$ROOT/etc/otomasyon/otomasyon.env" || problem "first password lost before anybody has it"
}

release_order() {
  local order
  setup_server
  add_release 20270101-100000
  upload_release
  : > "$FAKE/calls"
  release 20270102-100000
  expect_code 0
  expect_equal "$(live_release)" 20270102-100000
  expect_file "$ROOT/var/backups/otomasyon/otomasyon-20270102-100000.tar.gz.age"
  order="$(grep -oE 'systemctl (stop|start) otomasyon.service|age -r' "$FAKE/calls" | tr '\n' ' ')"
  expect_equal "$order" "systemctl stop otomasyon.service age -r systemctl start otomasyon.service "
}

release_backup_fails() {
  setup_server
  add_release 20270101-100000
  upload_release
  touch "$FAKE/fail-backup"
  release 20270102-100000
  expect_code 1
  expect_equal "$(live_release)" 20270101-100000
  expect_file "$FAKE/running"
  expect_no_file "$ROOT/opt/otomasyon/releases/20270102-100000"
}

release_unhealthy_same_database() {
  setup_server
  add_release 20270101-100000
  upload_release
  echo 20270102-100000 > "$FAKE/bad"
  release 20270102-100000
  expect_code 2
  expect_output "LAST LOG LINES"
  expect_output "ESKİ SÜRÜM ÇALIŞIYOR"
  expect_equal "$(live_release)" 20270101-100000
  expect_file "$FAKE/running"
}

release_unhealthy_migrated() {
  setup_server
  add_release 20270101-100000
  upload_release
  echo 20270102-100000 > "$FAKE/bad"
  echo 20270102-100000 > "$FAKE/migrating"
  release 20270102-100000
  expect_code 1
  expect_output "sudo otomasyon-restore --real --release 20270101-100000 otomasyon-20270102-100000.tar.gz.age"
  expect_equal "$(live_release)" 20270102-100000
  expect_no_file "$FAKE/running"
}

release_damaged_upload() {
  setup_server
  add_release 20270101-100000
  upload_release
  : > "$FAKE/calls"
  release 20270102-100000 0000
  expect_code 1
  expect_equal "$(live_release)" 20270101-100000
  expect_no_call "systemctl stop otomasyon.service"
}

release_keeps_five() {
  setup_server
  for day in 1 2 3 4 5 6 7; do add_release "2027010$day-100000"; done
  add_release 20270101-100000 # went back to the oldest one
  upload_release
  release 20270108-100000
  expect_code 0
  expect_equal "$(find "$ROOT/opt/otomasyon/releases" -mindepth 1 -maxdepth 1 -printf '%f\n' | sort | tr '\n' ' ')" \
    "20270101-100000 20270104-100000 20270105-100000 20270106-100000 20270107-100000 20270108-100000 "
}

admin_command() {
  setup_server
  add_release 20270101-100000
  run "$DEPLOY/server/admin.sh" status
  expect_code 0
  expect_output "as otomasyon: dotnet Otomasyon.Api.dll admin status"
  expect_output "company=Örnek Rulman & Kayış Ltd. Şti."
  expect_output "connection=Server=127.0.0.1,1433;Database=Otomasyon;"
  expect_no_call "Password="
}

not_root() {
  setup_server
  echo 1000 > "$FAKE/uid"
  for script in server-setup.sh backup.sh "restore.sh latest" "server/admin.sh status" "server/release.sh a b c"; do
    # shellcheck disable=SC2086
    run "$DEPLOY"/$script < /dev/null
    expect_failure
    expect_output "sudo"
  done
}

# ---- Publish ----

new_repository() {
  new_server
  REPO="$FAKE/repo"
  mkdir -p "$REPO/deploy"
  cp "$DEPLOY/publish.sh" "$REPO/deploy/"
  git init -q --bare "$FAKE/origin.git"
  (cd "$REPO" && git init -q -b main && git config user.name test && git config user.email test@example.com \
    && git config core.autocrlf false && git add . && git commit -qm first && git remote add origin "$FAKE/origin.git" \
    && git push -qu origin main)
}

publish_clean() {
  local content
  new_repository
  run "$REPO/deploy/publish.sh" owner@server.example
  expect_code 0
  expect_call "ssh -t owner@server.example sudo otomasyon-release"
  content="$(tar -tzf "$FAKE/uploaded.tar.gz")"
  [[ "$content" == *Otomasyon.Api.dll* && "$content" == *release.txt* ]] || problem "archive incomplete"
  [[ "$content" != *Development* ]] || problem "development settings were sent"
  grep -qF "$(sha256sum "$FAKE/uploaded.tar.gz" | cut -d ' ' -f 1 | tr -d '\\')" "$FAKE/calls" || problem "wrong digest"
}

publish_dirty() {
  new_repository
  echo change > "$REPO/new.txt"
  run "$REPO/deploy/publish.sh" owner@server.example
  expect_failure
  expect_no_call "dotnet publish"
  run "$REPO/deploy/publish.sh" --allow-dirty owner@server.example
  expect_code 0
}

publish_unpushed() {
  new_repository
  (cd "$REPO" && git commit -q --allow-empty -m second)
  run "$REPO/deploy/publish.sh" owner@server.example
  expect_failure
  expect_no_call "dotnet publish"
  run "$REPO/deploy/publish.sh" --allow-unpushed owner@server.example
  expect_code 0
}

publish_reports_failure() {
  new_repository
  echo 2 > "$FAKE/ssh-status"
  run "$REPO/deploy/publish.sh" owner@server.example
  expect_failure
  expect_output "ESKİ SÜRÜM ÇALIŞIYOR"
  echo 1 > "$FAKE/ssh-status"
  run "$REPO/deploy/publish.sh" owner@server.example
  expect_failure
  expect_output "YAYIN BAŞARISIZ"
}

finish_setup
check "setup: first run" first_setup
check "setup: second run changes nothing" second_setup
check "setup: licence refused" licence_refused
check "setup: licence is not taken from the settings file" licence_not_from_settings
check "setup: lost sa password is not replaced" lost_sa_password
check "setup: runtime older than 10.0.16" old_runtime
check "setup: database with another collation" other_collation
check "setup: SQL Server listening outside" sql_open_to_the_world
check "setup: company name that breaks the settings file" wrong_company_name
check "ssh: no key, passwords stay on" ssh_without_key
check "ssh: key never used, passwords stay on" ssh_key_never_used
check "ssh: working key, passwords off" ssh_key_works
check "ssh: refused setting is taken back" ssh_setting_refused
check "ssh: no work address, open to all" ssh_no_address
check "ssh: work address, connected from it" ssh_address_from_there
check "ssh: work address, connected from elsewhere" ssh_address_from_elsewhere
check "ssh: second run keeps the restriction" ssh_rerun_keeps_restriction
check "backup: no remote" backup_without_remote
check "backup: with remote" backup_with_remote
check "backup: retention 30 there, 7 here" retention
check "backup: retention after a long gap" retention_after_a_long_gap
check "backup: SQL backup fails" backup_sql_fails
check "backup: verification fails" backup_verify_fails
check "backup: encryption fails" backup_encryption_fails
check "backup: upload fails" backup_upload_fails
check "backup: upload arrives incomplete" backup_upload_cut
check "backup: no public key" backup_no_key
check "backup: disk full" backup_disk_full
check "backup: another one is running" backup_already_running
check "restore: trial" restore_trial
check "restore: trial finds corruption" restore_trial_corrupt
check "restore: trial finds fewer movements" restore_trial_fewer_movements
check "restore: trial of the remote copy" restore_from_remote
check "restore: wrong private key" restore_wrong_key
check "restore: real, not confirmed" restore_real_unconfirmed
check "restore: real" restore_real
check "restore: real, safety backup fails" restore_real_no_safety_backup
check "restore: real, with an older release" restore_real_with_release
check "release: first one" first_release
check "release: first one, no user made" first_release_without_user
check "release: stop, backup, start" release_order
check "release: backup fails" release_backup_fails
check "release: unhealthy, database unchanged" release_unhealthy_same_database
check "release: unhealthy, database migrated" release_unhealthy_migrated
check "release: damaged upload" release_damaged_upload
check "release: keeps five" release_keeps_five
check "admin: settings and user" admin_command
check "every script asks for root" not_root
check "publish: clean tree" publish_clean
check "publish: dirty tree" publish_dirty
check "publish: unpushed commit" publish_unpushed
check "publish: failure is reported" publish_reports_failure

report
STATUS=$?
if [[ "$FINISHED_SERVER" == */tmp.* ]]; then rm -rf "$FINISHED_SERVER"; fi
exit "$STATUS"
