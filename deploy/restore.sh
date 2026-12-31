#!/usr/bin/env bash
# Restores an archive of backup.sh. Installed as otomasyon-restore.
#
#   sudo otomasyon-restore <archive|latest>            trial: another database name, checked, dropped again;
#                                                      the live database and the service are not touched
#   sudo otomasyon-restore --from-remote <name|latest> the same, with the copy that is off the server
#   sudo otomasyon-restore --real <archive|latest>     the real restore: asks for confirmation, stops the
#                                                      service, backs up what is there, then restores
#
# Options of --real:
#   --release <yyyyMMdd-HHmmss>   also goes back to that release before the service starts
#   --skip-safety-backup          only when the damaged database cannot be backed up any more
# Option of both: --identity <file> reads the private key from a file; without it the key is asked for,
# is not shown and is written nowhere.
set -Eeuo pipefail
umask 077

HERE="$(cd "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")" && pwd)"
# shellcheck source=lib/common.sh
. "$HERE/lib/common.sh"

REAL=0
FROM_REMOTE=0
SAFETY_BACKUP=1
RELEASE=""
IDENTITY_FILE=""
SOURCE=""

while (($#)); do
  case "$1" in
    --real) REAL=1 ;;
    --from-remote) FROM_REMOTE=1 ;;
    --skip-safety-backup) SAFETY_BACKUP=0 ;;
    --release | --identity)
      [[ -n "${2:-}" ]] || die "$1 bir değer ister."
      if [[ "$1" == --release ]]; then RELEASE="$2"; else IDENTITY_FILE="$2"; fi
      shift
      ;;
    -*) die "Bilinmeyen seçenek: $1" ;;
    *)
      [[ -z "$SOURCE" ]] || die "Tek bir arşiv verin."
      SOURCE="$1"
      ;;
  esac
  shift
done

require_root
[[ -n "$SOURCE" ]] || die "Kullanım: otomasyon-restore [--from-remote] <arşiv adı | latest>   (gerçek geri yükleme: --real)"
if ((!REAL)) && { [[ -n "$RELEASE" ]] || ((!SAFETY_BACKUP)); }; then
  die "--release ve --skip-safety-backup yalnız --real ile kullanılır."
fi
if [[ -n "$RELEASE" ]]; then
  [[ "$RELEASE" =~ $STAMP_PATTERN ]] || die "Geçersiz sürüm: $RELEASE"
  [[ -f "$RELEASES_DIR/$RELEASE/Otomasyon.Api.dll" ]] || die "Sürüm bulunamadı: $RELEASE"
fi

STAMP="$(new_stamp)"
TRIAL_DATABASE="${DATABASE}_Deneme_${STAMP/-/_}"
SQL_FILE="$SQL_BACKUP_DIR/restore-$STAMP.bak"
WORK_DIR=""
TRIAL_EXISTS=0
PHASE=trial # trial (nothing touched), stopped, restoring, restored, starting, done
REPEAT=""   # the command that does this restore again
BACK=""     # the command that brings back what was there before

drop_trial_database() {
  ((TRIAL_EXISTS)) || return 0
  run_sql master <<SQL || return 1
IF DB_ID(N'$TRIAL_DATABASE') IS NOT NULL DROP DATABASE [$TRIAL_DATABASE];
SQL
  TRIAL_EXISTS=0
}

on_exit() {
  local status=$?
  drop_trial_database || warn "Deneme veritabanı silinemedi, elle silin: $TRIAL_DATABASE"
  rm -f "$SQL_FILE"
  if [[ -n "$WORK_DIR" ]]; then rm -rf "$WORK_DIR"; fi
  report_phase
  exit "$status"
}

