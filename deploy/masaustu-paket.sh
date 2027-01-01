#!/usr/bin/env bash
# Makes the package of the desktop app (ADR 0035). Needs Windows; run it in Git Bash. publish.sh calls it for every release.
#
#   deploy/masaustu-paket.sh --anahtar-olustur      once: makes the key that signs the packages
#   deploy/masaustu-paket.sh [--adres https://...] <yyyyMMdd-HHmmss> <new folder>
#
# The folder then holds what the server offers under /masaustu/: the feed, its signature, the package and the setup.
# With the address of the server the program does not ask for it at its first start; it can be kept in
# deploy/publish.env (OTOMASYON_ADRES="https://...").
#
# Only tests and trials set MASAUSTU_OZEL_ANAHTAR and MASAUSTU_ACIK_ANAHTAR, the files of a key of their own, and
# MASAUSTU_KIMLIK, a package id of their own: to Windows that is another program, and its setup makes no shortcuts.
set -Eeuo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPOSITORY="$(cd "$HERE/.." && pwd)"
# shellcheck source=lib/masaustu-imza.sh
. "$HERE/lib/masaustu-imza.sh"

PROJECT="src/Desktop/Otomasyon.Desktop/Otomasyon.Desktop.csproj"
ICON="src/Desktop/Otomasyon.Desktop/otomasyon.ico"
PUBLIC_IN_REPOSITORY="src/Desktop/Otomasyon.Desktop/Update/masaustu-imza.pub.pem"
PRIVATE_KEY="${MASAUSTU_OZEL_ANAHTAR:-$(cygpath -u "$USERPROFILE")/.otomasyon/masaustu-imza.pem}"
PUBLIC_KEY="${MASAUSTU_ACIK_ANAHTAR:-$REPOSITORY/$PUBLIC_IN_REPOSITORY}"
PACKAGE="${MASAUSTU_KIMLIK:-OtomasyonMasaustu}"
SHORTCUTS="Desktop,StartMenuRoot"
if [[ -n "${MASAUSTU_KIMLIK:-}" ]]; then SHORTCUTS=None; fi
LINE="$(printf '=%.0s' {1..70})"

say() { printf '%s\n' "$*"; }
die() {
  printf 'HATA: %s\n' "$*" >&2
  exit 1
}

make_key() {
  local public made="İMZA ANAHTARI OLUŞTURULDU."
  if [[ -e "$PUBLIC_KEY" ]]; then
    [[ ! -e "$PRIVATE_KEY" ]] \
      || die "Anahtar zaten var: $(cygpath -w "$PRIVATE_KEY"). Yenisi yapılmaz; kurulu programlar yalnız bu anahtarın imzaladığını alır."
    die "Projede (GitHub) imza anahtarının açık yarısı var, özel yarısı ise bu bilgisayarda yok. Yedeğini (USB bellek) şuraya koyun: $(cygpath -w "$PRIVATE_KEY")
Yedek de yoksa $PUBLIC_IN_REPOSITORY dosyasını silip bu komutu yeniden çalıştırın; o zaman program her bilgisayara bir kez elle yeniden kurulur."
  fi
  if [[ -e "$PRIVATE_KEY" ]]; then # made in another checkout, or by a run that was cut off here
    made="ANAHTAR ZATEN VARDI; açık yarısı yeniden yazıldı."
  else
    create_private_key "$PRIVATE_KEY" || die "Anahtar oluşturulamadı; nedeni yukarıda."
  fi
  public="$(public_half "$PRIVATE_KEY")" || die "Anahtar okunamadı: $(cygpath -w "$PRIVATE_KEY")"
  printf '%s\n' "$public" > "$PUBLIC_KEY"
  say "$made Şimdi iki iş var:"
  say
  say "1. Açık yarısını kaydedip gönderin:"
  say "     git add $PUBLIC_IN_REPOSITORY"
  say "     git commit -m \"Feat: the public half of the key that signs the desktop app\""
  say "     git push"
  say
  say "2. Özel yarısını bir USB belleğe kopyalayın ve belleği kilitli bir yerde saklayın:"
  say "     $(cygpath -w "$PRIVATE_KEY")"
  say "   Kaybolursa program her bilgisayara bir kez elle yeniden kurulur. Başkasının eline geçerse o kişi"
  say "   bilgisayarlara program koyabilir: kimseye göndermeyin, git'e ve sunucuya koymayın."
}

ADDRESS=""
ARGUMENTS=()
while (($#)); do
  case "$1" in
    --anahtar-olustur)
      make_key
      exit 0
      ;;
    --adres)
      ADDRESS="${2:-}"
      [[ -n "$ADDRESS" ]] || die "--adres sunucunun adresini ister, ör. --adres https://stok.sirketiniz.com.tr"
      shift
      ;;
    -*) die "Bilinmeyen seçenek: $1" ;;
    *) ARGUMENTS+=("$1") ;;
  esac
  shift
done

