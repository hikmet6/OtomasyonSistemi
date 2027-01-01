#!/usr/bin/env bash
# Prepares a new Ubuntu 24.04 server for Otomasyon (ADR 0006). The owner copies the deploy folder to the
# server and runs:
#
#   sudo bash server-setup.sh [--settings server-setup.env]
#
# (with "bash", because a copy made with WinSCP or from PowerShell is not executable)
# Repeatable: a second run completes what is missing. It never overwrites the settings file, the keys, the
# sa password or the database.
set -Eeuo pipefail
umask 022

HERE="$(cd "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")" && pwd)"
# shellcheck source=lib/common.sh
. "$HERE/lib/common.sh"

MINIMUM_RUNTIME=10.0.16 # CVE-2026-136581, -133289, -136568 are in the shared framework before it
COLLATION=SQL_Latin1_General_CP1_CI_AS
MSSQL_CONF="$ROOT_DIR/var/opt/mssql/mssql.conf"
MSSQL_CONF_TOOL="$ROOT_DIR/opt/mssql/bin/mssql-conf"
SQL_SETUP_DONE="$ETC_DIR/.sql-setup-done"
FIRST_SIGN_IN_FILE="$ROOT_DIR/root/otomasyon-ilk-giris.txt"
INSTALL_DIR="$ROOT_DIR/usr/local/lib/otomasyon"
COMMAND_DIR="$ROOT_DIR/usr/local/sbin"
UNIT_DIR="$ROOT_DIR/etc/systemd/system"
CADDYFILE="$ROOT_DIR/etc/caddy/Caddyfile"
SSHD_DROP_IN="$ROOT_DIR/etc/ssh/sshd_config.d/10-otomasyon.conf"
KEYRING_DIR="$ROOT_DIR/usr/share/keyrings"
APT_DIR="$ROOT_DIR/etc/apt"

SETTINGS=""
while (($#)); do
  case "$1" in
    --settings)
      SETTINGS="${2:-}"
      [[ -r "$SETTINGS" ]] || die "Ayar dosyası okunamadı: ${SETTINGS:-verilmedi}"
      shift
      ;;
    *) die "Bilinmeyen seçenek: $1" ;;
  esac
  shift
done

trap 'warn "Kurulum yarıda kaldı (satır $LINENO). Nedeni giderip aynı komutu yeniden çalıştırın; kaldığı yerden tamamlar."' ERR

NOTES=()
step() { say ""; say "== $* =="; }
note() { NOTES+=("$*"); }

# ---- Answers ----

# answer VARIABLE KEY QUESTION PATTERN [optional]: from the settings file, else asked.
answer() {
  local value=""
  if [[ -n "$SETTINGS" ]]; then value="$(env_value "$SETTINGS" "$2")" || value=""; fi
  while :; do
    # The bytes of control characters, so that the server's language does not matter.
    if [[ -n "$value" && "$value" =~ $4 && "$(LC_ALL=C tr -d '\000-\037\177' <<< "$value")" == "$value" ]]; then break; fi
    if [[ -n "$value" ]]; then warn "Geçersiz değer: $value"; fi
    printf '%s ' "$3"
    IFS= read -r value || die "Yanıt okunamadı ($2)."
    if [[ -z "$value" && "${5:-}" == optional ]]; then break; fi
  done
  printf -v "$1" '%s' "$value"
}

# Letters, digits and what company and person names hold; nothing that means something inside double quotes
# in an environment file.
SAFE_TEXT='^[^"\\$`]{1,100}$'
DOMAIN_PATTERN='^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}$'
# Without leading zeros, which ufw refuses.
IPV4_PATTERN='^((25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])\.){3}(25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])$'

