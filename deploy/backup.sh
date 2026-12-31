#!/usr/bin/env bash
# Backs up the database, the Data Protection keys and the settings into one archive, encrypted to a public
# key whose private half is not on this server, and sends it off the server. Installed as otomasyon-backup;
# otomasyon-backup.timer runs it every night at 02:00, before the scheduled jobs (ADR 0027).
#
#   sudo otomasyon-backup                 back up, send away, delete old copies
#   sudo otomasyon-backup --status        how the last nightly backup went
#   sudo otomasyon-backup --local-only [--stamp yyyyMMdd-HHmmss]
#                                         a copy on this server only (publish and restore use it)
set -Eeuo pipefail
umask 077

HERE="$(cd "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")" && pwd)"
# shellcheck source=lib/common.sh
. "$HERE/lib/common.sh"

LOCAL_ONLY=0
SHOW_STATUS=0
STAMP=""
KEEP_AT_LEAST=3

while (($#)); do
  case "$1" in
    --local-only) LOCAL_ONLY=1 ;;
    --status) SHOW_STATUS=1 ;;
    --stamp)
      STAMP="${2:-}"
      [[ -n "$STAMP" ]] || die "--stamp bir değer ister."
      shift
      ;;
    *) die "Bilinmeyen seçenek: $1" ;;
  esac
  shift
done

require_root

status_value() { env_value "$STATUS_FILE" "$1" 2>/dev/null || true; }

show_status() {
  local result last_success age
  [[ -r "$STATUS_FILE" ]] || {
    say "Henüz gece yedeği alınmadı."
    return 1
  }
  result="$(status_value RESULT)"
  last_success="$(status_value LAST_SUCCESS)"
  case "$result" in
    ok) say "Son yedek başarılı ve sunucu dışına gönderildi." ;;
    local) say "Son yedek alındı ama YALNIZ BU SUNUCUDA duruyor: sunucu dışı hedef ayarlı değil." ;;
    *) say "SON YEDEK BAŞARISIZ. Adım: $(status_value STEP)" ;;
  esac
  say "Son çalışma  : $(status_value TIME)"
  say "Son başarılı : ${last_success:-yok}"
  say "Son arşiv    : $(status_value ARCHIVE)"
  say "Ayrıntı      : sudo journalctl -u otomasyon-backup.service -n 50"
  [[ "$result" == ok || "$result" == local ]] || return 1
  age=$(($(date +%s) - $(date -d "$last_success" +%s)))
  if ((age > 26 * 3600)); then
    say "DİKKAT: son başarılı yedek bir günden eski. Zamanlayıcı: systemctl status otomasyon-backup.timer"
    return 1
  fi
}

if ((SHOW_STATUS)); then
  show_status || exit 1
  exit 0
fi

[[ -n "$STAMP" ]] || STAMP="$(new_stamp)"
[[ "$STAMP" =~ $STAMP_PATTERN ]] || die "Geçersiz zaman damgası: $STAMP"

ARCHIVE="otomasyon-$STAMP.tar.gz.age"
SQL_FILE="$SQL_BACKUP_DIR/otomasyon-$STAMP.bak"
WORK_DIR=""
STEP="başlangıç"
ARCHIVED=0
FINISHED=0

write_status() { # result
  local last_success
  ((LOCAL_ONLY)) && return 0
  if [[ "$1" == failed ]]; then
    last_success="$(status_value LAST_SUCCESS)"
  else
    last_success="$(date '+%Y-%m-%d %H:%M:%S')"
  fi
  mkdir -p "$BACKUP_DIR"
  {
    printf 'RESULT="%s"\n' "$1"
    printf 'TIME="%s"\n' "$(date '+%Y-%m-%d %H:%M:%S')"
    printf 'STEP="%s"\n' "$STEP"
    printf 'LAST_SUCCESS="%s"\n' "$last_success"
    printf 'ARCHIVE="%s"\n' "$ARCHIVE"
  } > "$STATUS_FILE.new"
  mv -f "$STATUS_FILE.new" "$STATUS_FILE"
}

# Dead man's switch: the address is called only after a copy went off the server, so silence is the alarm.
# Whoever knows the address can fake that call, so it goes to curl on standard input (-K -), not on its
# command line.
call_monitor() {
  local address
  address="$(env_value "$BACKUP_ENV" BACKUP_PING_URL)" || return 0
  [[ -n "$address" ]] || return 0
  printf 'url = "%s"\n' "$address" | curl -fsS --max-time 30 --retry 3 -o /dev/null -K - \
    || warn "İzleme adresi çağrılamadı; yedek yine de alındı."
}

