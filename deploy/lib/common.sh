# shellcheck shell=bash
# Shared by the scripts that run on the server: paths, settings, SQL, health, release link.
# OTOMASYON_ROOT puts every path under another directory. Only deploy/tests/run.sh sets it.

ROOT_DIR="${OTOMASYON_ROOT:-}"

SERVICE=otomasyon.service
SERVICE_USER=otomasyon
DATABASE=Otomasyon
APP_LOGIN=otomasyon

ETC_DIR="$ROOT_DIR/etc/otomasyon"
APP_ENV="$ETC_DIR/otomasyon.env"
BACKUP_ENV="$ETC_DIR/backup.env"
SA_PASSWORD_FILE="$ETC_DIR/sa.password"
RCLONE_CONF="$ETC_DIR/rclone.conf"

APP_DIR="$ROOT_DIR/opt/otomasyon"
RELEASES_DIR="$APP_DIR/releases"
CURRENT_LINK="$APP_DIR/current"
STATE_DIR="$ROOT_DIR/var/lib/otomasyon"
KEYS_DIR="$STATE_DIR/keys"

BACKUP_DIR="$ROOT_DIR/var/backups/otomasyon"
STATUS_FILE="$BACKUP_DIR/status"
SQL_DATA_DIR="$ROOT_DIR/var/opt/mssql/data"
SQL_BACKUP_DIR="$ROOT_DIR/var/opt/mssql/backup"
LOCK_DIR="$ROOT_DIR/run"

SQLCMD="$ROOT_DIR/opt/mssql-tools18/bin/sqlcmd"
HEALTH_URL="http://127.0.0.1:5000/api/health"
HEALTH_TIMEOUT="${HEALTH_TIMEOUT:-300}" # migrations of a new version run before it answers
HEALTH_PAUSE="${HEALTH_PAUSE:-3}"

STAMP_PATTERN='^[0-9]{8}-[0-9]{6}$'
ARCHIVE_PATTERN='^otomasyon-[0-9]{8}-[0-9]{6}\.tar\.gz\.age$'

# A closed terminal must not stop a script half way, so a failed write is ignored.
say() { printf '%s\n' "$*" 2>/dev/null || true; }
warn() { printf 'UYARI: %s\n' "$*" >&2 2>/dev/null || true; }
die() {
  printf 'HATA: %s\n' "$*" >&2 2>/dev/null || true
  exit 1
}

require_root() {
  [[ "$(id -u)" == 0 ]] || die "Bu komut yönetici yetkisi ister: başına sudo yazarak çalıştırın."
}

new_stamp() { date +%Y%m%d-%H%M%S; }

