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
BACKED_UP_SERVER=""
TOOLS=(id chown sync sleep flock systemctl curl age age-keygen rclone dpkg dpkg-query apt-get dotnet gpg caddy
  timedatectl useradd getent runuser sshd ssh-keygen journalctl ss ufw ssh scp setsid passwd date)
REAL_PATH="$PATH"
IDENTITY=AGE-SECRET-KEY-1GOODKEY123456

# ---- Tools of the tests ----

new_server() { # an empty Ubuntu 24.04
  FAKE="$(mktemp -d)"
  export FAKE OTOMASYON_ROOT="$FAKE/root" PATH="$FAKE/bin:$REAL_PATH" HEALTH_PAUSE=0 HEALTH_TIMEOUT=5 SQL_TRIES=2 SQL_PAUSE=0
  export SUDO_USER=owner
  ROOT="$OTOMASYON_ROOT"
  mkdir -p "$FAKE/bin" "$ROOT"/{etc/{apt/{sources.list.d,preferences.d,apt.conf.d},systemd/system,ssh/sshd_config.d},usr/share/keyrings,proc,root,home/owner/.ssh}
  tee "${TOOLS[@]/#/$FAKE/bin/}" < "$TESTS/stand-in.sh" > /dev/null
  chmod +x "$FAKE/bin"/*
  printf 'ID=ubuntu\nVERSION_ID="24.04"\n' > "$ROOT/etc/os-release"
  printf 'MemTotal:        4015000 kB\n' > "$ROOT/proc/meminfo"
  echo Etc/UTC > "$FAKE/zone"
  echo 10.0.16 > "$FAKE/runtime-offered"
  echo "SQL_Latin1_General_CP1_CI_AS|1|1|SIMPLE" > "$FAKE/database-options"
  echo "120|5000|7" > "$FAKE/counts"
  printf 'objects|400|2026-12-31T10:00:00\ninventory|20261231_Last\n' > "$FAKE/schema"
  echo owner > "$FAKE/users"
  touch "$FAKE/packages" "$FAKE/databases" "$FAKE/calls" "$FAKE/sql"
}

# The answers of a first setup in the order they are asked.
first_answers() { # work address, then what is asked about narrowing SSH
  printf '%s\n' stok.example.com.tr "Örnek Rulman & Kayış Ltd. Şti." yonetici "Ayşe Yılmaz" "${1:-}"
  if (($# > 1)); then printf '%s\n' "${@:2}"; fi
  printf '%s\n' "" 123456 "KABUL EDİYORUM"
}

use_ssh_key() { # the owner's key is there and has been used
  echo "ssh-ed25519 AAAA owner" > "$ROOT/home/owner/.ssh/authorized_keys"
  echo "Accepted publickey for owner from 203.0.113.9 port 5 ssh2" > "$FAKE/sshlog"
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

copy_server() { # of a finished one
  FAKE="$(mktemp -d)"
  cp -a "$1/." "$FAKE/"
  export FAKE OTOMASYON_ROOT="$FAKE/root" PATH="$FAKE/bin:$REAL_PATH"
  ROOT="$OTOMASYON_ROOT"
}

setup_server() { # the setup has just run
  copy_server "$FINISHED_SERVER"
  OUT="$(cat "$FAKE/output")"
}

finish_backup() {
  setup_server
  add_release 20270101-100000
  set_remote
  run "$DEPLOY/backup.sh"
  [[ $CODE == 0 ]] || { echo "$OUT"; echo "backup itself failed"; exit 1; }
  BACKED_UP_SERVER="$FAKE"
}

server_with_backup() { # release 20270101-100000 runs, and there is one backup, here and at the target
  copy_server "$BACKED_UP_SERVER"
  add_release 20270101-100000 # the link of the copy still leads to the original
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
set_ping() { sed -i 's|^BACKUP_PING_URL=.*|BACKUP_PING_URL="https://ping.example/secret"|' "$ROOT/etc/otomasyon/backup.env"; }
backup_status() { sed -nE 's/^RESULT="(.*)"$/\1/p' "$ROOT/var/backups/otomasyon/status"; }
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
  echo "Turkish_CI_AS|1|1|SIMPLE" > "$FAKE/database-options"
  : > "$FAKE/sql"
  run "$DEPLOY/server-setup.sh" <<< ""
  expect_failure
  expect_no_sql "ALTER DATABASE"
}

sql_open_to_the_world() {
  setup_server
  echo 0.0.0.0 > "$FAKE/sql-address"
  echo > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_failure
  expect_output "dışarıya da açık"
}

wrong_company_name() {
  new_server # stops at the licence: the settings are written before it
  { echo stok.example.com.tr; echo 'Fir"ma'; printf 'Fir\033ma\n'; echo 'Fir$(id)ma'; first_answers | tail -n +2 | grep -v KABUL; } > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_output "Lisans kabul edilmedi"
  expect_output 'Geçersiz değer: Fir"ma'
  grep -qx 'Organization__CompanyName="Örnek Rulman & Kayış Ltd. Şti."' "$ROOT/etc/otomasyon/otomasyon.env" || problem "wrong name"
}

sql_setup_cut_off() {
  new_server
  touch "$FAKE/cut-setup"
  first_answers > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_failure
  local password
  password="$(cat "$ROOT/etc/otomasyon/sa.password")"
  run "$DEPLOY/server-setup.sh" <<< $'\nKABUL EDİYORUM'
  expect_code 0
  expect_equal "$(grep -c '^mssql-conf -n setup' "$FAKE/calls")" 2
  expect_equal "$(cat "$ROOT/etc/otomasyon/sa.password")" "$password"
  expect_file "$ROOT/etc/otomasyon/.sql-setup-done"
}

sql_setup_mark_lost() {
  setup_server
  rm "$ROOT/etc/otomasyon/.sql-setup-done"
  : > "$FAKE/calls"
  run "$DEPLOY/server-setup.sh" <<< ""
  expect_code 0
  expect_no_call "mssql-conf"
  # With a database there and a sign-in that fails, Microsoft's setup must not run over it.
  rm "$ROOT/etc/otomasyon/.sql-setup-done"
  touch "$FAKE/sa-not-set" "$ROOT/var/opt/mssql/data/Otomasyon.mdf"
  run "$DEPLOY/server-setup.sh" <<< $'\nKABUL EDİYORUM'
  expect_failure
  expect_no_call "mssql-conf"
}

database_options_cut_off() {
  setup_server
  echo "SQL_Latin1_General_CP1_CI_AS|0|0|FULL" > "$FAKE/database-options"
  : > "$FAKE/sql"
  run "$DEPLOY/server-setup.sh" <<< ""
  expect_code 0
  expect_no_sql "CREATE DATABASE"
  expect_sql "SET READ_COMMITTED_SNAPSHOT ON"
  add_release 20270101-100000
  : > "$FAKE/sql"
  run "$DEPLOY/server-setup.sh" <<< ""
  expect_code 0
  expect_no_sql "ALTER DATABASE" # connections of a live application are not cut
}

setup_keeps_application_held() {
  setup_server
  add_release 20270101-100000
  printf 'HELD="1"\n' > "$ROOT/opt/otomasyon/release.state"
  rm -f "$FAKE/enabled"
  run "$DEPLOY/server-setup.sh" <<< ""
  expect_code 0
  expect_no_file "$FAKE/enabled"
  expect_output "BİLEREK DURDURULMUŞ"
}

# ---- SSH ----
# The setup runs a second time on a finished server here, which takes half as long and decides the same way.

ssh_without_key() {
  setup_server
  expect_no_file "$ROOT/etc/ssh/sshd_config.d/10-otomasyon.conf"
  expect_output "SSH anahtarı yok"
}

ssh_key_never_used() {
  setup_server
  echo "ssh-ed25519 AAAA owner" > "$ROOT/home/owner/.ssh/authorized_keys"
  echo "Accepted password for owner from 203.0.113.9 port 5" > "$FAKE/sshlog"
  echo > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  expect_no_file "$ROOT/etc/ssh/sshd_config.d/10-otomasyon.conf"
}

ssh_key_works() {
  setup_server
  use_ssh_key
  printf '%s\n' "" DENEDİM > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  grep -qx "PasswordAuthentication no" "$ROOT/etc/ssh/sshd_config.d/10-otomasyon.conf" || problem "password still on"
  expect_call "systemctl try-restart ssh.service"
  expect_output "Parolayla giriş kapatıldı"
}

ssh_setting_refused() {
  setup_server
  use_ssh_key
  touch "$FAKE/fail-sshd"
  printf '%s\n' "" DENEDİM > "$FAKE/answers"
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
  setup_server
  echo "0 0 10.0.0.5:22 [::ffff:203.0.113.9]:51000" > "$FAKE/peers"
  printf '%s\n' 203.0.113.9 DENEDİM > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  grep -q '^ufw allow from 203.0.113.9 to any port 22 proto tcp' "$FAKE/rules" || problem "no rule for the address"
  ! grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "SSH still open to all"
}

ssh_address_from_elsewhere() {
  setup_server
  echo "0 0 10.0.0.5:22 198.51.100.7:51000" > "$FAKE/peers"
  printf '%s\n' 203.0.113.9 DENEDİM hayir > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "locked out"
  ! grep -q 'from 203.0.113.9' "$FAKE/rules" || problem "restricted without confirmation"
}

ssh_rerun_keeps_restriction() {
  setup_server
  echo "0 0 10.0.0.5:22 203.0.113.9:51000" > "$FAKE/peers"
  printf '%s\n' 203.0.113.9 DENEDİM > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < /dev/null
  expect_code 0
  ! grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "second run opened SSH to all"
  expect_output "SSH zaten daraltılmış; yalnız şu adreslere açık: 203.0.113.9"
}

ssh_half_done_restriction() {
  setup_server
  echo "ufw allow from 203.0.113.9 to any port 22 proto tcp comment 'SSH isyeri'" >> "$FAKE/rules"
  echo "ufw limit OpenSSH" >> "$FAKE/rules" # as a provider's image may have it
  echo "0 0 10.0.0.5:22 203.0.113.9:51000" > "$FAKE/peers"
  run "$DEPLOY/server-setup.sh" < /dev/null
  expect_code 0
  expect_no_output "SSH zaten daraltılmış"
  expect_output "HERKESE AÇAN"
  grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "narrowed although the console was not tried"
  run "$DEPLOY/server-setup.sh" <<< $'\nDENEDİM'
  expect_code 0
  expect_output "SSH artık yalnız şu adreslere açık: 203.0.113.9"
  expect_equal "$(grep -cE '22/tcp|OpenSSH' "$FAKE/rules")" 0
  grep -q '^ufw allow from 203.0.113.9 to any port 22 proto tcp' "$FAKE/rules" || problem "the address lost its rule"
}

ssh_rule_the_script_does_not_know() {
  setup_server
  echo "ufw allow from 203.0.113.9 to any port 22 proto tcp comment 'SSH isyeri'" > "$FAKE/rules"
  echo "ufw allow 22,2200/tcp" >> "$FAKE/rules"
  echo "0 0 10.0.0.5:22 203.0.113.9:51000" > "$FAKE/peers"
  run "$DEPLOY/server-setup.sh" <<< $'\nDENEDİM'
  expect_code 0
  expect_no_output "SSH zaten daraltılmış"
  expect_no_output "SSH artık yalnız"
  expect_output "SSH HÂLÂ HERKESE AÇIK (allow 22,2200/tcp)"
}

allowed_addresses() { # port: of the rules, in their order
  sed -nE "s/^ufw allow from ([0-9.]+) to any port $1 proto tcp.*/\1/p" "$FAKE/rules" | paste -sd ' '
}