# Whatever ended the real restore, the last lines say what is stopped now and which one command goes on.
report_phase() {
  case "$PHASE" in
    stopped)
      if [[ -n "$HELD" || -z "$BEFORE" ]]; then
        warn "Veritabanı değişmedi. Uygulama önceden de çalışmıyordu, öyle kaldı."
      elif systemctl start "$SERVICE"; then
        warn "Veritabanı değişmedi; uygulama yeniden başlatıldı."
      else
        warn "Veritabanı değişmedi ama uygulama DURDURULMUŞ durumda. Başlatmak için: sudo systemctl start otomasyon"
      fi
      ;;
    restoring)
      warn "Uygulama DURDURULMUŞ bırakıldı (sunucu yeniden başlasa da açılmaz); veritabanı kullanılamaz durumda olabilir."
      if [[ -n "$BACK" ]]; then warn "Önceki duruma dönmek için: $BACK"; else warn "Yinelemek için: $REPEAT"; fi
      ;;
    restored)
      warn "Veritabanı geri yüklendi ama iş tamamlanmadı; uygulama DURDURULMUŞ bırakıldı (sunucu yeniden başlasa da açılmaz)."
      warn "Tamamlamak için: $REPEAT"
      ;;
    starting)
      warn "Veritabanı geri yüklendi ve uygulama başlatıldı, ama yanıt vermiyor. Neden: sudo journalctl -u otomasyon -n 100"
      if [[ -n "$BACK" ]]; then warn "Önceki duruma dönmek için: $BACK"; fi
      ;;
  esac
}

take_lock operation 5
trap on_exit EXIT
trap 'exit 130' INT TERM

mkdir -p "$BACKUP_DIR"
# A run that was killed leaves the whole database here, unencrypted.
rm -rf "$BACKUP_DIR"/.restore-*
find "$SQL_BACKUP_DIR" -maxdepth 1 -type f -regextype posix-extended -regex '.*/restore-[0-9]{8}-[0-9]{6}\.bak' -delete
WORK_DIR="$(mktemp -d "$BACKUP_DIR/.restore-XXXXXX")"

newest() { { grep -E "$ARCHIVE_PATTERN" || true; } | sort | tail -n 1; }

