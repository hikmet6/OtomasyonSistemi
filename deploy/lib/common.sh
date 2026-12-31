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
RELEASE_STATE="$APP_DIR/release.state"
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
# name:folder of rclone. https://rclone.org/docs/ (valid remote names)
REMOTE_PATTERN='^[A-Za-z0-9_.+@][A-Za-z0-9_.+@ -]*:'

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

# check_settings_file FILE: refuses a line that is no KEY=value, such as 'KEY = value'. Skipping it would
# look like a key that was left empty on purpose.
check_settings_file() {
  local line
  [[ -r "$1" ]] || die "Ayar dosyası okunamadı: $1"
  line="$(grep -nvE '^[[:space:]]*([#;]|$)|^[A-Za-z_][A-Za-z0-9_]*=' "$1" | head -n 1 | cut -d : -f 1 || true)"
  [[ -z "$line" ]] || die "$1 dosyasının $line. satırı okunamıyor. Doğru biçim AD=\"değer\"; eşittir işaretinin çevresinde boşluk olmaz."
}

# required_setting FILE KEY: the value, which may be empty; a key that is missing or unreadable ends the script.
required_setting() {
  grep -qE "^$2=" "$1" || die "$1 içinde $2 satırı yok. Kullanılmayacaksa boş yazın: $2=\"\""
  env_value "$1" "$2" || die "$1 içindeki $2 değeri okunamadı."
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

# check_remote VALUE: ends the script unless the value names a place outside this server. rclone takes a value
# without a remote's name for a folder of this server: https://rclone.org/docs/ (syntax of remote paths).
# Remotes that only wrap another one are refused too, because what is behind them may be this server.
check_remote() {
  local name type
  [[ "$1" =~ $REMOTE_PATTERN ]] \
    || die "BACKUP_REMOTE sunucu dışını göstermiyor: \"$1\". Doğru biçim ad:klasor; ad, rclone'da tanımlı hedefin adıdır."
  name="${1%%:*}"
  grep -Fxq "$name:" <<< "$(rclone listremotes)" \
    || die "rclone'da \"$name\" adlı bir hedef yok. Tanımlayın: sudo rclone config --config $RCLONE_CONF"
  type="$(rclone config show "$name" | sed -nE 's/^type = ([a-z0-9]+)[[:space:]]*$/\1/p')"
  case "$type" in
    "") die "rclone'daki \"$name\" hedefinin türü okunamadı: sudo rclone config --config $RCLONE_CONF" ;;
    local | alias | crypt | union | combine | chunker | compress | hasher | cache)
      die "rclone'daki \"$name\" hedefinin türü \"$type\": bu sunucunun kendi diskini gösterebilir. Arşiv zaten şifreli; dışarıdaki yerin kendisini tanımlayın (FTP, SFTP ya da bulut)."
      ;;
  esac
}

remote_file() { # remote name
  if [[ "$1" == *: ]]; then printf '%s%s' "$1" "$2"; else printf '%s/%s' "$1" "$2"; fi
}

# From here Ctrl-C and a closed terminal do not stop the work. sqlcmd catches Ctrl-C by itself, so run_sql puts
# it in a session of its own, where the terminal's signals do not arrive.
# https://manpages.debian.org/bookworm/util-linux/setsid.1.en.html
protect_work() {
  trap '' INT QUIT HUP PIPE
  export OTOMASYON_PROTECTED=1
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
  local database="$1" file password status=0 runner=()
  if [[ -n "${OTOMASYON_PROTECTED:-}" ]]; then runner=(setsid --wait); fi
  password="$(cat "$SA_PASSWORD_FILE")" || return 1
  file="$(mktemp)" || return 1
  chmod 600 "$file"
  {
    printf 'SET NOCOUNT ON;\n'
    cat
  } > "$file"
  SQLCMDPASSWORD="$password" "${runner[@]}" "$SQLCMD" -S "tcp:127.0.0.1,1433" -U sa -d "$database" \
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

need_space() { # folder megabytes
  local free
  free="$(free_mb "$1")"
  ((free > $2)) || die "Disk alanı yetmiyor: boş $free MB, gereken $2 MB."
}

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

# What release.sh and restore.sh have to know from earlier runs:
#   GOOD_RELEASE               the last release that answered
#   BACK_RELEASE, BACK_STAMP   the way back while no newer release has answered: that release, and the stamp of
#                              the backup taken before the first failed one touched the database
#   HELD                       1 while the application is stopped on purpose; a reboot does not start it then
load_release_state() {
  GOOD_RELEASE="$(env_value "$RELEASE_STATE" GOOD_RELEASE)" || GOOD_RELEASE=""
  BACK_RELEASE="$(env_value "$RELEASE_STATE" BACK_RELEASE)" || BACK_RELEASE=""
  BACK_STAMP="$(env_value "$RELEASE_STATE" BACK_STAMP)" || BACK_STAMP=""
  HELD="$(env_value "$RELEASE_STATE" HELD)" || HELD=""
}

save_release_state() {
  printf 'GOOD_RELEASE="%s"\nBACK_RELEASE="%s"\nBACK_STAMP="%s"\nHELD="%s"\n' \
    "$GOOD_RELEASE" "$BACK_RELEASE" "$BACK_STAMP" "$HELD" > "$RELEASE_STATE.new"
  mv -f "$RELEASE_STATE.new" "$RELEASE_STATE"
}

hold_application() {
  HELD=1
  save_release_state
  systemctl disable --quiet "$SERVICE" || true
}

allow_application() {
  HELD=""
  save_release_state
  systemctl enable --quiet "$SERVICE"
}

mark_good() { # release
  GOOD_RELEASE="$1"
  BACK_RELEASE=""
  BACK_STAMP=""
  allow_application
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