ssh_several_addresses() { # connected from the second one
  setup_server
  echo "0 0 10.0.0.5:22 198.51.100.7:51000" > "$FAKE/peers"
  : > "$FAKE/calls"
  printf '%s\n' "203.0.113.9, 198.51.100.7,192.0.2.4  203.0.113.9" DENEDİM > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  expect_output "İşyerlerinin ve deponun sabit IP adresleri, aralarında boşlukla (yoksa boş bırakın; SSH yalnız anahtarla açık kalır):"
  expect_equal "$(allowed_addresses 22)" "203.0.113.9 198.51.100.7 192.0.2.4"
  ! grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "SSH still open to all"
  expect_no_output KISITLA
  expect_output "SSH artık yalnız şu adreslere açık: 203.0.113.9, 198.51.100.7, 192.0.2.4"
  expect_output " - SSH yalnız şu adreslere açık: 203.0.113.9, 198.51.100.7, 192.0.2.4"
  # Every address has its rule before the general one goes.
  expect_equal "$(grep -E '^ufw (allow proto|delete)' "$FAKE/calls" | tail -n 1)" "ufw delete allow 22/tcp"
}

ssh_one_address_invalid() {
  setup_server
  echo "0 0 10.0.0.5:22 203.0.113.9:51000" > "$FAKE/peers"
  printf '%s\n' "203.0.113.9 198.51.100.777" "203.0.113.9 198.51.100.7" DENEDİM > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  expect_output "Geçersiz IP adresi: 198.51.100.777"
  expect_equal "$(allowed_addresses 22)" "203.0.113.9 198.51.100.7"
  # In the settings file, with nobody there to correct it: nothing changes.
  echo 'WORK_IP="192.0.2.4, 192.0.2.04"' > "$FAKE/setup.env"
  run "$DEPLOY/server-setup.sh" --settings "$FAKE/setup.env" < /dev/null
  expect_failure
  expect_output "Geçersiz IP adresi: 192.0.2.04"
  expect_equal "$(allowed_addresses 22)" "203.0.113.9 198.51.100.7"
}