((${#ARGUMENTS[@]} == 2)) || die "Kullanım: deploy/masaustu-paket.sh [--adres https://...] <yyyyMMdd-HHmmss> <yeni klasör>"
STAMP="${ARGUMENTS[0]}"
TARGET="$(cygpath -au "${ARGUMENTS[1]}")" # named from where the caller stands, and this script leaves that place
[[ "$STAMP" =~ ^[0-9]{8}-[0-9]{6}$ ]] || die "Geçersiz sürüm: $STAMP"
[[ ! -e "$TARGET" ]] || die "Klasör zaten var: $TARGET"

if [[ -z "$ADDRESS" && -r "$HERE/publish.env" ]]; then
  ADDRESS="$(sed -nE 's/^OTOMASYON_ADRES="?([^"[:space:]]*)"?[[:space:]]*$/\1/p' "$HERE/publish.env" | tail -n 1)"
fi
# The program takes updates over http from its own computer only, so another address would leave it without them.
[[ -z "$ADDRESS" || "$ADDRESS" =~ ^(https://[A-Za-z0-9.-]+|http://localhost)(:[0-9]+)?/?$ ]] \
  || die "Sunucunun adresi https ile başlar ve alan adıyla biter, ör. https://stok.sirketiniz.com.tr (verilen: $ADDRESS)"

[[ -e "$PUBLIC_KEY" ]] \
  || die "İmza anahtarı henüz oluşturulmamış; imzasız paket hazırlanmaz. Bir kez çalıştırın: deploy/masaustu-paket.sh --anahtar-olustur"
[[ -e "$PRIVATE_KEY" ]] \
  || die "İmza anahtarının özel yarısı bu bilgisayarda yok. Yedeğini (USB bellek) şuraya koyun: $(cygpath -w "$PRIVATE_KEY")"
same_key "$PRIVATE_KEY" "$PUBLIC_KEY" \
  || die "İmza anahtarının iki yarısı birbirine ait değil; kurulu programlar bu paketi reddederdi. Doğru özel yarıyı yedeğinden (USB bellek) şuraya koyun: $(cygpath -w "$PRIVATE_KEY")"

# 20270101-090305 becomes 2027.101.903. The leading zeros go, or bash would read the numbers as octal.
VERSION="$((10#${STAMP:0:4})).$((10#${STAMP:4:4})).$((10#${STAMP:9:4}))"
# .NET goes out inside the package, so only a release brings its security fixes. The SDK would take the runtime it was
# released with; the program gets the one that belongs to our ASP.NET Core packages.
RUNTIME="$(sed -nE 's/.*"Microsoft\.AspNetCore\.Components\.WebView" Version="([0-9.]+)".*/\1/p' "$REPOSITORY/Directory.Packages.props")"
[[ -n "$RUNTIME" ]] || die "Directory.Packages.props içinde .NET sürümü bulunamadı."

cd "$REPOSITORY"
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT
# Git Bash would take what follows -p: for a path.
export MSYS2_ARG_CONV_EXCL="-p:"

say "Masaüstü programı derleniyor (sürüm $VERSION${ADDRESS:+, sunucu $ADDRESS})..."
[[ -n "$ADDRESS" ]] || say "Sunucunun adresi verilmedi; program ilk açılışta sorar (deploy/publish.env: OTOMASYON_ADRES)."
# Ready to run: 7 MB more to fetch, a fifth of a second less at every start and more on a slow processor (ADR 0035).
dotnet publish "$PROJECT" -c Release -r win-x64 --self-contained true -o "$WORK_DIR/program" \
  -p:Version="$VERSION" -p:RuntimeFrameworkVersion="$RUNTIME" -p:PublishReadyToRun=true \
  -p:UpdateKeyFile="$(cygpath -m "$PUBLIC_KEY")" ${ADDRESS:+-p:ServerAddress="$ADDRESS"}

# What .NET and ASP.NET Core contain of others they say themselves, in their packages.
PACKAGES="$(cygpath -u "$(dotnet nuget locals global-packages --list | sed -E 's/^[^:]*: //; s/\r$//')")"
for notices in microsoft.{netcore.app.runtime.win-x64,aspnetcore.signalr.client,aspnetcore.components.webview}; do
  printf '\r\n%s\r\n%s %s\r\n%s\r\n\r\n' "$LINE" "$notices" "$RUNTIME" "$LINE"
  cat "$PACKAGES/$notices/$RUNTIME/THIRD-PARTY-NOTICES.txt"
done >> "$WORK_DIR/program/THIRD-PARTY-NOTICES.txt"

say "Masaüstü paketi hazırlanıyor..."
dotnet tool restore
dotnet vpk pack --skip-updates --packId "$PACKAGE" --packVersion "$VERSION" --packTitle Otomasyon --packAuthors Otomasyon \
  --packDir "$WORK_DIR/program" --mainExe Otomasyon.Desktop.exe --icon "$ICON" --framework webview2 \
  --runtime win-x64 --channel win --delta None --noPortable --shortcuts "$SHORTCUTS" --outputDir "$WORK_DIR/paket"
sign_feed "$PRIVATE_KEY" "$WORK_DIR/paket/releases.win.json"

mkdir -p "$TARGET"
mv "$WORK_DIR/paket/releases.win.json" "$WORK_DIR/paket/releases.win.json.sig" "$WORK_DIR/paket/$PACKAGE-$VERSION-full.nupkg" "$TARGET/"
mv "$WORK_DIR/paket/$PACKAGE-win-Setup.exe" "$TARGET/Otomasyon-Kurulum.exe"
say "Masaüstü paketi hazır: sürüm $VERSION, $(du -sm "$TARGET" | cut -f 1) MB."
# The signed feed does not name the setup, so this is how somebody tells ours from one that was exchanged on the server.
say "Kurulum dosyasının SHA-256 özeti: $(sha256sum < "$TARGET/Otomasyon-Kurulum.exe" | cut -d ' ' -f 1)"
if [[ -n "${MASAUSTU_KIMLIK:-}${MASAUSTU_ACIK_ANAHTAR:-}" ]]; then
  say "DENEME PAKETİ, yayınlamayın: kimliği $PACKAGE, anahtarı $PUBLIC_KEY."
fi
