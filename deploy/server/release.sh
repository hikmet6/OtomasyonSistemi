#!/usr/bin/env bash
# The server's half of publish.sh: takes an uploaded archive into use. Installed as otomasyon-release.
#
#   sudo otomasyon-release <archive.tar.gz> <yyyyMMdd-HHmmss> <sha256 of the archive> [seconds to wait for health]
#
# Exit codes: 0 the new release runs; 42 it did not start and the old one runs again; 1 anything else.
# (42 because a failed tar or grep ends with 2, and that must not read as "the old one runs".)
set -Eeuo pipefail
umask 077

HERE="$(cd "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")/.." && pwd)"
# shellcheck source=../lib/common.sh
. "$HERE/lib/common.sh"

KEEP_RELEASES=5
OLD_RELEASE_RUNS=42

[[ $# == 3 || $# == 4 ]] || die "Kullanım: otomasyon-release <arşiv> <yyyyMMdd-HHmmss> <sha256> [saniye]"
UPLOAD="$1"
STAMP="$2"
DIGEST="$3"
HEALTH_TIMEOUT="${4:-$HEALTH_TIMEOUT}"

require_root
[[ "$STAMP" =~ $STAMP_PATTERN ]] || die "Geçersiz sürüm: $STAMP"
[[ "$HEALTH_TIMEOUT" =~ ^[1-9][0-9]{0,4}$ ]] || die "Geçersiz bekleme süresi: $HEALTH_TIMEOUT"
[[ -f "$UPLOAD" ]] || die "Yüklenen dosya bulunamadı: $UPLOAD"
[[ -r "$APP_ENV" ]] || die "Ayar dosyası yok: $APP_ENV. Önce server-setup.sh çalıştırılır."
[[ ! -e "$RELEASES_DIR/$STAMP" ]] || die "Bu sürüm sunucuda zaten var: $STAMP"

# Releases and backups are put in order by their names, and this name comes from the Windows clock.
check_clock() {
  local made difference
  made="$(date -d "${STAMP:0:4}-${STAMP:4:2}-${STAMP:6:2} ${STAMP:9:2}:${STAMP:11:2}:${STAMP:13:2}" +%s)" || die "Geçersiz sürüm: $STAMP"
  difference=$(($(date +%s) - made))
  ((difference >= -300 && difference <= 7200)) \
    || die "Sürümün zamanı ($STAMP) sunucunun saatiyle tutmuyor ($(new_stamp)). Bilgisayarınızın tarihini, saatini ve saat dilimini denetleyip yeniden yayınlayın; hiçbir şey değişmedi."
}
check_clock

PARTIAL="$RELEASES_DIR/.partial-$STAMP"
PREVIOUS="$(current_release)" || PREVIOUS=""
PHASE=checking # checking, stopped (link not touched yet), started (new release), decided
UPLOAD_CHECKED=0

on_exit() {
  local status=$?
  if [[ -d "$PARTIAL" ]]; then rm -rf "$PARTIAL"; fi
  if ((UPLOAD_CHECKED)); then rm -f "$UPLOAD"; fi
  case "$PHASE" in
    stopped)
      if [[ -z "$PREVIOUS" ]]; then
        warn "Yayın yapılmadı; bu sunucuda henüz çalışan bir sürüm yok. Nedeni giderip yeniden yayınlayın: deploy/publish.sh"
      elif [[ -n "$HELD" ]]; then
        warn "Yayın yapılmadı. Uygulama önceden de DURDURULMUŞTU, öyle kaldı. Nedeni giderip yeniden yayınlayın: deploy/publish.sh"
      elif systemctl start "$SERVICE"; then
        warn "Yayın yapılmadı; eski sürüm yeniden başlatıldı: $PREVIOUS"
      else
        warn "Yayın yapılmadı ve uygulama DURDURULMUŞ durumda. Başlatmak için: sudo systemctl start otomasyon"
      fi
      ;;
    started)
      warn "Yayın yarıda kesildi: $STAMP başlatıldı ama yanıtı beklenmedi. Birkaç dakika sonra siteyi açın; açılmıyorsa yeniden yayınlayın: deploy/publish.sh"
      ;;
  esac
  exit "$status"
}

take_lock operation 5
load_release_state
trap on_exit EXIT
# A lost SSH connection must not leave the application stopped.
trap '' HUP PIPE

