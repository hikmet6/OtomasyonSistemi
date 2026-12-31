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
  exit "$status"
}

take_lock operation 5
trap on_exit EXIT
trap 'exit 130' INT TERM

mkdir -p "$BACKUP_DIR"
WORK_DIR="$(mktemp -d "$BACKUP_DIR/.restore-XXXXXX")"

newest() { { grep -E "$ARCHIVE_PATTERN" || true; } | sort | tail -n 1; }

find_archive() {
  local remote name
  if ((FROM_REMOTE)); then
    remote="$(env_value "$BACKUP_ENV" BACKUP_REMOTE)" || remote=""
    remote="${remote%/}"
    [[ -n "$remote" ]] || die "Sunucu dışı hedef ayarlı değil ($BACKUP_ENV, BACKUP_REMOTE)."
    export RCLONE_CONFIG="$RCLONE_CONF"
    name="$SOURCE"
    if [[ "$name" == latest ]]; then name="$(rclone lsf --files-only "$remote" | newest)"; fi
    [[ "$name" =~ $ARCHIVE_PATTERN ]] || die "Hedefte yedek bulunamadı ya da ad geçersiz: ${name:-yok}"
    say "Sunucu dışındaki kopya indiriliyor: $name"
    rclone copyto "$remote/$name" "$WORK_DIR/$name"
    ARCHIVE_PATH="$WORK_DIR/$name"
    return
  fi
  if [[ "$SOURCE" == latest ]]; then
    name="$(find "$BACKUP_DIR" -maxdepth 1 -type f -printf '%f\n' | newest)"
    [[ -n "$name" ]] || die "$BACKUP_DIR içinde yedek yok."
    ARCHIVE_PATH="$BACKUP_DIR/$name"
  elif [[ "$SOURCE" == */* ]]; then
    ARCHIVE_PATH="$SOURCE"
  else
    ARCHIVE_PATH="$BACKUP_DIR/$SOURCE"
  fi
  [[ -r "$ARCHIVE_PATH" ]] || die "Arşiv bulunamadı: $ARCHIVE_PATH"
}

# '-i -' reads the private key from standard input: it is not on a command line and not on the disk.
# https://github.com/FiloSottile/age/blob/v1.1.1/doc/age.1.ronn
open_archive() {
  local identity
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
  local target="$1" replace="${2:-}" list logical type moves="" data=0 file _
  list="$(run_sql master <<< "RESTORE FILELISTONLY FROM DISK = N'$SQL_FILE';")" || return 1
  while IFS='|' read -r logical _ type _; do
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
    # One session: nobody can take the single-user place between the two statements.
    run_sql master <<SQL
IF CONVERT(nvarchar(20), DATABASEPROPERTYEX(N'$target', 'Status')) = N'ONLINE'
  ALTER DATABASE [$target] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE [$target] FROM DISK = N'$SQL_FILE' WITH CHECKSUM, REPLACE$moves;
ALTER DATABASE [$target] SET MULTI_USER WITH ROLLBACK IMMEDIATE;
SQL
  else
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

find_archive
say "Arşiv: $(basename "$ARCHIVE_PATH")"
open_archive
say "Yedek zamanı: $(env_value "$WORK_DIR/content/manifest" STAMP || true), o günkü sürüm: $(env_value "$WORK_DIR/content/manifest" RELEASE || true)"

run_trial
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

# From here a closed terminal must not stop the work.
trap '' HUP PIPE

say "Uygulama durduruluyor..."
systemctl stop "$SERVICE"
SAFETY_STAMP="$(new_stamp)"
if ((SAFETY_BACKUP)); then
  say "Bugünkü durum yedekleniyor..."
  if ! "$HERE/backup.sh" --local-only --stamp "$SAFETY_STAMP"; then
    systemctl start "$SERVICE" || true
    die "Güvenlik yedeği alınamadı; hiçbir şey değişmedi, uygulama yeniden başlatıldı. Veritabanı bozuk olduğu için alınamıyorsa --skip-safety-backup ile yineleyin."
  fi
fi

say "Geri yükleniyor..."
if ! restore_database "$DATABASE" REPLACE; then
  warn "Uygulama DURDURULMUŞ bırakıldı; veritabanı kullanılamaz durumda olabilir."
  if ((SAFETY_BACKUP)); then warn "Önceki durum: sudo otomasyon-restore --real --skip-safety-backup otomasyon-$SAFETY_STAMP.tar.gz.age"; fi
  die "Geri yükleme başarısız."
fi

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
  die "Veritabanı geri yüklendi ama uygulama kullanıcısı bağlanamadı; uygulama DURDURULMUŞ bırakıldı."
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
  switch_release "$RELEASE" || die "Sürüm değiştirilemedi; uygulama DURDURULMUŞ bırakıldı."
fi
if [[ ! -L "$CURRENT_LINK" ]]; then
  say "GERİ YÜKLENDİ. Bu sunucuda henüz yayın yok; şimdi publish.sh ile yayın yapın."
  exit 0
fi

say "Uygulama başlatılıyor..."
systemctl start "$SERVICE" || true
if ! wait_healthy; then
  journalctl -u "$SERVICE" -n 60 --no-pager || true
  die "Veritabanı geri yüklendi ama uygulama yanıt vermiyor. Günlüğün sonu yukarıda."
fi
say "GERİ YÜKLENDİ ve uygulama çalışıyor."
if ((SAFETY_BACKUP)); then say "Geri yüklemeden önceki durum saklandı: otomasyon-$SAFETY_STAMP.tar.gz.age"; fi