find_archive() {
  local remote name
  if ((FROM_REMOTE)); then
    check_settings_file "$BACKUP_ENV"
    remote="$(required_setting "$BACKUP_ENV" BACKUP_REMOTE)"
    remote="${remote%/}"
    [[ -n "$remote" ]] || die "Sunucu dışı hedef ayarlı değil ($BACKUP_ENV, BACKUP_REMOTE)."
    export RCLONE_CONFIG="$RCLONE_CONF"
    check_remote "$remote"
    name="$SOURCE"
    if [[ "$name" == latest ]]; then name="$(rclone lsf --files-only "$remote" | newest)"; fi
    [[ "$name" =~ $ARCHIVE_PATTERN ]] || die "Hedefte yedek bulunamadı ya da ad geçersiz: ${name:-yok}"
    say "Sunucu dışındaki kopya indiriliyor: $name"
    rclone copyto "$(remote_file "$remote" "$name")" "$WORK_DIR/$name"
    ARCHIVE_PATH="$WORK_DIR/$name"
    ARCHIVE_ARGUMENT="--from-remote $name"
    return
  fi
  if [[ "$SOURCE" == latest ]]; then
    name="$(find "$BACKUP_DIR" -maxdepth 1 -type f -printf '%f\n' | newest)"
    [[ -n "$name" ]] || die "$BACKUP_DIR içinde yedek yok."
    ARCHIVE_PATH="$BACKUP_DIR/$name"
    ARCHIVE_ARGUMENT="$name"
  elif [[ "$SOURCE" == */* ]]; then
    ARCHIVE_PATH="$SOURCE"
    ARCHIVE_ARGUMENT="$(printf %q "$(realpath "$SOURCE")")"
  else
    ARCHIVE_PATH="$BACKUP_DIR/$SOURCE"
    ARCHIVE_ARGUMENT="$(printf %q "$SOURCE")"
  fi
  [[ -r "$ARCHIVE_PATH" ]] || die "Arşiv bulunamadı: $ARCHIVE_PATH"
}

# '-i -' reads the private key from standard input: it is not on a command line and not on the disk.
# https://github.com/FiloSottile/age/blob/v1.1.1/doc/age.1.ronn
open_archive() {
  local identity size
  size="$(stat -c %s "$ARCHIVE_PATH")"
  # Database pages shrink to a fifth or so; ten times leaves room.
  need_space "$BACKUP_DIR" $((size * 10 / 1024 / 1024 + 1024))
  if [[ -n "$IDENTITY_FILE" ]]; then
    identity="$(cat "$IDENTITY_FILE")" || die "Özel anahtar dosyası okunamadı."
  else
    say "Yedeğin özel anahtarını yapıştırın (AGE-SECRET-KEY-1... ile başlar, ekranda görünmez) ve Enter'a basın:"
    IFS= read -rs identity || die "Özel anahtar okunamadı."
  fi
  mkdir "$WORK_DIR/content"
  printf '%s\n' "$identity" | age -d -i - "$ARCHIVE_PATH" | tar -xz --no-same-owner -C "$WORK_DIR/content" \
    || die "Arşiv açılamadı: anahtar yanlış ya da dosya bozuk."
  [[ -s "$WORK_DIR/content/database.bak" && -s "$WORK_DIR/content/manifest" ]] || die "Arşivin içeriği eksik."
  mv "$WORK_DIR/content/database.bak" "$SQL_FILE"
  chown mssql:mssql "$SQL_FILE"
}

# restore_database NAME [REPLACE]: the files get the name of the target database.
restore_database() {
  local target="$1" replace="${2:-}" list logical type size moves="" data=0 bytes=0 file _
  list="$(run_sql master <<< "RESTORE FILELISTONLY FROM DISK = N'$SQL_FILE';")" || return 1
  # https://learn.microsoft.com/en-us/sql/t-sql/statements/restore-statements-filelistonly-transact-sql
  while IFS='|' read -r logical _ type _ size _; do
    if [[ "$size" =~ ^[0-9]+$ ]]; then bytes=$((bytes + size)); fi
    case "$type" in
      D)
        file="$target.mdf"
        if ((data > 0)); then file="${target}_$data.ndf"; fi
        data=$((data + 1))
        ;;
      L) file="${target}_log.ldf" ;;
      *) continue ;;
    esac
    moves+=", MOVE N'${logical//\'/\'\'}' TO N'$SQL_DATA_DIR/$file'"
  done <<< "$list"
  ((data > 0)) || {
    warn "Yedeğin dosya listesi okunamadı."
    return 1
  }
  if [[ "$replace" == REPLACE ]]; then
    # Offline, not single-user: another connection, such as SSMS over the tunnel, could take the one place.
    # https://learn.microsoft.com/en-us/sql/t-sql/statements/alter-database-transact-sql-set-options
    run_sql master <<SQL
IF CONVERT(nvarchar(20), DATABASEPROPERTYEX(N'$target', 'Status')) = N'ONLINE'
  ALTER DATABASE [$target] SET OFFLINE WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE [$target] FROM DISK = N'$SQL_FILE' WITH CHECKSUM, REPLACE$moves;
ALTER DATABASE [$target] SET MULTI_USER WITH ROLLBACK IMMEDIATE;
SQL
  else
    # The trial needs room for a second database beside the live one, which must not run out of disk.
    need_space "$SQL_DATA_DIR" $((bytes / 1024 / 1024 + 1024))
    run_sql master <<SQL
RESTORE DATABASE [$target] FROM DISK = N'$SQL_FILE' WITH CHECKSUM$moves;
SQL
  fi
}

# Fails when a table is missing, or when there are fewer movements than the backup was taken with: movements
# are only ever added (the ledger), so the restored number can only be the same or a little higher.
compare_counts() {
  local expected actual names=("Ürün" "Stok hareketi" "Kullanıcı") was now index bad=0
  expected="$(env_value "$WORK_DIR/content/manifest" COUNTS)" || return 1
  actual="$(count_rows "$1")" || return 1
  actual="${actual//[[:space:]]/}"
  IFS='|' read -ra was <<< "$expected"
  IFS='|' read -ra now <<< "$actual"
  for index in 0 1 2; do
    say "$(printf '  %-14s yedek alınırken %s, geri yüklenende %s' "${names[index]}" "${was[index]}" "${now[index]}")"
    if ((now[index] < 0 && was[index] >= 0)); then bad=1; fi
    if ((now[index] == 0 && was[index] > 0)); then bad=1; fi
    if ((index == 1 && now[index] < was[index])); then bad=1; fi
  done
  return "$bad"
}

run_trial() {
  local errors
  say "Deneme veritabanına geri yükleniyor: $TRIAL_DATABASE"
  TRIAL_EXISTS=1
  restore_database "$TRIAL_DATABASE" || die "Geri yükleme denemesi başarısız."
  say "Bütünlük denetimi (DBCC CHECKDB)..."
  errors="$(run_sql master <<< "DBCC CHECKDB (N'$TRIAL_DATABASE') WITH NO_INFOMSGS, ALL_ERRORMSGS;" 2>&1)" \
    || die "Veritabanı bütünlük denetiminden geçmedi: $errors"
  [[ -z "${errors//[[:space:]]/}" ]] || die "Bütünlük denetimi hata bildirdi: $errors"
  say "Kayıt sayıları:"
  compare_counts "$TRIAL_DATABASE" || die "Kayıt sayıları tutmuyor; bu yedeğe güvenmeyin."
  drop_trial_database || die "Deneme veritabanı silinemedi, elle silin: $TRIAL_DATABASE"
}

real_command() { # release archive [other options]
  printf 'sudo otomasyon-restore --real %s%s%s' "${3:+$3 }" "${1:+--release $1 }" "$2"
}

# An older application must not start on a newer database: it would write to it by rules that no longer hold
# (ADR 0017). The names of the releases are times, so they compare as text.
check_release() {
  local starts skip=""
  starts="${RELEASE:-$(current_release || true)}"
  if [[ -z "$starts" || ! "$ARCHIVE_RELEASE" =~ $STAMP_PATTERN || ! "$ARCHIVE_RELEASE" > "$starts" ]]; then return 0; fi
  if ((!SAFETY_BACKUP)); then skip=--skip-safety-backup; fi
  warn "Bu yedek $ARCHIVE_RELEASE sürümünün veritabanıdır; başlatılacak sürüm daha eski: $starts."
  if [[ -f "$RELEASES_DIR/$ARCHIVE_RELEASE/Otomasyon.Api.dll" ]]; then
    die "Hiçbir şey değişmedi. Doğru sürümle: $(real_command "$ARCHIVE_RELEASE" "$ARCHIVE_ARGUMENT" "$skip")"
  fi
  die "Hiçbir şey değişmedi. $ARCHIVE_RELEASE sunucudan silinmiş: önce güncel sürümü yayınlayın (deploy/publish.sh), sonra: $(real_command "" "$ARCHIVE_ARGUMENT" "$skip")"
}

find_archive
say "Arşiv: $(basename "$ARCHIVE_PATH")"
open_archive
ARCHIVE_RELEASE="$(env_value "$WORK_DIR/content/manifest" RELEASE)" || ARCHIVE_RELEASE=""
say "Yedek zamanı: $(env_value "$WORK_DIR/content/manifest" STAMP || true), o günkü sürüm: ${ARCHIVE_RELEASE:-yok}"
if ((REAL)); then check_release; fi

SECONDS=0
run_trial
TRIAL_MINUTES=$((SECONDS / 60 + 1))
say "DENEME BAŞARILI: arşiv açıldı, geri yüklendi, denetimden geçti ve deneme veritabanı silindi."
if ((!REAL)); then
  say "Canlı veritabanına dokunulmadı."
  exit 0
fi

# ---- The real restore ----
DOMAIN="$(site_domain)" || die "Ayar dosyası okunamadı: $APP_ENV"
say ""
say "DİKKAT: CANLI VERİTABANI bu yedekle değiştirilecek."
say "Yedekten sonra girilen her şey (hareket, sipariş, sayım) canlıdan silinir."
if [[ -n "$RELEASE" ]]; then say "Uygulama da $RELEASE sürümüne dönecek."; fi
if ((!SAFETY_BACKUP)); then say "Bugünkü veritabanının güvenlik yedeği ALINMAYACAK (--skip-safety-backup)."; fi
say "Onaylamak için sitenin adresini yazın ($DOMAIN):"
IFS= read -r ANSWER || ANSWER=""
[[ "$ANSWER" == "$DOMAIN" ]] || die "Onaylanmadı; hiçbir şey değişmedi."

load_release_state
BEFORE="$(current_release)" || BEFORE=""
SAFETY_STAMP="$(new_stamp)"
REPEAT="$(real_command "$RELEASE" "$ARCHIVE_ARGUMENT" --skip-safety-backup)"

say "Uygulama durduruluyor. Bundan sonra KESMEYİN (Ctrl-C işe yaramaz); yaklaşık $((TRIAL_MINUTES * 2)) dakika sürer, büyük veritabanında daha uzun."
protect_work
PHASE=stopped
systemctl stop "$SERVICE"
if ((SAFETY_BACKUP)); then
  say "Bugünkü durum yedekleniyor..."
  "$HERE/backup.sh" --local-only --stamp "$SAFETY_STAMP" \
    || die "Güvenlik yedeği alınamadı. Veritabanı bozuk olduğu için alınamıyorsa: $REPEAT"
  BACK="$(real_command "$BEFORE" "otomasyon-$SAFETY_STAMP.tar.gz.age" --skip-safety-backup)"
fi
# The nightly backup must not start in the middle.
take_lock backup 900

say "Geri yükleniyor..."
PHASE=restoring
hold_application
restore_database "$DATABASE" REPLACE || die "Geri yükleme başarısız."
PHASE=restored

# The login is a part of the server, not of the backup: on another server the user in the database points to
# a login that is not there. RESTORE keeps the snapshot options of the backup; they are set again to be sure.
# https://learn.microsoft.com/en-us/sql/t-sql/statements/restore-statements-transact-sql
if ! run_sql "$DATABASE" <<SQL
IF USER_ID(N'$APP_LOGIN') IS NULL CREATE USER [$APP_LOGIN] FOR LOGIN [$APP_LOGIN];
ELSE ALTER USER [$APP_LOGIN] WITH LOGIN = [$APP_LOGIN];
ALTER ROLE db_owner ADD MEMBER [$APP_LOGIN];
ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;
SQL
then
  die "Uygulama kullanıcısı veritabanına bağlanamadı."
fi

# Keys that are not here come back, so that the devices of that day stay registered. Keys that are here stay.
mkdir -p "$KEYS_DIR"
for key in "$WORK_DIR/content/keys"/*.xml; do
  if [[ ! -f "$key" || -L "$key" || -e "$KEYS_DIR/$(basename "$key")" ]]; then continue; fi
  cp "$key" "$KEYS_DIR/"
  chown "$SERVICE_USER:$SERVICE_USER" "$KEYS_DIR/$(basename "$key")"
  say "Oturum anahtarı geri geldi: $(basename "$key")"
done

if [[ -n "$RELEASE" ]]; then
  switch_release "$RELEASE" || die "Sürüm değiştirilemedi."
fi
allow_application
if [[ ! -L "$CURRENT_LINK" ]]; then
  PHASE="done"
  say "GERİ YÜKLENDİ. Bu sunucuda henüz yayın yok; şimdi publish.sh ile güncel sürümü yayınlayın."
  say "Eski sunucunun ayar dosyaları geri yüklenmedi, arşivin içinde duruyor (otomasyon.env, backup.env). Sunucu dışı hedefin ayarı ($RCLONE_CONF) hiçbir arşivde yoktur; yeniden tanımlayın."
  exit 0
fi

say "Uygulama başlatılıyor..."
PHASE=starting
systemctl reset-failed "$SERVICE" 2>/dev/null || true
systemctl start "$SERVICE" || true
if ! wait_healthy; then
  journalctl -u "$SERVICE" -n 60 --no-pager || true
  exit 1
fi
mark_good "$(current_release)"
PHASE="done"
say "GERİ YÜKLENDİ ve uygulama çalışıyor."
if ((SAFETY_BACKUP)); then
  say "Geri yüklemeden önceki durum saklandı; ona dönmek isterseniz: $(real_command "$BEFORE" "otomasyon-$SAFETY_STAMP.tar.gz.age")"
fi