# What a rollback of the link depends on: the migrations of every module and, because a migration can fail
# half way without being recorded, the last change of any object. Sequences are left out: numbers are taken
# from them all day.
schema_state() {
  run_sql "$DATABASE" <<'SQL'
DECLARE @query nvarchar(max) = N'SELECT CONCAT(N''objects|'', COUNT(*), N''|'', CONVERT(nvarchar(30), MAX(modify_date), 126)) AS item FROM sys.objects WHERE is_ms_shipped = 0 AND type <> ''SO''';
SELECT @query += N' UNION ALL SELECT CONCAT(N''' + s.name + N'|'', MigrationId) FROM ' + QUOTENAME(s.name) + N'.[__EFMigrationsHistory]'
FROM sys.tables AS t JOIN sys.schemas AS s ON s.schema_id = t.schema_id
WHERE t.name = N'__EFMigrationsHistory';
SET @query += N' ORDER BY item;';
EXEC sys.sp_executesql @query;
SQL
}

remove_old_releases() {
  local name
  while IFS= read -r name; do
    [[ "$name" == "$STAMP" || "$name" == "$PREVIOUS" ]] && continue
    rm -rf "${RELEASES_DIR:?}/$name"
    say "Eski sürüm silindi: $name"
  done < <(find "$RELEASES_DIR" -mindepth 1 -maxdepth 1 -type d -printf '%f\n' \
    | { grep -E "$STAMP_PATTERN" || true; } | sort -r | tail -n "+$((KEEP_RELEASES + 1))")
}

# The first administrator's password has no business in the settings once that person exists.
remove_first_administrator() {
  local counts temporary
  grep -q '^Bootstrap__Admin__' "$APP_ENV" || return 0
  counts="$(count_rows "$DATABASE")" || return 0
  counts="${counts//[[:space:]]/}"
  [[ "${counts##*|}" =~ ^[1-9][0-9]*$ ]] || {
    warn "Kullanıcı oluşmamış; ilk yönetici ayarları $APP_ENV içinde bırakıldı."
    return 0
  }
  temporary="$(mktemp "$ETC_DIR/.env-XXXXXX")"
  grep -v '^Bootstrap__Admin__' "$APP_ENV" > "$temporary"
  chown "root:$SERVICE_USER" "$temporary"
  chmod 640 "$temporary"
  mv -f "$temporary" "$APP_ENV"
  say "İlk yöneticinin parolası ayar dosyasından silindi; uygulama bir kez daha başlatılıyor."
  # The running process still has the password in its environment.
  systemctl restart "$SERVICE" || true
  wait_healthy \
    || die "$STAMP yayınlandı ve bir kez yanıt verdi, ama yeniden başlatılınca yanıt vermiyor. Neden: sudo journalctl -u otomasyon -n 100"
}

start_release() {
  systemctl reset-failed "$SERVICE" 2>/dev/null || true
  systemctl start "$SERVICE" || true
}

say "Arşiv denetleniyor..."
ACTUAL="$(sha256sum "$UPLOAD" | cut -d ' ' -f 1)"
[[ "$ACTUAL" == "$DIGEST" ]] || die "Dosya yolda bozulmuş (özet tutmuyor); yeniden yayınlayın."
UPLOAD_CHECKED=1
mkdir -p "$RELEASES_DIR"
mkdir "$PARTIAL"
tar -xzf "$UPLOAD" --no-same-owner -C "$PARTIAL" \
  || die "Arşiv açılamadı (disk dolmuş olabilir: df -h); hiçbir şey değişmedi."
[[ -f "$PARTIAL/Otomasyon.Api.dll" && -f "$PARTIAL/Otomasyon.Api.runtimeconfig.json" && -d "$PARTIAL/wwwroot" ]] \
  || die "Arşivin içeriği eksik; yayın yapılmadı."
chown -R root:root "$PARTIAL"
chmod -R u=rwX,go=rX "$PARTIAL"
# A release without a package of the desktop app keeps the one the computers find here now. Links, not copies: it is large.
if [[ ! -d "$PARTIAL/masaustu" && -n "$PREVIOUS" && -d "$RELEASES_DIR/$PREVIOUS/masaustu" ]]; then
  cp -al "$RELEASES_DIR/$PREVIOUS/masaustu" "$PARTIAL/masaustu" \
    || die "Masaüstü paketi önceki sürümden alınamadı; hiçbir şey değişmedi."
fi

wait_for_sql || die "Veritabanına ulaşılamadı; hiçbir şey değişmedi."
# Whatever earlier runs left behind, a release that answers now is a good one.
if [[ -n "$PREVIOUS" ]] && is_healthy; then mark_good "$PREVIOUS"; fi