on_exit() {
  local status=$?
  rm -f "$SQL_FILE" "$BACKUP_DIR/$ARCHIVE.partial"
  if [[ -n "$WORK_DIR" ]]; then rm -rf "$WORK_DIR"; fi
  if ((!FINISHED)); then
    write_status failed || true
    if ((ARCHIVED)); then
      printf 'HATA: YEDEK TAMAMLANAMADI. Adım: %s. Arşiv bu sunucuda duruyor: %s\n' "$STEP" "$ARCHIVE" >&2 2>/dev/null || true
    else
      printf 'HATA: YEDEK ALINAMADI. Adım: %s. Eski yedekler silinmedi.\n' "$STEP" >&2 2>/dev/null || true
    fi
    ((status != 0)) || status=1
  fi
  exit "$status"
}

take_lock backup 900
trap on_exit EXIT
trap 'exit 130' INT TERM HUP

# A run that was killed leaves the whole database here, unencrypted.
rm -rf "$BACKUP_DIR"/.work-* "$BACKUP_DIR"/*.partial
find "$SQL_BACKUP_DIR" -maxdepth 1 -type f -regextype posix-extended -regex '.*/otomasyon-[0-9]{8}-[0-9]{6}\.bak' -delete

STEP="ayarların okunması"
RECIPIENT="$(env_value "$BACKUP_ENV" BACKUP_AGE_RECIPIENT)" || RECIPIENT=""
[[ -n "$RECIPIENT" ]] || die "$BACKUP_ENV içinde BACKUP_AGE_RECIPIENT (şifreleme açık anahtarı) yok."
[[ -r "$APP_ENV" ]] || die "Ayar dosyası okunamadı: $APP_ENV"

STEP="disk alanı denetimi"
mkdir -p "$BACKUP_DIR"
SIZE_MB="$(database_size_mb)" || die "Veritabanına ulaşılamadı."
need_space "$BACKUP_DIR" $((SIZE_MB * 2 + 1024))

WORK_DIR="$(mktemp -d "$BACKUP_DIR/.work-XXXXXX")"
mkdir "$WORK_DIR/keys"

STEP="kayıt sayıları"
COUNTS="$(count_rows "$DATABASE")"
COUNTS="${COUNTS//[[:space:]]/}"
[[ "$COUNTS" =~ ^-?[0-9]+\|-?[0-9]+\|-?[0-9]+$ ]] || die "Kayıt sayıları okunamadı."

# Express edition has no backup compression and no encrypted backup; gzip and age do both below.
# https://learn.microsoft.com/en-us/sql/sql-server/editions-and-components-of-sql-server-2025
STEP="veritabanı yedeği"
say "Veritabanı yedekleniyor ($SIZE_MB MB)..."
run_sql master <<SQL
BACKUP DATABASE [$DATABASE] TO DISK = N'$SQL_FILE' WITH CHECKSUM, FORMAT, INIT, NAME = N'$ARCHIVE';
SQL

STEP="yedeğin doğrulanması"
run_sql master <<SQL
RESTORE VERIFYONLY FROM DISK = N'$SQL_FILE' WITH CHECKSUM;
SQL
[[ -s "$SQL_FILE" ]] || die "SQL Server yedek dosyası boş ya da yok: $SQL_FILE"

