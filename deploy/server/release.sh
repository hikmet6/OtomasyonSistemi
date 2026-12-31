#!/usr/bin/env bash
# The server's half of publish.sh: takes an uploaded archive into use. Installed as otomasyon-release.
#
#   sudo otomasyon-release <archive.tar.gz> <yyyyMMdd-HHmmss> <sha256 of the archive>
#
# Exit codes: 0 the new release runs; 2 it did not start and the old one runs again; 1 anything else.
set -Eeuo pipefail
umask 077

HERE="$(cd "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")/.." && pwd)"
# shellcheck source=../lib/common.sh
. "$HERE/lib/common.sh"

KEEP_RELEASES=5

[[ $# == 3 ]] || die "Kullanım: otomasyon-release <arşiv> <yyyyMMdd-HHmmss> <sha256>"
UPLOAD="$1"
STAMP="$2"
DIGEST="$3"

require_root
[[ "$STAMP" =~ $STAMP_PATTERN ]] || die "Geçersiz sürüm: $STAMP"
[[ -f "$UPLOAD" ]] || die "Yüklenen dosya bulunamadı: $UPLOAD"
[[ -r "$APP_ENV" ]] || die "Ayar dosyası yok: $APP_ENV. Önce server-setup.sh çalıştırılır."
[[ ! -e "$RELEASES_DIR/$STAMP" ]] || die "Bu sürüm sunucuda zaten var: $STAMP"

PARTIAL="$RELEASES_DIR/.partial-$STAMP"
PREVIOUS="$(current_release)" || PREVIOUS=""
RESTART_OLD=0

on_exit() {
  local status=$?
  if [[ -d "$PARTIAL" ]]; then rm -rf "$PARTIAL"; fi
  if ((RESTART_OLD)); then
    warn "Yayın yarıda kaldı; eski sürüm yeniden başlatılıyor."
    systemctl start "$SERVICE" || warn "Eski sürüm başlatılamadı: sudo systemctl start $SERVICE"
  fi
  exit "$status"
}

take_lock operation 5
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
  # The running process still has the password in its environment.
  systemctl restart "$SERVICE"
  wait_healthy || warn "Uygulama yeniden başlatıldıktan sonra yanıt vermedi: sudo journalctl -u $SERVICE -n 60"
  say "İlk yöneticinin parolası ayar dosyasından silindi."
}

say "Arşiv denetleniyor..."
ACTUAL="$(sha256sum "$UPLOAD" | cut -d ' ' -f 1)"
[[ "$ACTUAL" == "$DIGEST" ]] || die "Dosya yolda bozulmuş (özet tutmuyor); yeniden yayınlayın."
mkdir -p "$RELEASES_DIR"
mkdir "$PARTIAL"
tar -xzf "$UPLOAD" --no-same-owner -C "$PARTIAL"
[[ -f "$PARTIAL/Otomasyon.Api.dll" && -f "$PARTIAL/Otomasyon.Api.runtimeconfig.json" && -d "$PARTIAL/wwwroot" ]] \
  || die "Arşivin içeriği eksik; yayın yapılmadı."
chown -R root:root "$PARTIAL"
chmod -R u=rwX,go=rX "$PARTIAL"

wait_for_sql || die "Veritabanına ulaşılamadı; hiçbir şey değişmedi."

# The application stops before the backup, not after it: whatever is saved between the two would be lost if
# the backup turns out to be the way back (ADR 0017).
say "Uygulama durduruluyor..."
if [[ -n "$PREVIOUS" ]]; then RESTART_OLD=1; fi
systemctl stop "$SERVICE"
STATE_BEFORE="$(schema_state)" || die "Veritabanının durumu okunamadı; yayın yapılmadı."
say "Veritabanı yedekleniyor..."
"$HERE/backup.sh" --local-only --stamp "$STAMP" || die "Yedek alınamadı; yayın yapılmadı."

mv "$PARTIAL" "$RELEASES_DIR/$STAMP"
rm -f "$UPLOAD"
switch_release "$STAMP" || die "Sürüm değiştirilemedi."
RESTART_OLD=0
say "Yeni sürüm başlatılıyor: $STAMP (en çok $HEALTH_TIMEOUT saniye beklenir)..."
systemctl reset-failed "$SERVICE" 2>/dev/null || true
systemctl start "$SERVICE" || true

if wait_healthy; then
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
if [[ -z "$PREVIOUS" ]]; then
  say "Bu ilk yayın; dönülecek eski sürüm yok. Günlükteki hatayı giderip yeniden yayınlayın."
  exit 1
fi

if [[ "$STATE_BEFORE" == "$STATE_AFTER" ]]; then
  say "Yeni sürüm veritabanını değiştirmemiş; eski sürüme dönülüyor: $PREVIOUS"
  switch_release "$PREVIOUS" || die "Eski sürüme dönülemedi."
  systemctl reset-failed "$SERVICE" 2>/dev/null || true
  systemctl start "$SERVICE" || true
  if wait_healthy; then
    say "ESKİ SÜRÜM ÇALIŞIYOR: $PREVIOUS. Yayın yapılamadı; veri kaybı yok."
    exit 2
  fi
  die "Eski sürüm de yanıt vermedi: sudo journalctl -u $SERVICE -n 100"
fi

say "Yeni sürüm VERİTABANINI DEĞİŞTİRDİ; eski sürüm bu veritabanıyla çalıştırılmaz (ADR 0017)."
say "Uygulama durdurulmuş bırakıldı. İki yol var:"
say "  1) Hatayı giderip yeniden yayınlamak (publish.sh)."
say "  2) Yayından hemen önceki yedeğe ve eski sürüme dönmek; yedeğin özel anahtarı gerekir:"
say "     sudo otomasyon-restore --real --release $PREVIOUS otomasyon-$STAMP.tar.gz.age"
exit 1
