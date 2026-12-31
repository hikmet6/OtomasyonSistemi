#!/usr/bin/env bash
# Runs the application's recovery commands with the service's settings, as the service's user. Installed as
# otomasyon-admin. For when nobody can sign in.
#
#   sudo otomasyon-admin status
set -Eeuo pipefail

HERE="$(cd "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")/.." && pwd)"
# shellcheck source=../lib/common.sh
. "$HERE/lib/common.sh"

require_root
[[ -f "$CURRENT_LINK/Otomasyon.Api.dll" ]] || die "Bu sunucuda henüz yayın yok."
export_app_settings || die "Ayar dosyası okunamadı: $APP_ENV"
cd "$CURRENT_LINK"

# Without --login, runuser keeps the environment; that is how the settings reach the command without being on
# a command line. https://man7.org/linux/man-pages/man1/runuser.1.html
exec runuser -u "$SERVICE_USER" -- dotnet Otomasyon.Api.dll admin "$@"