# The application stops before the backup, not after it: whatever is saved between the two would be lost if
# the backup turns out to be the way back (ADR 0017).
say "Uygulama durduruluyor. Bundan sonra KESMEYİN (Ctrl-C işe yaramaz): yedek ve açılış birkaç dakika sürebilir."
protect_work
PHASE=stopped
systemctl stop "$SERVICE"
STATE_BEFORE="$(schema_state)" || die "Veritabanı açılamadı. Yarım kalmış bir geri yükleme varsa önce o tamamlanır: sudo otomasyon-restore --real <arşiv>"
say "Veritabanı yedekleniyor..."
"$HERE/backup.sh" --local-only --stamp "$STAMP" || die "Yedek alınamadı."

mv "$PARTIAL" "$RELEASES_DIR/$STAMP"
# The link may go back only to a release that is known to have run on the database as it is now. Written down
# before the new release starts, so that the way back is known even if this run is cut off.
CAN_RETURN=0
if [[ -n "$PREVIOUS" && "$PREVIOUS" == "$GOOD_RELEASE" && -z "$HELD" && -z "$BACK_STAMP" ]]; then
  CAN_RETURN=1
  BACK_RELEASE="$PREVIOUS"
  BACK_STAMP="$STAMP"
  save_release_state
fi
switch_release "$STAMP" || die "Sürüm değiştirilemedi."
PHASE=started
if [[ -n "$HELD" ]]; then allow_application; fi
say "Yeni sürüm başlatılıyor: $STAMP (en çok $HEALTH_TIMEOUT saniye beklenir)..."
start_release

if wait_healthy; then
  PHASE=decided
  mark_good "$STAMP"
  remove_first_administrator
  remove_old_releases
  say "YAYIN TAMAM: $STAMP çalışıyor."
  exit 0
fi

say "---- Günlüğün sonu ----"
journalctl -u "$SERVICE" -n 60 --no-pager || true
say "-----------------------"
systemctl stop "$SERVICE" || true
say "YENİ SÜRÜM YANIT VERMEDİ: $STAMP durduruldu."

STATE_AFTER="$(schema_state)" || STATE_AFTER="unknown"
if ((CAN_RETURN)) && [[ "$STATE_BEFORE" == "$STATE_AFTER" ]]; then
  say "Yeni sürüm veritabanının yapısını değiştirmemiş; eski sürüme dönülüyor: $PREVIOUS"
  if switch_release "$PREVIOUS"; then
    BACK_RELEASE=""
    BACK_STAMP=""
    save_release_state
    start_release
    PHASE=decided
    if wait_healthy; then
      say "ESKİ SÜRÜM ÇALIŞIYOR: $PREVIOUS. Yayın yapılamadı; hareket, sipariş ve kartlar olduğu gibi duruyor."
      say "Yeni sürüm kısa süre çalıştıysa yetki listesini güncellemiş olabilir; bir kişide yetki eksik görünürse Roller ekranına bakın."
      exit "$OLD_RELEASE_RUNS"
    fi
    die "ESKİ SÜRÜM DE YANIT VERMEDİ: $PREVIOUS. Başlatıldı, denemeyi sürdürüyor. Neden: sudo journalctl -u otomasyon -n 100"
  fi
  warn "Eski sürüme dönülemedi: $PREVIOUS"
fi

hold_application
PHASE=decided
say "Uygulama DURDURULMUŞ bırakıldı; sunucu yeniden başlasa da açılmaz."
if [[ -n "$BACK_STAMP" ]]; then
  if [[ "$BACK_STAMP" != "$STAMP" ]]; then
    say "Önceki yayın da yanıt vermemişti; en son çalışan sürüm: $BACK_RELEASE."
  elif [[ "$STATE_BEFORE" != "$STATE_AFTER" ]]; then
    say "Yeni sürüm VERİTABANINI DEĞİŞTİRDİ; eski sürüm bu veritabanıyla çalıştırılmaz (ADR 0017)."
  fi
  say "Hatayı giderip yeniden yayınlayın (deploy/publish.sh). Bu olmuyorsa çalışan son duruma dönülür;"
  say "yedeğin özel anahtarı gerekir ve o yedekten sonra girilen her şey silinir:"
  say "     sudo otomasyon-restore --real --release $BACK_RELEASE otomasyon-$BACK_STAMP.tar.gz.age"
  say "Bu yedek, bir sürüm yeniden çalışana kadar sunucudan silinmez."
elif [[ -n "$GOOD_RELEASE" ]]; then
  say "En son çalışan sürüm: $GOOD_RELEASE. Hatayı giderip yeniden yayınlayın: deploy/publish.sh"
else
  say "Bu sunucuda henüz çalışmış bir sürüm yok, dönülecek yer de yok. Hatayı giderip yeniden yayınlayın: deploy/publish.sh"
fi
exit 1