new_password() {
  local raw password=""
  until [[ ${#password} == 32 && "$password" == *[A-Z]* && "$password" == *[a-z]* && "$password" == *[0-9]* ]]; do
    raw="$(openssl rand -base64 96)"
    raw="${raw//[^A-Za-z0-9]/}"
    password="${raw:0:32}"
  done
  printf '%s' "$password"
}

# write_file PATH MODE OWNER: standard input, complete or not at all.
write_file() {
  local temporary
  temporary="$(mktemp "$1.new-XXXXXX")"
  cat > "$temporary"
  chown "$3" "$temporary"
  chmod "$2" "$temporary"
  mv -f "$temporary" "$1"
}

# ---- Packages ----

is_installed() { [[ "$(dpkg-query -W -f='${Status}' "$1" 2>/dev/null)" == "install ok installed" ]]; }

# A new server is still busy with its own first updates, which hold dpkg's lock.
APT_WAIT=(-o DPkg::Lock::Timeout=600)
APT_UPDATED=0
refresh_packages() {
  local tries
  ((APT_UPDATED)) && return 0
  dpkg --configure -a || true # an installation that was cut off earlier; says so when the lock is taken
  # The lock of the package lists has no waiting time of its own.
  for ((tries = 1; tries <= 10; tries++)); do
    if apt-get update "${APT_WAIT[@]}"; then
      APT_UPDATED=1
      return 0
    fi
    say "Paket listeleri alınamadı ($tries/10); sunucunun kendi güncellemesi sürüyor olabilir, 30 saniye bekleniyor..."
    sleep 30
  done
  die "Paket listeleri alınamadı. İnternet bağlantısını denetleyip aynı komutu yeniden çalıştırın."
}

install_missing() {
  local package missing=()
  for package in "$@"; do is_installed "$package" || missing+=("$package"); done
  ((${#missing[@]})) || return 0
  refresh_packages
  say "Kuruluyor: ${missing[*]}"
  DEBIAN_FRONTEND=noninteractive apt-get install -y "${APT_WAIT[@]}" "${missing[@]}"
}

# add_repository NAME KEY_URL KEYRING LIST_URL
add_repository() {
  local list="$APT_DIR/sources.list.d/$1.list"
  if [[ -s "$list" && -s "$KEYRING_DIR/$3" ]]; then return 0; fi
  curl -fsSL "$2" | gpg --batch --yes --dearmor -o "$KEYRING_DIR/$3"
  curl -fsSL "$4" -o "$list"
  chmod 644 "$KEYRING_DIR/$3" "$list"
  APT_UPDATED=0
}

check_server() {
  local id version memory
  require_root
  id="$(env_value "$ROOT_DIR/etc/os-release" ID)" || id=""
  version="$(env_value "$ROOT_DIR/etc/os-release" VERSION_ID)" || version=""
  [[ "$id" == ubuntu && "$version" == 24.04 ]] || die "Bu betik Ubuntu 24.04 içindir; burada: $id $version"
  [[ "$(dpkg --print-architecture)" == amd64 ]] || die "SQL Server yalnız x64 (amd64) işlemcide çalışır."
  memory="$(awk '/^MemTotal:/ { print int($2 / 1024) }' "$ROOT_DIR/proc/meminfo")"
  ((memory >= 3500)) || die "En az 4 GB bellek gerekir; burada $memory MB var."
  # SQL Server needs 2 GB to start; on 4 GB the other half is for the application, Caddy and Ubuntu.
  # https://learn.microsoft.com/en-us/sql/linux/install-upgrade/setup#system
  if ((memory < 6000)); then SQL_MEMORY_MB=2048; else SQL_MEMORY_MB=3072; fi
  if [[ "${TERM:-}" != tmux* && "${TERM:-}" != screen* ]]; then
    say "ÖNERİ: bağlantı koparsa kurulum yarıda kalır. Ctrl-C ile çıkıp önce tmux yazın, aynı komutu onun içinde çalıştırın;"
    say "koparsa yeniden bağlanıp tmux attach yazınca kaldığı yerden görünür."
  fi
}

install_base() {
  step "Temel paketler"
  # age and rclone come from Ubuntu itself.
  install_missing ca-certificates curl gnupg openssl ufw unattended-upgrades age rclone
}

# ---- Firewall and SSH ----

# Every port SSH may be reached on now. On 24.04 ssh.socket listens, not sshd, and an override can give it a port
# that sshd's settings do not name: https://bugs.launchpad.net/ubuntu/+source/openssh/+bug/2069041
# The ports of the connections that are open now make it certain; those of tunnels are left out.
ssh_ports() {
  mkdir -p "$ROOT_DIR/run/sshd" # sshd -T needs it, and it is missing until the first connection of a boot
  {
    sshd -T | awk '$1 == "port" { print $2 }'
    if systemctl is-active --quiet ssh.socket; then
      { systemctl show -p Listen ssh.socket | grep -oE ':[0-9]+ \(Stream\)' || true; } | tr -dc '0-9\n'
    fi
    grep -Fxf <(ss -Hltn | awk '{ sub(/.*:/, "", $4); print $4 }') \
      <(ss -Htnp state established | awk '/"sshd/ && $4 !~ /^(127\.|\[::1\]|\[::ffff:127\.)/ { sub(/.*:/, "", $3); print $3 }') || true
  } | sort -un
}

# One rule a line, in ufw's own spelling: 'ufw allow 22/tcp comment ...' for everybody, and
# 'ufw allow from ADDRESS to any port 22 proto tcp comment ...' for one address.
# https://sources.debian.org/src/ufw/0.36.2-9/src/parser.py (get_command)
firewall_rules() { ufw show added; }

ssh_addresses() { # port -> the addresses that have a rule of their own
  firewall_rules | sed -nE "s/^ufw allow from ([0-9.]+) to any port $1 proto tcp.*$/\1/p"
}

# Lists of addresses are held with a space between them.
unique() { # address...: each once, in the order given
  local address list=""
  for address in "$@"; do
    if [[ " $list " != *" $address "* ]]; then list+="${list:+ }$address"; fi
  done
  printf '%s' "$list"
}

for_reader() { printf '%s' "${1// /, }"; } # list

ssh_known_addresses() { # the addresses that have a rule on any of the SSH ports
  local port
  # shellcheck disable=SC2046
  unique $(for port in $SSH_PORTS; do ssh_addresses "$port"; done)
}

ssh_open_rules() { # port -> the rules that let everybody in, without 'ufw' and the comment
  local names="$1(/tcp)?"
  if [[ "$1" == 22 ]]; then names+="|ssh|OpenSSH"; fi
  firewall_rules | sed -nE "s/ comment '.*'\$//; s/^ufw ((allow|limit) .*)\$/\1/p" \
    | { grep -v ' from ' || true; } | { grep -E "[ ,]($names)([ ,]|\$)" || true; }
}

# Whether the owner's present SSH connection comes from one of these addresses.
connected_from() { # address...
  local port
  for port in $SSH_PORTS; do
    if ss -Htn state established "( sport = :$port )" | awk '{ print $4 }' \
      | sed -E 's/^\[?(::ffff:)?([0-9.]+)\]?:[0-9]+$/\2/' | grep -Fxf <(printf '%s\n' "$@") > /dev/null; then return 0; fi
  done
  return 1
}

# The way back from a lock-out is the provider's console, and that asks for a user name and a password. Before
# SSH is narrowed there must be an account with a password, and the owner must have tried it there once.
# https://manpages.debian.org/bookworm/passwd/passwd.1.en.html (-S: P is a usable password)
CONSOLE=""
console_is_ready() {
  local user account="" reply
  if [[ -z "$CONSOLE" ]]; then
    CONSOLE=no
    for user in "${SUDO_USER:-root}" root; do
      if [[ "$(passwd -S "$user" 2>/dev/null | awk '{ print $2 }')" == P ]]; then
        account="$user"
        break
      fi
    done
    if [[ -z "$account" ]]; then
      warn "Hiçbir hesabın parolası yok; SSH'ye giremezseniz sağlayıcının konsolundan da giremezsiniz."
      note "KONSOL PAROLASI YOK, bu yüzden SSH daraltılmadı. Önce: sudo passwd ${SUDO_USER:-root} ; sonra sağlayıcının panelindeki konsoldan bu parolayla bir kez girin ve bu betiği yeniden çalıştırın."
      return 1
    fi
    say "Sıradaki adım SSH'yi daraltır. Giremez olursanız tek yol sağlayıcının panelindeki konsoldur (VNC); orada kullanıcı adı ve PAROLA sorulur."
    say "O konsoldan $account kullanıcısı ve parolasıyla girmeyi denediyseniz DENEDİM yazın; denemediyseniz Enter (SSH olduğu gibi kalır):"
    IFS= read -r reply || reply=""
    case "$reply" in
      DENEDİM | DENEDIM | denedim) CONSOLE=yes ;;
      *) note "KONSOL DENENMEDİ, bu yüzden SSH daraltılmadı. Sağlayıcının panelindeki konsoldan $account ve parolasıyla bir kez girin, sonra bu betiği yeniden çalıştırın." ;;
    esac
  fi
  [[ "$CONSOLE" == yes ]]
}

allow_ssh_from() { # port address...: a rule for each that has none on this port
  local port="$1" address existing
  existing="$(ssh_addresses "$port" | paste -sd ' ')"
  for address in "${@:2}"; do
    if [[ " $existing " != *" $address "* ]]; then
      ufw allow proto tcp from "$address" to any port "$port" comment 'SSH isyeri'
      say "SSH izni eklendi: $address (kapı $port)"
    fi
  done
}

SSH_ALLOWED="" # the addresses given now and those that have a rule already
RESTRICTION_CONFIRMED=0
restrict_ssh() { # port
  local port="$1" existing open rule reply addresses
  # Without a new address: a restriction that was cut off half way is finished with the addresses it has.
  [[ -n "$SSH_ALLOWED" ]] || return 0
  addresses="$(for_reader "$SSH_ALLOWED")"
  existing="$(ssh_addresses "$port" | paste -sd ' ')"
  open="$(ssh_open_rules "$port")"
  if [[ -n "$existing" && -z "$open" ]]; then
    # One more address locks nobody out, so nothing is asked.
    # shellcheck disable=SC2086
    allow_ssh_from "$port" $SSH_ALLOWED
    say "SSH zaten daraltılmış; yalnız şu adreslere açık: $addresses"
    return 0
  fi
  if [[ -n "$existing" ]]; then
    warn "SSH için şu adreslere özel kural var: $(for_reader "$existing"). Ama HERKESE AÇAN bir kural da duruyor: ${open//$'\n'/, }"
  fi
  if ! console_is_ready; then
    note "SSH bütün adreslere açık kaldı."
    return 0
  fi
  # shellcheck disable=SC2086
  if ((!RESTRICTION_CONFIRMED)) && ! connected_from $SSH_ALLOWED; then
    warn "Şu anki SSH bağlantınız şu adreslerin hiçbirinden gelmiyor: $addresses. Kısıtlarsanız bu yerden yeniden bağlanamazsınız."
    say "Yine de SSH'yi yalnız bu adreslere açmak için KISITLA yazın; atlamak için Enter:"
    IFS= read -r reply || reply=""
    if [[ "$reply" != KISITLA ]]; then
      note "SSH bütün adreslere açık kaldı. İşyerlerinizin ya da deponuzun birinden bağlanınca bu betiği yeniden çalıştırın."
      return 0
    fi
  fi
  RESTRICTION_CONFIRMED=1
  # Every address has its rule before the one for everybody goes.
  # shellcheck disable=SC2086
  allow_ssh_from "$port" $SSH_ALLOWED
  while IFS= read -r rule; do
    if [[ "$rule" =~ ^(allow|limit)\ ($port|$port/tcp|ssh|OpenSSH)$ ]]; then
      ufw delete "${BASH_REMATCH[1]}" "${BASH_REMATCH[2]}"
    fi
  done <<< "$open"
  open="$(ssh_open_rules "$port")"
  if [[ -n "$open" ]]; then
    warn "SSH'yi herkese açan başka bir kural daha var: ${open//$'\n'/, }"
    note "SSH HÂLÂ HERKESE AÇIK (${open//$'\n'/, }). Numarasını bulup silin: sudo ufw status numbered ; sudo ufw delete NUMARA"
  else
    say "SSH artık yalnız şu adreslere açık: $addresses"
  fi
}

# What the owner should know at the end: who may come in, and the addresses that were not given this time.
report_ssh_addresses() {
  local port address commands open=""
  [[ -n "$SSH_ALLOWED" ]] || return 0
  for port in $SSH_PORTS; do open+="$(ssh_open_rules "$port")"; done
  if [[ -z "$open" ]]; then
    note "SSH yalnız şu adreslere açık: $(for_reader "$SSH_ALLOWED"). Yeni bir işyeri eklemek için bu betiği yeniden çalıştırın."
  fi
  [[ -n "$WORK_IP" ]] || return 0
  for address in $SSH_ALLOWED; do
    if [[ " $WORK_IP " == *" $address "* ]]; then continue; fi
    commands=""
    for port in $SSH_PORTS; do
      if ssh_addresses "$port" | grep -Fx "$address" > /dev/null; then
        commands+="${commands:+ ; }sudo ufw delete allow proto tcp from $address to any port $port"
      fi
    done
    note "Bu kez yazmadığınız $address adresinin SSH izni duruyor; kendiliğinden silinmez. Hâlâ kullanıyorsanız dokunmayın. Artık kullanmıyorsanız: $commands"
  done
}

configure_firewall() {
  local port
  step "Güvenlik duvarı"
  # shellcheck disable=SC2046,SC2086
  SSH_ALLOWED="$(unique $(ssh_known_addresses) $WORK_IP)"
  if [[ "$SSH_PORTS" == *$'\n'* ]]; then warn "SSH birden çok kapıda (port) görünüyor, hepsi açılıyor: ${SSH_PORTS//$'\n'/, }"; fi
  # https://manpages.debian.org/bookworm/ufw/ufw.8.en.html
  # Enabling can cut SSH off, so its rule comes first.
  for port in $SSH_PORTS; do
    if [[ -z "$(ssh_addresses "$port")" ]]; then ufw allow "$port/tcp" comment 'SSH'; fi
  done
  ufw allow 80/tcp comment 'Caddy http'
  ufw allow 443/tcp comment 'Caddy https'
  ufw default deny incoming
  ufw default allow outgoing
  if ! ufw status | grep '^Status: active' > /dev/null; then ufw --force enable; fi
  if firewall_rules | grep -E '(^|[^0-9])1433([^0-9]|$)' > /dev/null; then
    warn "Güvenlik duvarında 1433 (SQL Server) için bir kural var. Kaldırın: sudo ufw status numbered"
  fi

  for port in $SSH_PORTS; do restrict_ssh "$port"; done
  report_ssh_addresses
}

# Password sign-in is switched off only when a key is known to WORK for this person: it is in the file and
# sshd has already accepted one for this user. A key that is only in the file may be mistyped or lost.
configure_ssh() {
  local user="${SUDO_USER:-root}" home keys
  step "SSH: yalnız anahtarla giriş"
  if [[ -e "$SSHD_DROP_IN" ]] && sshd -T | grep -x 'passwordauthentication no' > /dev/null; then
    say "Parolayla giriş zaten kapalı."
    return 0
  fi
  home="$(getent passwd "$user" | cut -d: -f6)"
  keys="$ROOT_DIR$home/.ssh/authorized_keys"
  if [[ ! -s "$keys" ]] || ! ssh-keygen -l -f "$keys" > /dev/null 2>&1; then
    warn "$user kullanıcısının SSH anahtarı yok. Parolayla giriş AÇIK bırakıldı."
    note "SSH ANAHTARI EKSİK. Windows'ta Git Bash ile: ssh-keygen -t ed25519 ; ssh-copy-id $user@sunucu ; yeni pencerede anahtarla girin ve bu betiği yeniden çalıştırın."
    return 0
  fi
  if ! journalctl -t sshd --no-pager -o cat 2>/dev/null | grep "^Accepted publickey for $user from " > /dev/null; then
    warn "Anahtar dosyada var ama onunla hiç giriş yapılmamış. Parolayla giriş AÇIK bırakıldı."
    note "SSH ANAHTARI DENENMEDİ. Yeni bir pencerede anahtarla bağlanın (parola sormamalı) ve bu betiği yeniden çalıştırın."
    return 0
  fi
  if ! console_is_ready; then
    warn "Parolayla giriş AÇIK bırakıldı."
    return 0
  fi
  # sshd takes the first value it reads. The name sorts before 50-cloud-init.conf, which providers use to
  # switch passwords on. https://ubuntu.com/server/docs/how-to/security/openssh-server/
  write_file "$SSHD_DROP_IN" 644 root:root <<'EOF'
# Written by server-setup.sh (otomasyon): SSH with keys only.
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin prohibit-password
EOF
  if ! sshd -t; then
    rm -f "$SSHD_DROP_IN"
    die "SSH ayarı geçersiz çıktı ve geri alındı; parolayla giriş açık."
  fi
  systemctl try-restart ssh.service
  if sshd -T | grep -x 'passwordauthentication no' > /dev/null; then
    say "Parolayla giriş kapatıldı."
  else
    warn "Parolayla giriş hâlâ açık görünüyor: sudo sshd -T | grep passwordauthentication"
  fi
  note "BU PENCEREYİ KAPATMADAN yeni bir pencerede SSH ile girebildiğinizi deneyin. Giremezseniz: sudo rm /etc/ssh/sshd_config.d/10-otomasyon.conf ; sudo systemctl restart ssh"
}

# ---- .NET ----

runtime_version() {
  { dotnet --list-runtimes 2>/dev/null || true; } | awk '$1 == "Microsoft.AspNetCore.App" && $2 ~ /^10\.0\./ { print $2 }' | sort -V | tail -n 1
}

runtime_is_new_enough() {
  local version
  version="$(runtime_version)"
  # -C: succeeds when the two lines are already in order.
  [[ -n "$version" ]] && printf '%s\n%s\n' "$MINIMUM_RUNTIME" "$version" | sort -V -C
}

install_runtime() {
  step ".NET"
  # On 24.04 .NET comes from Ubuntu's own feed. Microsoft's feed, added below for SQL Server, must not give
  # any .NET package, or the two get mixed up.
  # https://learn.microsoft.com/en-us/dotnet/core/install/linux-ubuntu-install?pivots=os-linux-ubuntu-2404
  # https://learn.microsoft.com/en-us/dotnet/core/install/linux-package-mixup?pivots=os-linux-ubuntu
  write_file "$APT_DIR/preferences.d/otomasyon-dotnet" 644 root:root <<'EOF'
Package: dotnet* aspnet* netstandard*
Pin: origin "packages.microsoft.com"
Pin-Priority: -10
EOF
  if ! runtime_is_new_enough; then
    refresh_packages
    DEBIAN_FRONTEND=noninteractive apt-get install -y "${APT_WAIT[@]}" aspnetcore-runtime-10.0
  fi
  runtime_is_new_enough \
    || die "ASP.NET Core $MINIMUM_RUNTIME ya da yenisi gerekli; bulunan: $(runtime_version). Bir gün sonra yeniden deneyin."
  say "ASP.NET Core $(runtime_version)"
}

# ---- SQL Server ----

mssql_setting() { # section key
  [[ -r "$MSSQL_CONF" ]] || return 0
  awk -F= -v section="[$1]" -v key="$2" '
    /^\[/ { inside = ($0 == section); next }
    inside { name = $1; gsub(/[ \t]/, "", name); if (name == key) { value = $2; gsub(/^[ \t]+|[ \t\r]+$/, "", value); print value } }
  ' "$MSSQL_CONF"
}

accept_licence() {
  local reply
  say "SQL Server 2025 Express ücretsizdir ama Microsoft'un lisans koşullarına bağlıdır."
  say "Koşullar:"
  say "  SQL Server                 : https://go.microsoft.com/fwlink/?LinkId=746388"
  say "  Bütün SQL Server lisansları: https://www.microsoft.com/licensing/docs/view/SQL-Server"
  say "  Komut satırı araçları ve ODBC sürücüsü de Microsoft lisansıyla gelir; metinleri kurulumdan sonra"
  say "  /usr/share/doc/mssql-tools18 ve /usr/share/doc/msodbcsql18 altındadır."
  say "Express sürümünde Microsoft'a kullanım bilgisi gönderimi kapatılamaz."
  say "Okuduysanız ve kabul ediyorsanız KABUL EDİYORUM yazın:"
  IFS= read -r reply || reply=""
  case "$reply" in
    "KABUL EDİYORUM" | "KABUL EDIYORUM" | "kabul ediyorum") ;;
    *) die "Lisans kabul edilmedi; SQL Server kurulmadı." ;;
  esac
}

# Microsoft's setup makes master.mdf before it sets sa's password, so that file does not show that it finished;
# a mark written afterwards does. Without the mark, a sign-in that works is as good.
sql_setup_finished() {
  if [[ -e "$SQL_SETUP_DONE" ]]; then return 0; fi
  if [[ ! -f "$SQL_DATA_DIR/master.mdf" ]]; then return 1; fi
  say "SQL Server kurulumunun bittiği kayıtlı değil; deneniyor (iki dakika sürebilir)..."
  systemctl start mssql-server.service || true
  if wait_for_sql; then
    : > "$SQL_SETUP_DONE"
    return 0
  fi
  if compgen -G "$SQL_DATA_DIR/$DATABASE*.mdf" > /dev/null; then
    die "SQL Server'a girilemiyor ama $DATABASE veritabanının dosyası var; kurulum yinelenmedi. Bakın: sudo journalctl -u mssql-server -n 50"
  fi
  say "Önceki kurulum yarıda kalmış; yineleniyor."
  return 1
}

install_sql_server() {
  local changed=0 addresses needs_setup=0
  step "SQL Server 2025 Express"
  # https://learn.microsoft.com/en-us/sql/linux/install-upgrade/quickstart-install-ubuntu?view=sql-server-ver17
  if [[ -e "$SQL_SETUP_DONE" || -f "$SQL_DATA_DIR/master.mdf" ]] && [[ ! -s "$SA_PASSWORD_FILE" ]]; then
    die "SQL Server kurulu ama $SA_PASSWORD_FILE yok. Betik sa parolasını değiştirmez; dosyayı bildiğiniz parolayla oluşturun."
  fi
  if ! sql_setup_finished; then
    needs_setup=1
    accept_licence
  fi
  if ! is_installed mssql-server || ! is_installed mssql-tools18; then
    add_repository mssql-server-2025 https://packages.microsoft.com/keys/microsoft.asc microsoft-prod.gpg \
      https://packages.microsoft.com/config/ubuntu/24.04/mssql-server-2025.list
    add_repository mssql-release https://packages.microsoft.com/keys/microsoft.asc microsoft-prod.gpg \
      https://packages.microsoft.com/config/ubuntu/24.04/prod.list
    install_missing mssql-server
    # The tools' package asks for its licence too; it was accepted above.
    # https://learn.microsoft.com/en-us/sql/linux/install-upgrade/setup-tools?view=sql-server-ver17
    ACCEPT_EULA=Y install_missing mssql-tools18 unixodbc-dev
  fi

  if [[ ! -s "$SA_PASSWORD_FILE" ]]; then new_password | write_file "$SA_PASSWORD_FILE" 600 root:root; fi
  if ((needs_setup)); then
    # A setup that was cut off is repeated with the service stopped:
    # https://learn.microsoft.com/en-us/sql/linux/sql-server-linux-troubleshooting-guide (sa password must be reset)
    systemctl stop mssql-server.service 2>/dev/null || true
    # The settings go in through the environment, so that the password is not on a command line and SQL Server
    # never listens on a public address, not even once.
    # https://learn.microsoft.com/en-us/sql/linux/configure/environment-variables?view=sql-server-ver17
    (
      MSSQL_SA_PASSWORD="$(cat "$SA_PASSWORD_FILE")"
      export MSSQL_SA_PASSWORD ACCEPT_EULA=Y MSSQL_PID=Express MSSQL_COLLATION="$COLLATION" \
        MSSQL_IP_ADDRESS=127.0.0.1 MSSQL_MEMORY_LIMIT_MB="$SQL_MEMORY_MB"
      "$MSSQL_CONF_TOOL" -n setup
    )
    : > "$SQL_SETUP_DONE"
  fi

  # https://learn.microsoft.com/en-us/sql/linux/configure/mssql-conf?view=sql-server-ver17
  if [[ "$(mssql_setting network ipaddress)" != 127.0.0.1 ]]; then
    "$MSSQL_CONF_TOOL" set network.ipaddress 127.0.0.1
    changed=1
  fi
  if [[ -z "$(mssql_setting memory memorylimitmb)" ]]; then
    "$MSSQL_CONF_TOOL" set memory.memorylimitmb "$SQL_MEMORY_MB"
    changed=1
  fi
  if ((changed)); then systemctl restart mssql-server.service; fi
  systemctl enable --now mssql-server.service
  mkdir -p "$SQL_BACKUP_DIR"
  chown mssql:mssql "$SQL_BACKUP_DIR"
  chmod 700 "$SQL_BACKUP_DIR"

  wait_for_sql || die "SQL Server yanıt vermiyor: sudo journalctl -u mssql-server -n 50"
  addresses="$(ss -Hltn 'sport = :1433' | awk '{ print $4 }' | grep -vE '^(127\.0\.0\.1|\[::1\]):' || true)"
  [[ -z "$addresses" ]] || die "SQL Server dışarıya da açık dinliyor: $addresses"

  # The buffer pool must stay below the limit of the whole process.
  # https://learn.microsoft.com/en-us/sql/linux/configure/performance-best-practices-sql-server-memory
  run_sql master <<SQL
IF (SELECT CONVERT(int, value) FROM sys.configurations WHERE name = N'max server memory (MB)') > $((SQL_MEMORY_MB - 512))
BEGIN
  EXEC sys.sp_configure N'show advanced options', 1;
  RECONFIGURE;
  EXEC sys.sp_configure N'max server memory (MB)', $((SQL_MEMORY_MB - 512));
  RECONFIGURE;
END;
SQL
}

set_database_options() {
  # Simple recovery: with a nightly full backup and no log backups, the log would grow for ever otherwise.
  run_sql master <<SQL
ALTER DATABASE [$DATABASE] SET RECOVERY SIMPLE;
ALTER DATABASE [$DATABASE] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
ALTER DATABASE [$DATABASE] SET ALLOW_SNAPSHOT_ISOLATION ON;
SQL
}

create_database() {
  local state password
  step "Veritabanı"
  state="$(run_sql master <<< "SELECT CONVERT(nvarchar(128), DATABASEPROPERTYEX(N'$DATABASE', 'Collation')), is_read_committed_snapshot_on, snapshot_isolation_state, recovery_model_desc FROM sys.databases WHERE name = N'$DATABASE';")"
  state="${state//[[:space:]]/}"
  if [[ -z "$state" ]]; then
    run_sql master <<< "CREATE DATABASE [$DATABASE] COLLATE $COLLATION;"
    set_database_options
    say "Veritabanı oluşturuldu: $DATABASE"
  elif [[ "$state" == "$COLLATION|1|1|SIMPLE" ]]; then
    say "Veritabanı zaten var; dokunulmadı."
  elif [[ "$state" != "$COLLATION|"* ]]; then
    die "$DATABASE veritabanının harmanlaması (collation) farklı: ${state%%|*}. Beklenen: $COLLATION"
  elif [[ ! -L "$CURRENT_LINK" ]]; then
    # An earlier run was cut off between the two; without a release nobody is connected.
    set_database_options
    say "Veritabanının eksik kalan ayarları tamamlandı."
  else
    warn "$DATABASE veritabanının ayarları beklenenden farklı ($state). Uygulama kapalıyken düzeltilmeli; betik canlı veritabanında bağlantı kesmez."
    note "Uygulama durdurulmuşken SSMS'te: ALTER DATABASE [$DATABASE] SET RECOVERY SIMPLE; ALTER DATABASE [$DATABASE] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE; ALTER DATABASE [$DATABASE] SET ALLOW_SNAPSHOT_ISOLATION ON;"
  fi

  # The settings file is the only place that knows the application's password, so the login follows it.
  password="$(env_value "$APP_ENV" ConnectionStrings__Otomasyon | tr ';' '\n' | sed -nE 's/^Password=//p')"
  [[ "$password" =~ ^[A-Za-z0-9]{16,}$ ]] || {
    warn "$APP_ENV içindeki veritabanı parolası elle değiştirilmiş; oturum açma kaydına dokunulmadı."
    return 0
  }
  run_sql master <<SQL
IF SUSER_ID(N'$APP_LOGIN') IS NULL
  CREATE LOGIN [$APP_LOGIN] WITH PASSWORD = N'$password', DEFAULT_DATABASE = [$DATABASE], CHECK_POLICY = ON;
ELSE IF PWDCOMPARE(N'$password', CONVERT(varbinary(256), LOGINPROPERTY(N'$APP_LOGIN', 'PasswordHash'))) = 0
  ALTER LOGIN [$APP_LOGIN] WITH PASSWORD = N'$password';
SQL
  run_sql "$DATABASE" <<SQL
IF USER_ID(N'$APP_LOGIN') IS NULL CREATE USER [$APP_LOGIN] FOR LOGIN [$APP_LOGIN];
IF IS_ROLEMEMBER(N'db_owner', N'$APP_LOGIN') = 0 ALTER ROLE db_owner ADD MEMBER [$APP_LOGIN];
SQL
}

# ---- Settings ----

create_folders() {
  if ! getent passwd "$SERVICE_USER" > /dev/null; then
    useradd --system --user-group --home-dir /var/lib/otomasyon --no-create-home --shell /usr/sbin/nologin "$SERVICE_USER"
  fi
  mkdir -p "$ETC_DIR" "$RELEASES_DIR" "$KEYS_DIR" "$BACKUP_DIR"
  chown "root:$SERVICE_USER" "$ETC_DIR"
  chmod 750 "$ETC_DIR"
  chown root:root "$APP_DIR" "$RELEASES_DIR" "$BACKUP_DIR"
  chmod 755 "$APP_DIR" "$RELEASES_DIR"
  chmod 700 "$BACKUP_DIR"
  chown "$SERVICE_USER:$SERVICE_USER" "$STATE_DIR" "$KEYS_DIR"
  chmod 750 "$STATE_DIR" "$KEYS_DIR"
}

# Any number of addresses with spaces or commas between them, from the settings file or else asked. Also asked
# when SSH is restricted already, so that a new shop can be added.
ask_work_addresses() {
  local value="" known port address valid refused=0 given open=0
  local question="İşyerlerinin ve deponun sabit IP adresleri, aralarında boşlukla (yoksa boş bırakın; SSH yalnız anahtarla açık kalır):"
  WORK_IP=""
  known="$(ssh_known_addresses)"
  if [[ -n "$SETTINGS" ]]; then value="$(env_value "$SETTINGS" WORK_IP)" || value=""; fi
  if [[ -n "$known" ]]; then
    question="Eklenecek yeni sabit IP adresleri, aralarında boşlukla (Enter: yukarıdaki adresler aynen kalır):"
    say "SSH izni olan adresler: $(for_reader "$known")"
    for port in $SSH_PORTS; do
      if [[ -z "$(ssh_addresses "$port")" || -n "$(ssh_open_rules "$port")" ]]; then open=1; fi
    done
    if ((open)); then
      say "DİKKAT: Daraltma tamamlanmamış, SSH hâlâ her adrese açık. Bu adımda izinli adreslere daraltılacak; yukarıda eksik adres varsa şimdi yazın."
    fi
  fi
  while :; do
    IFS=$' \t\r' read -ra given <<< "${value//,/ }"
    if ((${#given[@]})); then
      valid=1
      for address in "${given[@]}"; do
        if [[ ! "$address" =~ $IPV4_PATTERN ]]; then
          warn "Geçersiz IP adresi: $address (listenin tamamını yeniden yazın)"
          valid=0
          refused=1
        fi
      done
      if ((valid)); then
        WORK_IP="$(unique "${given[@]}")"
        return 0
      fi
    fi
    printf '%s ' "$question"
    if ! IFS= read -r value; then
      # Nobody answers: what is there stays, but an address that was refused is not passed over.
      if [[ -n "$known" ]] && ((!refused)); then return 0; fi
      die "Yanıt okunamadı (WORK_IP)."
    fi
    if [[ -z "${value//[[:space:],]/}" ]]; then return 0; fi
  done
}

ask_settings() {
  step "Bilgiler"
  if [[ -e "$APP_ENV" ]]; then
    DOMAIN="$(site_domain)" || die "$APP_ENV içinde AllowedHosts yok."
    say "Ayar dosyası zaten var, değiştirilmeyecek: $APP_ENV ($DOMAIN)"
  else
    answer DOMAIN DOMAIN "Sitenin adresi (ör. stok.firma.com.tr):" "$DOMAIN_PATTERN"
    answer COMPANY_NAME COMPANY_NAME "Firma adı (teslim fişinde basılır, sonradan Firma Bilgileri ekranında değişir):" "$SAFE_TEXT"
    answer ADMIN_USER ADMIN_USER "İlk yöneticinin kullanıcı adı:" '^[A-Za-z0-9._-]{3,50}$'
    answer ADMIN_FULL_NAME ADMIN_FULL_NAME "İlk yöneticinin adı soyadı:" "$SAFE_TEXT"
  fi
  ask_work_addresses
}

write_settings() {
  local sql_password admin_password
  step "Ayar dosyası"
  if [[ -e "$APP_ENV" ]]; then
    say "Var olan ayar dosyasına dokunulmadı."
    return 0
  fi
  sql_password="$(new_password)"
  admin_password="$(new_password)"
  admin_password="${admin_password:0:15}1a" # still has the digit and the small letter the application asks for
  write_file "$FIRST_SIGN_IN_FILE" 600 root:root <<EOF
Adres         : https://$DOMAIN
Kullanıcı adı : $ADMIN_USER
Parola        : $admin_password

İlk girişten sonra parolayı uygulamadan değiştirin ve bu dosyayı silin:
sudo rm /root/otomasyon-ilk-giris.txt
EOF
  # Read by systemd and by otomasyon-admin. Bootstrap__Admin__* leave the file after the first start.
  write_file "$APP_ENV" 640 "root:$SERVICE_USER" <<EOF
ASPNETCORE_ENVIRONMENT="Production"
ConnectionStrings__Otomasyon="Server=127.0.0.1,1433;Database=$DATABASE;User ID=$APP_LOGIN;Password=$sql_password;Encrypt=True;TrustServerCertificate=True"
Site__Origin="https://$DOMAIN"
AllowedHosts="$DOMAIN"
DataProtection__KeysPath="/var/lib/otomasyon/keys"
Organization__CompanyName="$COMPANY_NAME"
Bootstrap__Admin__UserName="$ADMIN_USER"
Bootstrap__Admin__Password="$admin_password"
Bootstrap__Admin__FullName="$ADMIN_FULL_NAME"
EOF
  say "Yazıldı: $APP_ENV"
  note "İlk yöneticinin parolası: sudo cat /root/otomasyon-ilk-giris.txt"
}

is_recipient() { [[ "$1" =~ ^age1[a-z0-9]+$ ]] && age -r "$1" < /dev/null > /dev/null 2>&1; }

# The pair is made in memory: the private half is shown once and written nowhere on this server.
make_backup_key() {
  local pair secret typed tries
  pair="$(age-keygen 2>/dev/null)"
  secret="$(grep '^AGE-SECRET-KEY-' <<< "$pair")"
  RECIPIENT="$(sed -nE 's/^# public key: (age1[a-z0-9]+)$/\1/p' <<< "$pair")"
  is_recipient "$RECIPIENT" || die "Yedek anahtarı oluşturulamadı."
  say ""
  say "YEDEĞİN ÖZEL ANAHTARI. Yalnız bir kez gösterilir ve bu sunucuda saklanmaz:"
  say ""
  say "  $secret"
  say ""
  say "Parola yöneticinize ve bir kağıda yazın. Bu anahtar olmadan hiçbir yedek AÇILAMAZ."
  for tries in 1 2 3; do
    printf 'Kaydettiğinizi göstermek için anahtarın son 6 karakterini yazın: '
    IFS= read -r typed || typed=""
    if [[ "${typed^^}" == "${secret: -6}" ]]; then return 0; fi
    warn "Tutmadı ($tries/3)."
  done
  die "Özel anahtarın kaydedildiği doğrulanmadı. Betiği yeniden çalıştırın; yeni bir anahtar üretilir."
}

write_backup_settings() {
  local existing
  step "Yedek ayarları"
  if [[ -e "$BACKUP_ENV" ]]; then
    existing="$(env_value "$BACKUP_ENV" BACKUP_AGE_RECIPIENT)" || existing=""
    [[ -n "$existing" ]] || die "$BACKUP_ENV var ama BACKUP_AGE_RECIPIENT boş. Açık anahtarı yazın ya da dosyayı silip betiği yeniden çalıştırın."
    say "Var olan yedek ayarlarına dokunulmadı."
  else
    RECIPIENT=""
    if [[ -n "$SETTINGS" ]]; then RECIPIENT="$(env_value "$SETTINGS" BACKUP_AGE_RECIPIENT)" || RECIPIENT=""; fi
    if [[ -z "$RECIPIENT" ]]; then
      say "Yedekler açık anahtarla şifrelenir; açacak özel anahtar yalnız sizde durur."
      printf 'Hazır bir açık anahtarınız varsa yazın (age1...); yoksa Enter, şimdi üretilir: '
      IFS= read -r RECIPIENT || RECIPIENT=""
    fi
    if [[ -z "$RECIPIENT" ]]; then make_backup_key; fi
    is_recipient "$RECIPIENT" || die "Geçersiz açık anahtar: $RECIPIENT"
    write_file "$BACKUP_ENV" 600 root:root <<EOF
# Public key of the backups. The private half is with the owner and never on this server.
BACKUP_AGE_RECIPIENT="$RECIPIENT"
# Where the copies off the server go, as name:folder of a remote made with:
#   sudo rclone config --config /etc/otomasyon/rclone.conf
BACKUP_REMOTE=""
# Days the copies are kept there and here.
BACKUP_REMOTE_DAYS="30"
BACKUP_LOCAL_DAYS="7"
# Optional: an address called after every copy that went off the server, of a service that warns when the call
# stays away.
BACKUP_PING_URL=""
EOF
  fi
  if [[ -z "$(env_value "$BACKUP_ENV" BACKUP_REMOTE || true)" ]]; then
    note "SUNUCU DIŞI YEDEK HEDEFİ YOK. Hedefi seçince: sudo rclone config --config /etc/otomasyon/rclone.conf ; sonra /etc/otomasyon/backup.env içinde BACKUP_REMOTE=\"ad:klasor\" ; deneyin: sudo otomasyon-backup"
  fi
  if [[ -z "$(env_value "$BACKUP_ENV" BACKUP_PING_URL || true)" ]]; then
    note "YEDEK ALARMI YOK. Yedek alınamazsa bunu yalnız sudo otomasyon-backup --status gösterir. Çağrı gelmeyince e-posta atan bir izleme servisinin adresini /etc/otomasyon/backup.env içinde BACKUP_PING_URL'ye yazın."
  fi
}

# ---- Caddy ----

install_caddy() {
  local temporary
  step "Caddy"
  # https://caddyserver.com/docs/install#debian-ubuntu-raspbian
  if ! is_installed caddy; then
    add_repository caddy-stable https://dl.cloudsmith.io/public/caddy/stable/gpg.key caddy-stable-archive-keyring.gpg \
      https://dl.cloudsmith.io/public/caddy/stable/debian.deb.txt
    install_missing caddy
  fi
  temporary="$(mktemp -d)"
  sed "s/__DOMAIN__/$DOMAIN/" "$HERE/server/Caddyfile" > "$temporary/Caddyfile"
  if cmp -s "$temporary/Caddyfile" "$CADDYFILE"; then
    say "Caddy ayarı güncel."
  else
    caddy validate --config "$temporary/Caddyfile" --adapter caddyfile > /dev/null
    if [[ -e "$CADDYFILE" ]]; then cp -p "$CADDYFILE" "$CADDYFILE.$(new_stamp).bak"; fi
    write_file "$CADDYFILE" 644 root:root < "$temporary/Caddyfile"
    # A reload cuts open live connections once; the screens reconnect by themselves.
    systemctl reload-or-restart caddy.service
    say "Caddy ayarı yazıldı: $DOMAIN"
  fi
  rm -rf "$temporary"
  systemctl enable --now caddy.service
  if ! getent ahostsv4 "$DOMAIN" > /dev/null; then
    note "$DOMAIN henüz bir adrese çözülmüyor. DNS'te A kaydını bu sunucunun IP adresine yönlendirin; sertifika ondan sonra kendiliğinden alınır."
  fi
}

# ---- Service, commands, timer ----

install_commands() {
  local unit changed=0
  step "Servis ve komutlar"
  if [[ "$HERE" != "$INSTALL_DIR" ]]; then
    mkdir -p "$INSTALL_DIR/lib" "$INSTALL_DIR/server" "$COMMAND_DIR"
    install -m 755 "$HERE/server-setup.sh" "$HERE/backup.sh" "$HERE/restore.sh" "$INSTALL_DIR/"
    install -m 644 "$HERE/lib/common.sh" "$INSTALL_DIR/lib/"
    install -m 755 "$HERE/server/release.sh" "$HERE/server/admin.sh" "$INSTALL_DIR/server/"
    install -m 644 "$HERE/server/Caddyfile" "$HERE/server/otomasyon.service" \
      "$HERE/server/otomasyon-backup.service" "$HERE/server/otomasyon-backup.timer" "$INSTALL_DIR/server/"
    chown -R root:root "$INSTALL_DIR"
  fi
  ln -sfn "$INSTALL_DIR/backup.sh" "$COMMAND_DIR/otomasyon-backup"
  ln -sfn "$INSTALL_DIR/restore.sh" "$COMMAND_DIR/otomasyon-restore"
  ln -sfn "$INSTALL_DIR/server/release.sh" "$COMMAND_DIR/otomasyon-release"
  ln -sfn "$INSTALL_DIR/server/admin.sh" "$COMMAND_DIR/otomasyon-admin"

  for unit in otomasyon.service otomasyon-backup.service otomasyon-backup.timer; do
    if ! cmp -s "$HERE/server/$unit" "$UNIT_DIR/$unit"; then
      write_file "$UNIT_DIR/$unit" 644 root:root < "$HERE/server/$unit"
      if [[ "$unit" == otomasyon.service ]]; then changed=1; fi
    fi
  done
  systemctl daemon-reload
  load_release_state
  if [[ -n "$HELD" ]]; then
    note "UYGULAMA BİLEREK DURDURULMUŞ: son yayın ya da geri yükleme tamamlanmadı. Yeniden yayınlayın: deploy/publish.sh"
  else
    systemctl enable otomasyon.service
  fi
  systemctl enable --now otomasyon-backup.timer
  if [[ ! -L "$CURRENT_LINK" ]]; then
    note "Henüz yayın yok. Windows'ta: deploy/publish.sh kullanici@sunucu"
  elif ((changed)); then
    note "Servis tanımı değişti; sakin bir anda: sudo systemctl restart otomasyon"
  fi
}

configure_updates() {
  step "Otomatik güvenlik güncellemeleri"
  # https://ubuntu.com/server/docs/how-to/software/automatic-updates/
  write_file "$APT_DIR/apt.conf.d/20auto-upgrades" 644 root:root <<'EOF'
APT::Periodic::Update-Package-Lists "1";
APT::Periodic::Unattended-Upgrade "1";
EOF
  # Added to Ubuntu's own list, not instead of it. Caddy faces the internet and has its own feed (its origin is
  # in https://dl.cloudsmith.io/public/caddy/stable/deb/debian/dists/any-version/Release). SQL Server is left
  # out: its updates are large and restart the database, so the owner chooses the moment.
  # https://github.com/mvo5/unattended-upgrades#setup
  # The restart is after the backup at 02:00 and the jobs at 03:00, and only when an update asks for one.
  write_file "$APT_DIR/apt.conf.d/52otomasyon-upgrades" 644 root:root <<'EOF'
Unattended-Upgrade::Origins-Pattern { "origin=cloudsmith/caddy/stable"; };
Unattended-Upgrade::Automatic-Reboot "true";
Unattended-Upgrade::Automatic-Reboot-Time "04:30";
EOF
  systemctl enable --now unattended-upgrades.service
}

set_time_zone() {
  step "Saat dilimi"
  if [[ "$(timedatectl show -p Timezone --value)" != Europe/Istanbul ]]; then
    timedatectl set-timezone Europe/Istanbul
  fi
  say "Europe/Istanbul"
}

print_summary() {
  local line
  say ""
  say "=============================================================="
  say "KURULUM TAMAM. Yapılacaklar:"
  for line in "${NOTES[@]}"; do say " - $line"; done
  say " - SQL Server güncellemesi elle yapılır (akşam): sudo apt-get update && sudo apt-get install mssql-server"
  say " - SSH ile giremez olursanız: sağlayıcının panelindeki konsoldan (VNC) kullanıcı adı ve parolayla girin; duvarı açmak için sudo ufw disable,"
  say "   parolayı açmak için sudo rm /etc/ssh/sshd_config.d/10-otomasyon.conf ve sudo systemctl restart ssh."
  say "Komutlar: otomasyon-backup [--status], otomasyon-restore, otomasyon-admin (hepsi sudo ile)"
}

check_server
install_base
SSH_PORTS="$(ssh_ports)"
[[ -n "$SSH_PORTS" ]] || die "SSH kapısı (port) bulunamadı; güvenlik duvarına dokunulmadı."
ask_settings
set_time_zone
configure_firewall
create_folders
write_backup_settings
write_settings
install_runtime
install_sql_server
create_database
install_caddy
install_commands
configure_updates
configure_ssh
print_summary