ssh_address_added_later() {
  local before
  setup_server
  sed -i '/22\/tcp/d' "$FAKE/rules"
  echo "ufw allow from 203.0.113.9 to any port 22 proto tcp comment 'SSH isyeri'" >> "$FAKE/rules"
  echo "0 0 10.0.0.5:22 192.0.2.50:51000" > "$FAKE/peers"
  : > "$FAKE/calls"
  run "$DEPLOY/server-setup.sh" <<< 198.51.100.7
  expect_code 0
  expect_output "SSH izni olan adresler: 203.0.113.9"
  expect_output "(Enter: yukarıdaki adresler aynen kalır):"
  expect_no_output "DİKKAT"
  expect_no_output "DENEDİM"
  expect_no_output "KISITLA"
  expect_equal "$(allowed_addresses 22)" "203.0.113.9 198.51.100.7"
  expect_output "yalnız şu adreslere açık: 203.0.113.9, 198.51.100.7"
  expect_output "sudo ufw delete allow proto tcp from 203.0.113.9 to any port 22"
  expect_no_output "delete allow proto tcp from 198.51.100.7"
  expect_no_call "ufw delete"
  expect_no_call "ufw allow 22/tcp"
  before="$(cat "$FAKE/rules")"
  : > "$FAKE/calls"
  run "$DEPLOY/server-setup.sh" <<< ""
  expect_code 0
  expect_equal "$(cat "$FAKE/rules")" "$before"
  expect_no_call "ufw allow proto"
  expect_no_output "sudo ufw delete allow"
}

ssh_cut_off_between_rules() {
  setup_server
  echo "0 0 10.0.0.5:22 203.0.113.9:51000" > "$FAKE/peers"
  echo 198.51.100.7 > "$FAKE/cut-rule"
  printf '%s\n' "203.0.113.9 198.51.100.7" DENEDİM > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_failure
  expect_equal "$(allowed_addresses 22)" "203.0.113.9"
  grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "the general rule went before every address had its own"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  expect_output "DİKKAT: Daraltma tamamlanmamış"
  expect_equal "$(allowed_addresses 22)" "203.0.113.9 198.51.100.7"
  ! grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "SSH still open to all"
}

ssh_cut_off_between_ports() { # Enter finishes the second port with the addresses of the first
  setup_server
  printf 'LISTEN 0 1 0.0.0.0:2022 0.0.0.0:*\n' > "$FAKE/listening"
  echo '0 0 10.0.0.5:2022 198.51.100.7:51000 users:(("sshd",pid=1,fd=4))' > "$FAKE/connections"
  echo "0 0 10.0.0.5:2022 198.51.100.7:51000" > "$FAKE/peers"
  sed -i '/22\/tcp/d' "$FAKE/rules"
  printf "ufw allow from %s to any port 22 proto tcp comment 'SSH isyeri'\n" 203.0.113.9 198.51.100.7 >> "$FAKE/rules"
  echo "ufw allow 2022/tcp comment 'SSH'" >> "$FAKE/rules"
  run "$DEPLOY/server-setup.sh" <<< $'\nDENEDİM'
  expect_code 0
  expect_equal "$(allowed_addresses 22)" "203.0.113.9 198.51.100.7"
  expect_equal "$(allowed_addresses 2022)" "203.0.113.9 198.51.100.7"
  ! grep -q '22/tcp' "$FAKE/rules" || problem "SSH still open to all"
}

ssh_other_ports() {
  setup_server
  printf 'Listen=0.0.0.0:2222 (Stream)\nListen=[::]:2222 (Stream)\n' > "$FAKE/ssh-socket"
  # Connected through 2022; the tunnel to SQL Server and a reverse tunnel are no doors.
  printf '0 0 10.0.0.5:2022 198.51.100.7:51000 users:(("sshd",pid=1,fd=4))\n0 0 127.0.0.1:40000 127.0.0.1:1433 users:(("sshd",pid=1,fd=9))\n0 0 10.0.0.5:5555 198.51.100.8:443 users:(("sshd",pid=1,fd=9))\n0 0 10.0.0.5:443 198.51.100.8:40 users:(("caddy",pid=2,fd=9))\n' > "$FAKE/connections"
  printf 'LISTEN 0 1 0.0.0.0:2022 0.0.0.0:*\nLISTEN 0 1 *:443 *:*\nLISTEN 0 1 0.0.0.0:2222 0.0.0.0:*\n' > "$FAKE/listening"
  echo > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  expect_equal "$(grep -oE "^ufw allow [0-9]+/tcp comment 'SSH'" "$FAKE/rules" | grep -oE '[0-9]+' | tr '\n' ' ')" "22 2022 2222 "
  expect_output "birden çok kapıda"
}