STEP="anahtarlar ve ayarlar"
mv "$SQL_FILE" "$WORK_DIR/database.bak"
cp "$APP_ENV" "$WORK_DIR/otomasyon.env"
cp "$BACKUP_ENV" "$WORK_DIR/backup.env"
KEY_COUNT=0
for key in "$KEYS_DIR"/*.xml; do
  [[ -f "$key" ]] || continue
  cp "$key" "$WORK_DIR/keys/"
  KEY_COUNT=$((KEY_COUNT + 1))
done
if ((KEY_COUNT == 0)) && [[ -L "$CURRENT_LINK" ]]; then
  warn "Yayın var ama $KEYS_DIR boş: arşivde oturum anahtarı yok."
fi
{
  printf 'DATABASE="%s"\n' "$DATABASE"
  printf 'STAMP="%s"\n' "$STAMP"
  printf 'RELEASE="%s"\n' "$(current_release || true)"
  printf 'COUNTS="%s"\n' "$COUNTS"
} > "$WORK_DIR/manifest"

STEP="sıkıştırma ve şifreleme"
tar -cz -C "$WORK_DIR" manifest otomasyon.env backup.env keys database.bak \
  | age -r "$RECIPIENT" -o "$BACKUP_DIR/$ARCHIVE.partial"
[[ -s "$BACKUP_DIR/$ARCHIVE.partial" ]] || die "Şifreli arşiv boş."
sync "$BACKUP_DIR/$ARCHIVE.partial"
mv "$BACKUP_DIR/$ARCHIVE.partial" "$BACKUP_DIR/$ARCHIVE"
ARCHIVED=1
ARCHIVE_SIZE="$(stat -c %s "$BACKUP_DIR/$ARCHIVE")"
say "Arşiv hazır: $BACKUP_DIR/$ARCHIVE ($((ARCHIVE_SIZE / 1024 / 1024)) MB)"

if ((LOCAL_ONLY)); then
  FINISHED=1
  exit 0
fi

# Read only now: a mistake here must be reported, but it must not cost the copy on this server.
STEP="hedef ayarlarının okunması"
check_settings_file "$BACKUP_ENV"
REMOTE="$(required_setting "$BACKUP_ENV" BACKUP_REMOTE)"
LOCAL_DAYS="$(required_setting "$BACKUP_ENV" BACKUP_LOCAL_DAYS)"
REMOTE_DAYS="$(required_setting "$BACKUP_ENV" BACKUP_REMOTE_DAYS)"
REMOTE="${REMOTE%/}"
[[ "$LOCAL_DAYS" =~ ^[1-9][0-9]*$ && "$REMOTE_DAYS" =~ ^[1-9][0-9]*$ ]] \
  || die "Saklama günleri pozitif tam sayı olmalı ($BACKUP_ENV)."

RESULT=local
if [[ -n "$REMOTE" ]]; then
  export RCLONE_CONFIG="$RCLONE_CONF"
  STEP="hedefin denetimi"
  check_remote "$REMOTE"
  # The copy is good when the target lists it with the same size: FTP has no checksums.
  # https://rclone.org/ftp/  https://rclone.org/commands/rclone_lsf/
  STEP="sunucu dışına gönderme"
  rclone copyto "$BACKUP_DIR/$ARCHIVE" "$(remote_file "$REMOTE" "$ARCHIVE")"
  STEP="gönderilen kopyanın denetimi"
  REMOTE_LIST="$(rclone lsf --files-only --format sp --separator '|' "$REMOTE")"
  grep -Fxq "$ARCHIVE_SIZE|$ARCHIVE" <<< "$REMOTE_LIST" \
    || die "Arşiv hedefte aynı boyutta görünmüyor: $(remote_file "$REMOTE" "$ARCHIVE")"
  say "Sunucu dışına gönderildi: $(remote_file "$REMOTE" "$ARCHIVE")"
  RESULT=ok

  STEP="hedefteki eski kopyaların silinmesi"
  EXPIRED="$(cut -d '|' -f 2- <<< "$REMOTE_LIST" | expired_archives "$REMOTE_DAYS" "$KEEP_AT_LEAST")"
  while IFS= read -r name; do
    [[ -n "$name" ]] || continue
    rclone deletefile "$(remote_file "$REMOTE" "$name")"
    say "Hedefte silindi ($REMOTE_DAYS günden eski): $name"
  done <<< "$EXPIRED"
fi

STEP="sunucudaki eski kopyaların silinmesi"
load_release_state
EXPIRED="$(find "$BACKUP_DIR" -maxdepth 1 -type f -printf '%f\n' | expired_archives "$LOCAL_DAYS" "$KEEP_AT_LEAST")"
while IFS= read -r name; do
  # The way back from a release that failed stays until a release answers again.
  if [[ -z "$name" || "$name" == "otomasyon-$BACK_STAMP.tar.gz.age" ]]; then continue; fi
  rm -f "${BACKUP_DIR:?}/$name"
  say "Sunucuda silindi ($LOCAL_DAYS günden eski): $name"
done <<< "$EXPIRED"

STEP="tamamlandı"
write_status "$RESULT"
FINISHED=1
if [[ "$RESULT" == local ]]; then
  warn "=================================================================="
  warn "YEDEK YALNIZ BU SUNUCUDA. Sunucu bozulursa yedek de gider."
  warn "Hedefi ayarlayın: sudo rclone config --config $RCLONE_CONF"
  warn "sonra $BACKUP_ENV içine BACKUP_REMOTE=\"ad:klasor\" yazın."
  warn "=================================================================="
else
  # Not for a local copy: the call says that a copy is off the server.
  call_monitor
fi
say "Yedek tamamlandı."
