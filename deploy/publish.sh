#!/usr/bin/env bash
# Publishes the application from the owner's Windows computer. Run it in Git Bash:
#
#   deploy/publish.sh user@server
#
# The address can be kept in deploy/publish.env instead (OTOMASYON_SSH="user@server"); *.env files never
# enter git. Refuses a working tree that is dirty (--allow-dirty) or has commits GitHub does not have
# (--allow-unpushed), so that what runs on the server can always be found again. --wait SECONDS is for a release
# whose migrations need longer than the 300 seconds the server waits for its answer.
#
# The package of the desktop app goes along (masaustu-paket.sh), or the computers keep the one they have: with
# --web-only, and as long as nobody has made the key that signs it.
set -Eeuo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPOSITORY="$(cd "$HERE/.." && pwd)"
PROJECT="src/Host/Otomasyon.Api/Otomasyon.Api.csproj"
DESKTOP_KEY="src/Desktop/Otomasyon.Desktop/Update/masaustu-imza.pub.pem"

say() { printf '%s\n' "$*"; }
die() {
  printf 'HATA: %s\n' "$*" >&2
  exit 1
}

ALLOW_DIRTY=0
ALLOW_UNPUSHED=0
WEB_ONLY=0
TARGET=""
WAIT=""
while (($#)); do
  case "$1" in
    --allow-dirty) ALLOW_DIRTY=1 ;;
    --allow-unpushed) ALLOW_UNPUSHED=1 ;;
    --web-only) WEB_ONLY=1 ;;
    --wait)
      WAIT="${2:-}"
      [[ "$WAIT" =~ ^[1-9][0-9]{0,4}$ ]] || die "--wait saniye ister, ör. --wait 1200"
      shift
      ;;
    -*) die "Bilinmeyen seçenek: $1" ;;
    *) TARGET="$1" ;;
  esac
  shift
done

if [[ -z "$TARGET" && -r "$HERE/publish.env" ]]; then
  TARGET="$(sed -nE 's/^OTOMASYON_SSH="?([^"[:space:]]*)"?[[:space:]]*$/\1/p' "$HERE/publish.env" | tail -n 1)"
fi
[[ "$TARGET" =~ ^[A-Za-z0-9._-]+@[A-Za-z0-9._-]+$ ]] \
  || die "Sunucu adresi gerekli: deploy/publish.sh kullanici@sunucu"

cd "$REPOSITORY"
COMMIT="$(git rev-parse HEAD)"
DIRTY="$(git status --porcelain)"
if [[ -n "$DIRTY" ]] && ((!ALLOW_DIRTY)); then
  printf '%s\n' "$DIRTY" >&2
  die "Kaydedilmemiş (commit edilmemiş) değişiklik var. Önce kaydedin ya da --allow-dirty ekleyin."
fi
if ((!ALLOW_UNPUSHED)); then
  UPSTREAM="$(git rev-parse --abbrev-ref --symbolic-full-name '@{upstream}' 2>/dev/null)" \
    || die "Bu dalın GitHub'da karşılığı yok. Önce gönderin (git push) ya da --allow-unpushed ekleyin."
  git fetch --quiet || die "GitHub'a ulaşılamadı; gönderilmemiş kayıt olup olmadığı bilinmiyor (--allow-unpushed atlar)."
  git merge-base --is-ancestor HEAD "$UPSTREAM" \
    || die "GitHub'a gönderilmemiş kayıt var. Önce git push yapın ya da --allow-unpushed ekleyin."
fi

STAMP="$(date +%Y%m%d-%H%M%S)"
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT
OUTPUT="$WORK_DIR/publish"
ARCHIVE="otomasyon-$STAMP.tar.gz"

say "Derleniyor (${COMMIT:0:7}, sürüm $STAMP)..."
dotnet publish "$PROJECT" -c Release -o "$OUTPUT"
[[ -f "$OUTPUT/Otomasyon.Api.dll" && -f "$OUTPUT/wwwroot/index.html" ]] || die "Derleme çıktısı eksik."
# The development settings hold a development password; the server never reads them.
rm -f "$OUTPUT/appsettings.Development.json"
{
  printf 'release=%s\ncommit=%s\n' "$STAMP" "$COMMIT"
  if [[ -n "$DIRTY" ]]; then printf 'uncommitted changes=yes\n'; fi
} > "$OUTPUT/release.txt"

if ((WEB_ONLY)); then
  say "Masaüstü paketi bu yayında yok (--web-only); sunucuda önceki paket kalır."
elif [[ ! -e "$DESKTOP_KEY" ]]; then
  say "MASAÜSTÜ PAKETİ YOK: imza anahtarı henüz oluşturulmamış. Bir kez çalıştırın: deploy/masaustu-paket.sh --anahtar-olustur"
else
  # A release has our key and our id, also when a trial left its own in this shell.
  env -u MASAUSTU_OZEL_ANAHTAR -u MASAUSTU_ACIK_ANAHTAR -u MASAUSTU_KIMLIK "$HERE/masaustu-paket.sh" "$STAMP" "$OUTPUT/masaustu" \
    || die "Masaüstü paketi hazırlanamadı; nedeni yukarıda. Sunucuya hiçbir şey gönderilmedi. Yalnız web'i yayınlamak için --web-only ekleyin."
fi

say "Paketleniyor..."
tar -czf "$WORK_DIR/$ARCHIVE" --owner=0 --group=0 --numeric-owner -C "$OUTPUT" .
DIGEST="$(sha256sum "$WORK_DIR/$ARCHIVE" | cut -d ' ' -f 1)"
DIGEST="${DIGEST#\\}"

say "Sunucuya gönderiliyor: $TARGET"
scp "$WORK_DIR/$ARCHIVE" "$TARGET:$ARCHIVE" \
  || die "Dosya sunucuya gönderilemedi; nedeni yukarıda. Sunucuda çalışan sürüm değişmedi. Yeniden yayınlayın."

say "Sunucuda devreye alınıyor (uygulama bu sırada kısa süre kapanır)..."
STATUS=0
ssh -t "$TARGET" "sudo otomasyon-release '$ARCHIVE' '$STAMP' '$DIGEST'${WAIT:+ $WAIT}" || STATUS=$?
case "$STATUS" in
  0)
    say "YAYIN BAŞARILI: $STAMP"
    say "Açık ekranlar 'Yeni sürüm hazır' şeridindeki Yenile düğmesine basılınca yeni sürüme geçer."
    ;;
  42) die "Yeni sürüm çalışmadı; sunucuda ESKİ SÜRÜM ÇALIŞIYOR. Neden, yukarıdaki günlükte." ;;
  255) die "Bağlantı koptu. Sunucudaki iş sürüyor olabilir; birkaç dakika sonra siteyi açıp bakın. Site açılmıyorsa yeniden yayınlayın." ;;
  *) die "YAYIN BAŞARISIZ. Yapılacaklar yukarıda, sunucunun son satırlarında yazıyor." ;;
esac