ssh_no_console_password() {
  setup_server
  use_ssh_key
  touch "$FAKE/no-passwords"
  echo "0 0 10.0.0.5:22 203.0.113.9:51000" > "$FAKE/peers"
  printf '%s\n' 203.0.113.9 > "$FAKE/answers"
  run "$DEPLOY/server-setup.sh" < "$FAKE/answers"
  expect_code 0
  expect_output "sudo passwd owner"
  expect_no_file "$ROOT/etc/ssh/sshd_config.d/10-otomasyon.conf"
  grep -q '^ufw allow 22/tcp' "$FAKE/rules" || problem "narrowed without a way back"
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
  set_ping
  mkdir "$ROOT/var/backups/otomasyon/.work-killed" # left by a run that was killed
  echo data > "$ROOT/var/opt/mssql/backup/otomasyon-20260101-020000.bak"
  run "$DEPLOY/backup.sh"
  expect_code 0
  expect_no_file "$ROOT/var/backups/otomasyon/.work-killed"
  expect_no_file "$ROOT/var/opt/mssql/backup/otomasyon-20260101-020000.bak"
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

old_copies() { # there and here
  mkdir -p "$FAKE/remote/otomasyon"
  for day in 5 6 8 20 29 31 45; do echo old > "$FAKE/remote/otomasyon/$(days_ago $day)"; done
  for day in 5 6 8 20 29 31 45; do echo old > "$ROOT/var/backups/otomasyon/$(days_ago $day)"; done
  echo mine > "$FAKE/remote/otomasyon/holiday.jpg"
}

retention() {
  setup_server
  set_remote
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
  local remote_before local_before last_success
  server_with_backup
  old_copies
  last_success="$(grep LAST_SUCCESS "$ROOT/var/backups/otomasyon/status")"
  remote_before="$(archives "$FAKE/remote/otomasyon")"
  local_before="$(archives "$ROOT/var/backups/otomasyon")"
  sed -i 's|^BACKUP_PING_URL=.*|BACKUP_PING_URL="https://ping.example/x"|' "$ROOT/etc/otomasyon/backup.env"
  touch "$FAKE/$1"
  run "$DEPLOY/backup.sh" --stamp 20300101-020000
  expect_failure
  expect_output "HATA: YEDEK"
  grep -qx 'RESULT="failed"' "$ROOT/var/backups/otomasyon/status" || problem "status is not 'failed'"
  grep -qxF "$last_success" "$ROOT/var/backups/otomasyon/status" || problem "last success was lost"
  expect_no_file "$FAKE/pings"
  expect_file "$FAKE/remote/otomasyon/$(days_ago 45)"
  expect_file "$ROOT/var/backups/otomasyon/$(days_ago 45)"
  [[ "$(archives "$FAKE/remote/otomasyon")" -ge "$remote_before" && "$(archives "$ROOT/var/backups/otomasyon")" -ge "$local_before" ]] \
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

expect_refused_target() { # what the owner wrote
  run "$DEPLOY/backup.sh"
  [[ $CODE != 0 && "$(backup_status)" == failed ]] || problem "accepted: $1 (exit $CODE, $(backup_status))"
  expect_no_file "$FAKE/pings"
  expect_no_output "Yedek tamamlandı"
  expect_no_call "rclone copyto"
  expect_equal "$(archives "$ROOT/var/backups/otomasyon")" 1 # the copy here is made all the same
  find "$ROOT/var/backups/otomasyon" -name '*.age' -delete
}

backup_target_on_this_server() {
  local value
  setup_server
  set_ping
  for value in yedek/otomasyon baska:otomasyon; do
    sed -i "s|^BACKUP_REMOTE=.*|BACKUP_REMOTE=\"$value\"|" "$ROOT/etc/otomasyon/backup.env"
    expect_refused_target "$value"
  done
  for value in yedekler /mnt/yedek ./yedek:x ":local:/mnt/yedek" "yedek,type=local:x"; do
    if (. "$DEPLOY/lib/common.sh"; check_remote "$value") 2> /dev/null; then problem "accepted: $value"; fi
  done
  (. "$DEPLOY/lib/common.sh"; check_remote "yedek:") 2> /dev/null || problem "refused: yedek:"
  for value in alias crypt; do
    echo "$value" > "$FAKE/remote-type"
    if (. "$DEPLOY/lib/common.sh"; check_remote yedek:x) 2> /dev/null; then problem "accepted: type $value"; fi
  done
  echo local > "$FAKE/remote-type"
  set_remote
  expect_refused_target "type local"
  run "$DEPLOY/restore.sh" --from-remote latest <<< "$IDENTITY"
  expect_failure
  expect_no_call "rclone lsf"
}

backup_settings_mistyped() {
  local line
  setup_server
  set_ping
  for line in 'BACKUP_REMOTE = "yedek:oto"' 'BACKUP_REMOTE="yedek:yedek\\oto"' 'BACKUP_REMOT="yedek:oto"' 'BACKUP_REMOTE="yedek:oto'; do
    sed -i -E "s|^BACKUP_REMOT.*|$line|" "$ROOT/etc/otomasyon/backup.env"
    if [[ "$line" == *'oto' ]]; then echo local > "$FAKE/remote-type"; fi
    expect_refused_target "$line"
  done
}

backup_local_no_ping() {
  setup_server
  set_ping
  run "$DEPLOY/backup.sh"
  expect_code 0
  expect_equal "$(backup_status)" local
  expect_no_file "$FAKE/pings"
}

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
  server_with_backup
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
  server_with_backup
  touch "$FAKE/corrupt"
  run "$DEPLOY/restore.sh" latest <<< "$IDENTITY"
  expect_failure
  expect_equal "$(cat "$FAKE/databases")" "Otomasyon"
}

restore_trial_fewer_movements() {
  server_with_backup
  echo "120|4999|7" > "$FAKE/trial-counts"
  run "$DEPLOY/restore.sh" latest <<< "$IDENTITY"
  expect_failure
  expect_output "Kayıt sayıları tutmuyor"
}

restore_from_remote() {
  server_with_backup
  rm "$ROOT"/var/backups/otomasyon/*.age
  run "$DEPLOY/restore.sh" --from-remote latest <<< "$IDENTITY"
  expect_code 0
  expect_output "DENEME BAŞARILI"
}

restore_wrong_key() {
  server_with_backup
  run "$DEPLOY/restore.sh" latest <<< "AGE-SECRET-KEY-1OTHER"
  expect_failure
  expect_output "anahtar yanlış"
}

restore_real_unconfirmed() {
  server_with_backup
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
  server_with_backup
  touch "$FAKE/fail-backup"
  run "$DEPLOY/restore.sh" --real latest <<< "$IDENTITY"$'\nstok.example.com.tr'
  expect_failure
  expect_no_sql "RESTORE DATABASE [Otomasyon]"
  expect_file "$FAKE/running"
}

restore_real_with_release() {
  server_with_backup
  add_release 20270102-100000
  run "$DEPLOY/restore.sh" --real --release 20270101-100000 latest <<< "$IDENTITY"$'\nstok.example.com.tr'
  expect_code 0
  expect_equal "$(live_release)" 20270101-100000
}

restore_real_older_release() {
  setup_server
  add_release 20270101-100000
  add_release 20270102-100000
  run "$DEPLOY/backup.sh"
  add_release 20270101-100000 # went back afterwards
  : > "$FAKE/calls"
  run "$DEPLOY/restore.sh" --real latest <<< "$IDENTITY"$'\nstok.example.com.tr'
  expect_failure
  expect_output "sudo otomasyon-restore --real --release 20270102-100000 otomasyon-"
  expect_no_call "systemctl stop otomasyon.service"
  expect_no_sql "RESTORE DATABASE [Otomasyon]"
  rm -r "$ROOT/opt/otomasyon/releases/20270102-100000"
  run "$DEPLOY/restore.sh" --real latest <<< "$IDENTITY"$'\nstok.example.com.tr'
  expect_failure
  expect_output "20270102-100000 sunucudan silinmiş"
  expect_no_call "systemctl stop otomasyon.service"
}

restore_real_fails() {
  server_with_backup
  touch "$FAKE/fail-real-restore"
  run "$DEPLOY/restore.sh" --real latest <<< "$IDENTITY"$'\nstok.example.com.tr'
  expect_failure
  expect_output "Uygulama DURDURULMUŞ"
  expect_output "sudo otomasyon-restore --real --skip-safety-backup --release 20270101-100000 otomasyon-"
  expect_no_file "$FAKE/running"
  expect_no_file "$FAKE/enabled" # a reboot does not start it on half a database
  # Publishing now must not start the application either.
  upload_release
  rm "$FAKE/fail-real-restore"
  touch "$FAKE/fail-backup"
  release 20270102-100000
  expect_code 1
  expect_no_file "$FAKE/running"
}

restore_real_signals() {
  server_with_backup
  echo HUP > "$FAKE/signal" # Ctrl-C takes the same way; it cannot be sent to a job in the background
  run "$DEPLOY/restore.sh" --real latest <<< "$IDENTITY"$'\nstok.example.com.tr'
  expect_code 0
  expect_file "$FAKE/running"
  expect_file "$FAKE/enabled"
  expect_call "setsid --wait"
  echo TERM > "$FAKE/signal"
  run "$DEPLOY/restore.sh" --real latest <<< "$IDENTITY"$'\nstok.example.com.tr'
  expect_failure
  expect_output "Uygulama DURDURULMUŞ"
  expect_output "sudo otomasyon-restore --real --skip-safety-backup"
}

restore_disk_full() {
  server_with_backup
  echo 900000000000000 > "$FAKE/file-size"
  run "$DEPLOY/restore.sh" latest <<< "$IDENTITY"
  expect_failure
  expect_output "Disk alanı yetmiyor"
  expect_no_sql "RESTORE DATABASE"
}

# ---- Release ----

release() { # stamp digest: the server's clock is a minute after the stamp
  date -d "${1:0:4}-${1:4:2}-${1:6:2} ${1:9:2}:${1:11:2}:${1:13:2} 1 minute" +%s > "$FAKE/now"
  run "$DEPLOY/server/release.sh" "$FAKE/upload.tar.gz" "$1" "${2:-$DIGEST}"
}
state() { sed -nE "s/^$1=\"(.*)\"\$/\1/p" "$ROOT/opt/otomasyon/release.state"; }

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
  expect_code 42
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
  expect_no_file "$FAKE/enabled"
}

release_two_failures() {
  local back="sudo otomasyon-restore --real --release 20270101-100000 otomasyon-20270102-100000.tar.gz.age" old
  setup_server
  add_release 20270101-100000
  printf '20270102-100000\n20270103-100000\n' > "$FAKE/bad"
  echo 20270102-100000 > "$FAKE/migrating"
  upload_release
  release 20270102-100000
  upload_release
  : > "$FAKE/calls"
  release 20270103-100000 # changes nothing more, but the one before it is no way back
  expect_code 1
  expect_output "$back"
  expect_no_output "ESKİ SÜRÜM ÇALIŞIYOR"
  expect_no_file "$FAKE/running"
  expect_no_file "$FAKE/enabled"
  expect_equal "$(live_release)" 20270103-100000
  # Its backup outlives the seven days.
  old="$(days_ago 50)"
  for day in 40 41 42 43 44 45; do echo old > "$ROOT/var/backups/otomasyon/$(days_ago $day)"; done
  echo old > "$ROOT/var/backups/otomasyon/$old"
  sed -i "s/^BACK_STAMP=.*/BACK_STAMP=\"${old:10:15}\"/" "$ROOT/opt/otomasyon/release.state"
  run "$DEPLOY/backup.sh"
  expect_code 0
  expect_file "$ROOT/var/backups/otomasyon/$old"
  expect_no_file "$ROOT/var/backups/otomasyon/$(days_ago 45)"
  # A release that works ends all this.
  upload_release
  release 20270104-100000
  expect_code 0
  expect_file "$FAKE/enabled"
  expect_equal "$(state GOOD_RELEASE)|$(state BACK_STAMP)|$(state HELD)" "20270104-100000||"
}

release_way_back_works() {
  setup_server
  add_release 20270101-100000
  upload_release
  echo 20270102-100000 > "$FAKE/bad"
  echo 20270102-100000 > "$FAKE/migrating"
  release 20270102-100000
  run "$DEPLOY/restore.sh" --real --release 20270101-100000 otomasyon-20270102-100000.tar.gz.age <<< "$IDENTITY"$'\nstok.example.com.tr'
  expect_code 0
  expect_equal "$(live_release)" 20270101-100000
  expect_file "$FAKE/running"
  expect_file "$FAKE/enabled"
  expect_equal "$(state GOOD_RELEASE)|$(state BACK_STAMP)|$(state HELD)" "20270101-100000||"
}

release_first_fails_twice() {
  setup_server
  printf '20270101-100000\n20270102-100000\n' > "$FAKE/bad"
  upload_release
  release 20270101-100000
  expect_code 1
  upload_release
  release 20270102-100000
  expect_code 1
  expect_output "henüz çalışmış bir sürüm yok"
  expect_no_file "$FAKE/running"
}

release_damaged_archive() { # arrives as it was sent, but cannot be unpacked: tar's own code is 2
  setup_server
  add_release 20270101-100000
  echo "no archive" > "$FAKE/upload.tar.gz"
  DIGEST="$(sha256sum "$FAKE/upload.tar.gz" | cut -d ' ' -f 1)"
  release 20270102-100000
  expect_code 1
  expect_output "Arşiv açılamadı"
  expect_file "$FAKE/running"
  expect_no_file "$FAKE/upload.tar.gz"
}

release_wrong_clock() {
  setup_server
  add_release 20270101-100000
  upload_release
  date -d "2027-01-02 10:00" +%s > "$FAKE/now"
  run "$DEPLOY/server/release.sh" "$FAKE/upload.tar.gz" 20270102-110000 "$DIGEST"
  expect_code 1
  expect_output "saatiyle tutmuyor"
  expect_no_call "systemctl stop otomasyon.service"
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

release_keeps_desktop_package() {
  local releases
  setup_server
  releases="$ROOT/opt/otomasyon/releases"
  add_release 20270101-100000
  upload_release
  release 20270102-100000 # neither has one
  expect_code 0
  expect_no_file "$releases/20270102-100000/masaustu"
  mkdir "$releases/20270102-100000/masaustu"
  echo first > "$releases/20270102-100000/masaustu/releases.win.json"
  upload_release
  release 20270103-100000
  expect_code 0
  [[ "$releases/20270103-100000/masaustu/releases.win.json" -ef "$releases/20270102-100000/masaustu/releases.win.json" ]] \
    || problem "the package was not taken over as a link"
  mkdir "$FAKE/build/masaustu"
  echo second > "$FAKE/build/masaustu/releases.win.json"
  upload_release
  release 20270104-100000 # brings its own
  expect_code 0
  expect_equal "$(cat "$releases"/2027010[34]-100000/masaustu/releases.win.json | tr '\n' ' ')" "first second "
  expect_equal "$(ls "$releases/20270104-100000/masaustu")" releases.win.json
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
  local notices
  new_server
  REPO="$FAKE/repo"
  mkdir -p "$REPO/deploy/lib" "$REPO/src/Desktop/Otomasyon.Desktop/Update"
  cp "$DEPLOY/publish.sh" "$DEPLOY/masaustu-paket.sh" "$REPO/deploy/"
  cp "$DEPLOY/lib/masaustu-imza.sh" "$REPO/deploy/lib/"
  echo '<PackageVersion Include="Microsoft.AspNetCore.Components.WebView" Version="10.0.99" />' > "$REPO/Directory.Packages.props"
  for notices in microsoft.{netcore.app.runtime.win-x64,aspnetcore.signalr.client,aspnetcore.components.webview}; do
    mkdir -p "$FAKE/nuget/$notices/10.0.99"
    echo "notices of $notices" > "$FAKE/nuget/$notices/10.0.99/THIRD-PARTY-NOTICES.txt"
  done
  # Never the key of whoever runs this.
  unset MASAUSTU_OZEL_ANAHTAR MASAUSTU_ACIK_ANAHTAR MASAUSTU_KIMLIK
  export USERPROFILE="$FAKE/home"
  PRIVATE_KEY="$FAKE/home/.otomasyon/masaustu-imza.pem"
  PUBLIC_KEY="$REPO/src/Desktop/Otomasyon.Desktop/Update/masaustu-imza.pub.pem"
  git init -q --bare "$FAKE/origin.git"
  (cd "$REPO" && git init -q -b main && git config user.name test && git config user.email test@example.com \
    && git config core.autocrlf false && git add . && git commit -qm first && git remote add origin "$FAKE/origin.git" \
    && git push -qu origin main)
}

add_desktop_key() { # made, committed and pushed
  "$REPO/deploy/masaustu-paket.sh" --anahtar-olustur > /dev/null || problem "no key was made"
  (cd "$REPO" && git add "$PUBLIC_KEY" && git commit -qm key && git push -q)
}

desktop_key() {
  local before secret
  new_repository
  run "$REPO/deploy/masaustu-paket.sh" --anahtar-olustur
  expect_code 0
  expect_output "git add src/Desktop/Otomasyon.Desktop/Update/masaustu-imza.pub.pem"
  secret="$(sed -n 2p "$PRIVATE_KEY")"
  [[ ${#secret} == 64 ]] || problem "no private key"
  expect_no_output "$secret"
  ! grep -rqF "$secret" "$REPO" || problem "the private key is in the repository"
  before="$(cat "$PRIVATE_KEY" "$PUBLIC_KEY")"
  run "$REPO/deploy/masaustu-paket.sh" --anahtar-olustur
  expect_failure
  expect_output "Anahtar zaten var"
  rm "$PUBLIC_KEY" # as in another checkout
  run "$REPO/deploy/masaustu-paket.sh" --anahtar-olustur
  expect_code 0
  expect_equal "$(cat "$PRIVATE_KEY" "$PUBLIC_KEY")" "$before"
  rm "$PRIVATE_KEY" # as on another computer
  run "$REPO/deploy/masaustu-paket.sh" --anahtar-olustur
  expect_failure
  expect_output "Yedeğini (USB bellek)"
  expect_no_file "$PRIVATE_KEY"
}

desktop_package() {
  new_repository
  add_desktop_key
  run "$REPO/deploy/masaustu-paket.sh" --adres https://stok.example.com.tr 20270101-090305 "$FAKE/package"
  expect_code 0
  expect_equal "$(ls "$FAKE/package" | tr '\n' ' ')" \
    "Otomasyon-Kurulum.exe OtomasyonMasaustu-2027.101.903-full.nupkg releases.win.json releases.win.json.sig "
  openssl dgst -sha256 -verify "$PUBLIC_KEY" -signature "$FAKE/package/releases.win.json.sig" "$FAKE/package/releases.win.json" > /dev/null \
    || problem "the signature is wrong"
  expect_call "-p:Version=2027.101.903 -p:RuntimeFrameworkVersion=10.0.99"
  expect_call "-p:ServerAddress=https://stok.example.com.tr"
  expect_call "--packVersion 2027.101.903"
  expect_call "--shortcuts Desktop,StartMenuRoot"
  expect_output "Kurulum dosyasının SHA-256 özeti: $(sha256sum < "$FAKE/package/Otomasyon-Kurulum.exe" | cut -d ' ' -f 1)"
  expect_no_output "DENEME PAKETİ"
  expect_equal "$(grep -cE '^(our notices|notices of microsoft\.)' "$FAKE/packed-notices")" 4
}

desktop_package_relative_folder() { # named from where the caller stands
  new_repository
  add_desktop_key
  mkdir "$FAKE/elsewhere"
  cd "$FAKE/elsewhere" || return
  run "$REPO/deploy/masaustu-paket.sh" 20270101-090305 package
  expect_code 0
  expect_file "$FAKE/elsewhere/package/releases.win.json"
  expect_no_file "$REPO/package"
}

desktop_package_address() {
  new_repository
  add_desktop_key
  run "$REPO/deploy/masaustu-paket.sh" 20270101-090305 "$FAKE/without"
  expect_code 0
  expect_output "program ilk açılışta sorar"
  expect_no_call "-p:ServerAddress"
  echo 'OTOMASYON_ADRES="https://stok.example.com.tr"' > "$REPO/deploy/publish.env"
  run "$REPO/deploy/masaustu-paket.sh" 20270101-090305 "$FAKE/with"
  expect_code 0
  expect_call "-p:ServerAddress=https://stok.example.com.tr"
  : > "$FAKE/calls"
  for address in http://stok.example.com.tr stok.example.com.tr https://stok.example.com.tr/giris; do
    run "$REPO/deploy/masaustu-paket.sh" --adres "$address" 20270101-090305 "$FAKE/refused"
    expect_failure
    expect_output "https ile başlar"
  done
  expect_no_call "dotnet publish"
}

desktop_package_wrong_key() {
  new_repository
  run "$REPO/deploy/masaustu-paket.sh" 20270101-090305 "$FAKE/package"
  expect_failure
  expect_output "deploy/masaustu-paket.sh --anahtar-olustur"
  add_desktop_key
  mv "$PRIVATE_KEY" "$FAKE/usb"
  run "$REPO/deploy/masaustu-paket.sh" 20270101-090305 "$FAKE/package"
  expect_failure
  expect_output "özel yarısı bu bilgisayarda yok"
  openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out "$PRIVATE_KEY"
  run "$REPO/deploy/masaustu-paket.sh" 20270101-090305 "$FAKE/package"
  expect_failure
  expect_output "iki yarısı birbirine ait değil"
  expect_no_call "dotnet publish"
  expect_no_file "$FAKE/package"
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

publish_desktop() {
  local content
  new_repository
  run "$REPO/deploy/publish.sh" owner@server.example
  expect_code 0 # the web does not wait for the key
  expect_output "MASAÜSTÜ PAKETİ YOK"
  expect_output "deploy/masaustu-paket.sh --anahtar-olustur"
  add_desktop_key
  run "$REPO/deploy/publish.sh" owner@server.example
  expect_code 0
  content="$(tar -tzf "$FAKE/uploaded.tar.gz")"
  [[ "$content" == *./masaustu/Otomasyon-Kurulum.exe* && "$content" == *./masaustu/releases.win.json.sig* ]] || problem "no package in the archive"
  run "$REPO/deploy/publish.sh" --web-only owner@server.example
  expect_code 0
  content="$(tar -tzf "$FAKE/uploaded.tar.gz")"
  [[ "$content" == *Otomasyon.Api.dll* && "$content" != *masaustu* ]] || problem "--web-only sent the package"
}

publish_desktop_fails() {
  new_repository
  add_desktop_key
  touch "$FAKE/fail-package"
  run "$REPO/deploy/publish.sh" owner@server.example
  expect_failure
  expect_output "--web-only"
  expect_no_call "scp"
  expect_no_call "ssh"
}

publish_desktop_after_trial() { # the key and the id of a trial are still set in the shell
  new_repository
  add_desktop_key
  openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out "$FAKE/trial.pem" 2> /dev/null
  openssl pkey -in "$FAKE/trial.pem" -pubout -out "$FAKE/trial.pub.pem"
  export MASAUSTU_OZEL_ANAHTAR="$FAKE/trial.pem" MASAUSTU_ACIK_ANAHTAR="$FAKE/trial.pub.pem" MASAUSTU_KIMLIK=OtomasyonDeneme
  run "$REPO/deploy/publish.sh" owner@server.example
  expect_code 0
  expect_no_output "DENEME PAKETİ"
  expect_no_call "trial.pub.pem"
  expect_no_call "OtomasyonDeneme"
  mkdir "$FAKE/release"
  tar -xzf "$FAKE/uploaded.tar.gz" -C "$FAKE/release"
  openssl dgst -sha256 -verify "$PUBLIC_KEY" -signature "$FAKE/release/masaustu/releases.win.json.sig" \
    "$FAKE/release/masaustu/releases.win.json" > /dev/null || problem "not signed with the key of the repository"
  # Of itself the script still serves trials, and says whose package it made.
  run "$REPO/deploy/masaustu-paket.sh" 20270101-090305 "$FAKE/package"
  expect_code 0
  expect_output "DENEME PAKETİ, yayınlamayın: kimliği OtomasyonDeneme, anahtarı"
}

publish_connection_breaks() {
  new_repository
  touch "$FAKE/cut-send"
  run "$REPO/deploy/publish.sh" owner@server.example
  expect_code 1
  expect_output "HATA: Dosya sunucuya gönderilemedi"
  expect_no_call "ssh"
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
  echo 42 > "$FAKE/ssh-status"
  run "$REPO/deploy/publish.sh" owner@server.example
  expect_failure
  expect_output "ESKİ SÜRÜM ÇALIŞIYOR"
  echo 2 > "$FAKE/ssh-status" # what a failed command on the server may end with
  run "$REPO/deploy/publish.sh" --wait 1200 owner@server.example
  expect_failure
  expect_output "YAYIN BAŞARISIZ"
  grep -qE "^ssh .* 1200\$" "$FAKE/calls" || problem "the waiting time was not passed on"
}

finish_setup
finish_backup
check "setup: first run" first_setup
check "setup: second run changes nothing" second_setup
check "setup: licence refused" licence_refused
check "setup: licence is not taken from the settings file" licence_not_from_settings
check "setup: lost sa password is not replaced" lost_sa_password
check "setup: runtime older than 10.0.16" old_runtime
check "setup: database with another collation" other_collation
check "setup: SQL Server listening outside" sql_open_to_the_world
check "setup: company name that breaks the settings file" wrong_company_name
check "setup: SQL Server's setup cut off" sql_setup_cut_off
check "setup: SQL Server's setup, mark lost" sql_setup_mark_lost
check "setup: database options cut off" database_options_cut_off
check "setup: leaves a stopped application stopped" setup_keeps_application_held
check "ssh: no key, passwords stay on" ssh_without_key
check "ssh: key never used, passwords stay on" ssh_key_never_used
check "ssh: working key, passwords off" ssh_key_works
check "ssh: refused setting is taken back" ssh_setting_refused
check "ssh: no work address, open to all" ssh_no_address
check "ssh: work address, connected from it" ssh_address_from_there
check "ssh: work address, connected from elsewhere" ssh_address_from_elsewhere
check "ssh: second run keeps the restriction" ssh_rerun_keeps_restriction
check "ssh: half-done restriction is finished" ssh_half_done_restriction
check "ssh: an open rule the script cannot delete" ssh_rule_the_script_does_not_know
check "ssh: several addresses, connected from the second" ssh_several_addresses
check "ssh: one of the addresses is invalid" ssh_one_address_invalid
check "ssh: an address added to a restriction" ssh_address_added_later
check "ssh: cut off between the rules of two addresses" ssh_cut_off_between_rules
check "ssh: cut off between two ports" ssh_cut_off_between_ports
check "ssh: other ports than sshd's settings name" ssh_other_ports
check "ssh: no password for the console" ssh_no_console_password
check "backup: no remote" backup_without_remote
check "backup: no remote, monitor stays silent" backup_local_no_ping
check "backup: target that is on this server" backup_target_on_this_server
check "backup: mistyped settings" backup_settings_mistyped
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
check "restore: real, release older than the archive" restore_real_older_release
check "restore: real, fails" restore_real_fails
check "restore: real, closed terminal and kill" restore_real_signals
check "restore: disk full" restore_disk_full
check "release: first one" first_release
check "release: first one, no user made" first_release_without_user
check "release: stop, backup, start" release_order
check "release: backup fails" release_backup_fails
check "release: unhealthy, database unchanged" release_unhealthy_same_database
check "release: unhealthy, database migrated" release_unhealthy_migrated
check "release: two failures in a row" release_two_failures
check "release: the way back it names works" release_way_back_works
check "release: first one fails twice" release_first_fails_twice
check "release: archive cannot be unpacked" release_damaged_archive
check "release: wrong clock" release_wrong_clock
check "release: damaged upload" release_damaged_upload
check "release: keeps five" release_keeps_five
check "release: keeps the package of the desktop app" release_keeps_desktop_package
check "admin: settings and user" admin_command
check "every script asks for root" not_root
check "desktop: key is made once" desktop_key
check "desktop: package" desktop_package
check "desktop: package, folder named from elsewhere" desktop_package_relative_folder
check "desktop: package, address of the server" desktop_package_address
check "desktop: package, no key or a wrong one" desktop_package_wrong_key
check "publish: clean tree" publish_clean
check "publish: package of the desktop app" publish_desktop
check "publish: package of the desktop app fails" publish_desktop_fails
check "publish: a trial's key and id in the shell" publish_desktop_after_trial
check "publish: connection breaks while sending" publish_connection_breaks
check "publish: dirty tree" publish_dirty
check "publish: unpushed commit" publish_unpushed
check "publish: failure is reported" publish_reports_failure

report
STATUS=$?
for FAKE in "$FINISHED_SERVER" "$BACKED_UP_SERVER"; do
  if [[ "$FAKE" == */tmp.* ]]; then rm -rf "$FAKE"; fi
done
exit "$STATUS"