# env_value FILE KEY: the value as systemd reads it. Backslashes are refused instead of being
# interpreted, because systemd would unescape them and this function would not.
# https://www.freedesktop.org/software/systemd/man/latest/systemd.exec.html#EnvironmentFile=
env_value() {
  local line value
  [[ -r "$1" ]] || return 1
  line="$(grep -E "^[[:space:]]*$2=" "$1" | tail -n 1)" || return 1
  value="${line#*=}"
  value="${value%$'\r'}"
  value="${value#"${value%%[![:space:]]*}"}"
  value="${value%"${value##*[![:space:]]}"}"
  case "$value" in
    \"*\")
      value="${value#\"}"
      value="${value%\"}"
      ;;
    \'*\')
      value="${value#\'}"
      value="${value%\'}"
      ;;
  esac
  if [[ "$value" == *\\* ]]; then
    warn "$1 dosyasında $2 değeri ters bölü (\\) içeriyor; bu desteklenmiyor."
    return 1
  fi
  printf '%s' "$value"
}

# Exports every setting of the application, for the admin command.
export_app_settings() {
  local key value
  while IFS= read -r key; do
    value="$(env_value "$APP_ENV" "$key")" || return 1
    export "$key=$value"
  done < <(grep -oE '^[[:space:]]*[A-Za-z_][A-Za-z0-9_]*=' "$APP_ENV" | tr -d ' \t=')
}

site_domain() {
  local hosts
  hosts="$(env_value "$APP_ENV" AllowedHosts)" || return 1
  printf '%s' "${hosts%%;*}"
}

# take_lock NAME SECONDS: one run at a time; the lock ends with the process.
take_lock() {
  mkdir -p "$LOCK_DIR"
  exec {LOCK_FD}>"$LOCK_DIR/otomasyon-$1.lock"
  flock -w "$2" "$LOCK_FD" || die "Aynı işin başka bir çalışması sürüyor; bitince yeniden deneyin."
}

# run_sql DATABASE: runs the T-SQL on standard input as sa; values are separated by '|'.
# The password goes through the environment (SQLCMDPASSWORD) and the text through a file only root can
# read, so neither is ever on a command line. -C: the server's certificate is its own, and the connection
# never leaves this machine. -r1: messages go to standard error, only values to standard output.
# https://learn.microsoft.com/en-us/sql/tools/sqlcmd/sqlcmd-utility
run_sql() {
  local database="$1" file password status=0
  password="$(cat "$SA_PASSWORD_FILE")" || return 1
  file="$(mktemp)" || return 1
  chmod 600 "$file"
  {
    printf 'SET NOCOUNT ON;\n'
    cat
  } > "$file"
  SQLCMDPASSWORD="$password" "$SQLCMD" -S "tcp:127.0.0.1,1433" -U sa -d "$database" \
    -C -b -r1 -x -l 30 -h -1 -W -s '|' -w 65535 -i "$file" || status=$?
  rm -f "$file"
  return "$status"
}

wait_for_sql() {
  local tries
  for ((tries = 0; tries < ${SQL_TRIES:-60}; tries++)); do
    run_sql master <<< 'SELECT 1;' > /dev/null 2>&1 && return 0
    sleep "${SQL_PAUSE:-2}"
  done
  return 1
}

# products|movements|users of a database; -1 where the table does not exist yet.
count_rows() {
  run_sql "$1" <<'SQL'
DECLARE @products bigint = -1, @movements bigint = -1, @users bigint = -1;
IF OBJECT_ID(N'catalog.Products') IS NOT NULL
  EXEC sys.sp_executesql N'SELECT @n = COUNT_BIG(*) FROM catalog.Products;', N'@n bigint OUTPUT', @n = @products OUTPUT;
IF OBJECT_ID(N'inventory.StockMovements') IS NOT NULL
  EXEC sys.sp_executesql N'SELECT @n = COUNT_BIG(*) FROM inventory.StockMovements;', N'@n bigint OUTPUT', @n = @movements OUTPUT;
IF OBJECT_ID(N'[identity].AspNetUsers') IS NOT NULL
  EXEC sys.sp_executesql N'SELECT @n = COUNT_BIG(*) FROM [identity].AspNetUsers;', N'@n bigint OUTPUT', @n = @users OUTPUT;
SELECT @products, @movements, @users;
SQL
}

database_size_mb() {
  local size
  size="$(run_sql "$DATABASE" <<< 'SELECT SUM(CONVERT(bigint, size)) / 128 FROM sys.database_files;')" || return 1
  size="${size//[^0-9]/}"
  [[ -n "$size" ]] || return 1
  printf '%s' "$size"
}

free_mb() { df -Pm "$1" | awk 'NR == 2 { print $4 }'; }

# The application's answer, asked the way Caddy asks: with the site's name and as https.
is_healthy() {
  local domain answer
  domain="$(site_domain)" || return 1
  answer="$(curl -fsS --max-time 10 -H "Host: $domain" -H 'X-Forwarded-Proto: https' "$HEALTH_URL" 2>/dev/null)" || return 1
  [[ "$answer" == *'"ok"'* ]]
}

# Waits for health. Gives up early when systemd has already restarted the application three times.
wait_healthy() {
  local waited=0 restarts
  while ((waited < HEALTH_TIMEOUT)); do
    is_healthy && return 0
    restarts="$(systemctl show -p NRestarts --value "$SERVICE" 2>/dev/null)" || restarts=0
    [[ "$restarts" =~ ^[0-9]+$ ]] || restarts=0
    ((restarts >= 3)) && return 1
    sleep "$HEALTH_PAUSE"
    waited=$((waited + (HEALTH_PAUSE > 0 ? HEALTH_PAUSE : 1)))
  done
  return 1
}

current_release() {
  [[ -L "$CURRENT_LINK" ]] || return 1
  basename "$(readlink "$CURRENT_LINK")"
}

# Replaces the link in one step: there is no moment without a current release.
switch_release() {
  [[ -f "$RELEASES_DIR/$1/Otomasyon.Api.dll" ]] || {
    warn "Sürüm bulunamadı: $1"
    return 1
  }
  rm -f "$CURRENT_LINK.new"
  ln -s "$RELEASES_DIR/$1" "$CURRENT_LINK.new" && mv -T "$CURRENT_LINK.new" "$CURRENT_LINK"
}

# expired_archives DAYS KEEP: from archive names on standard input, those older than DAYS days; the newest
# KEEP are never among them. The age is read from the name: FTP servers do not keep file times reliably.
expired_archives() {
  local limit name
  limit="$(date -d "-$1 days" +%Y%m%d)" || return 1
  { grep -E "$ARCHIVE_PATTERN" || true; } | sort -r | tail -n "+$(($2 + 1))" | while IFS= read -r name; do
    if [[ "${name:10:8}" < "$limit" ]]; then printf '%s\n' "$name"; fi
  done
}
