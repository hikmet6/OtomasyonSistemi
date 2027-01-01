#!/bin/bash
# Plays the server's tools for run.sh. It is copied under the name of each tool and behaves by that name;
# files in $FAKE decide what succeeds. Every call is written to $FAKE/calls, every T-SQL text to $FAKE/sql.
set -uo pipefail

name="${0##*/}"
printf '%s %s\n' "$name" "$*" >> "$FAKE/calls"
root="$OTOMASYON_ROOT"
unit_running="$FAKE/running"

flag() { [[ -e "$FAKE/$1" ]]; }
option() { # LETTER args...: the value after that option
  local wanted="$1"
  shift
  while (($#)); do
    if [[ "$1" == "$wanted" ]]; then
      printf '%s' "${2:-}"
      return 0
    fi
    shift
  done
}
current() { basename "$(readlink "$root/opt/otomasyon/current" 2>/dev/null)" 2>/dev/null; }

case "$name" in
  id) if [[ "${1:-}" == -u ]]; then cat "$FAKE/uid" 2>/dev/null || echo 0; fi ;;
  chown | sync | sleep | logger) ;;
  setsid) shift; exec "$@" ;;
  passwd) if flag no-passwords; then echo "$2 L 2026-12-01 0 99999 7 -1"; else echo "$2 P 2026-12-01 0 99999 7 -1"; fi ;;
  date) # only the server's clock is played
    if [[ "$*" == +%s && -e "$FAKE/now" ]]; then cat "$FAKE/now"; else PATH="${PATH#*:}" date "$@"; fi
    ;;
  flock) if flag locked; then exit 1; fi ;;

  sqlcmd)
    text="$(cat "$(option -i "$@")")"
    printf -- '---- %s\n%s\n' "$(option -d "$@")" "$text" >> "$FAKE/sql"
    [[ -n "${SQLCMDPASSWORD:-}" ]] || { echo "no password" >&2; exit 1; }
    if flag sa-not-set; then echo "Login failed for user 'sa'" >&2; exit 1; fi
    if [[ "$text" == *"RESTORE DATABASE [Otomasyon] "* ]]; then
      if flag signal; then kill "-$(cat "$FAKE/signal")" "$PPID"; fi
      if flag fail-real-restore; then exit 1; fi
    fi
    case "$text" in
      *"BACKUP DATABASE"*)
        if flag fail-backup; then echo "BACKUP failed" >&2; exit 1; fi
        sed -nE "s/.*TO DISK = N'([^']+)'.*/\1/p" <<< "$text" | { IFS= read -r file; echo "backup data" > "$file"; }
        ;;
      *"RESTORE VERIFYONLY"*) if flag fail-verify; then exit 1; fi ;;
      *"RESTORE FILELISTONLY"*)
        size="$(cat "$FAKE/file-size" 2>/dev/null || echo 8388608)"
        printf 'Otomasyon|/var/opt/mssql/data/Otomasyon.mdf|D|PRIMARY|%s|1|1\nOtomasyon_log|/var/opt/mssql/data/Otomasyon_log.ldf|L|NULL|1|1|2\n' "$size"
        ;;
      *"RESTORE DATABASE"*)
        if flag fail-restore; then exit 1; fi
        sed -nE 's/^RESTORE DATABASE \[([^]]+)\].*/\1/p' <<< "$text" >> "$FAKE/databases"
        ;;
      *"DROP DATABASE"*)
        dropped="$(sed -nE 's/.*DROP DATABASE \[([^]]+)\].*/\1/p' <<< "$text")"
        grep -vx "$dropped" "$FAKE/databases" > "$FAKE/databases.new"
        mv "$FAKE/databases.new" "$FAKE/databases"
        ;;
      *"DBCC CHECKDB"*) if flag corrupt; then echo "8939 table error"; exit 1; fi ;;
      *"sys.database_files"*) cat "$FAKE/size" 2>/dev/null || echo 10 ;;
      *"@products bigint"*)
        if [[ "$(option -d "$@")" == *_Deneme_* && -e "$FAKE/trial-counts" ]]; then
          cat "$FAKE/trial-counts"
        else
          cat "$FAKE/counts"
        fi
        ;;
      *"__EFMigrationsHistory"*) cat "$FAKE/schema" ;;
      *"CREATE DATABASE"*) echo Otomasyon >> "$FAKE/databases" ;;
      *"FROM sys.databases"*)
        if grep -qx Otomasyon "$FAKE/databases"; then cat "$FAKE/database-options"; fi
        ;;
    esac
    ;;

  mssql-conf)
    conf="$root/var/opt/mssql/mssql.conf"
    mkdir -p "$root/var/opt/mssql/data"
    if [[ "$*" == "-n setup" ]]; then
      [[ "${ACCEPT_EULA:-}" == Y && "${MSSQL_PID:-}" == Express && -n "${MSSQL_SA_PASSWORD:-}" ]] || exit 1
      echo data > "$root/var/opt/mssql/data/master.mdf"
      if flag cut-setup; then rm "$FAKE/cut-setup"; touch "$FAKE/sa-not-set"; exit 1; fi
      rm -f "$FAKE/sa-not-set"
      : > "$conf"
    else # set section.key value
      printf '[%s]\n%s = %s\n' "${2%%.*}" "${2#*.}" "$3" >> "$conf"
    fi
    ;;

  systemctl)
    case "$1" in
      start | restart)
        if [[ "$2" == otomasyon.service ]]; then
          touch "$unit_running"
          if [[ -e "$FAKE/migrating" ]] && [[ "$(cat "$FAKE/migrating")" == "$(current)" ]]; then
            echo "inventory|20270101_New" >> "$FAKE/schema"
          fi
        fi
        ;;
      stop) if [[ "$2" == otomasyon.service ]]; then rm -f "$unit_running"; fi ;;
      enable) if [[ "$*" == *otomasyon.service ]]; then touch "$FAKE/enabled"; fi ;;
      disable) if [[ "$*" == *otomasyon.service ]]; then rm -f "$FAKE/enabled"; fi ;;
      is-active) if [[ "$*" == *ssh.socket ]]; then flag ssh-socket; fi ;;
      show) if [[ "$*" == *ssh.socket ]]; then cat "$FAKE/ssh-socket"; elif grep -qx "$(current)" "$FAKE/bad" 2>/dev/null; then echo 3; else echo 0; fi ;;
    esac
    ;;

  curl)
    if [[ "$*" == *"/api/health"* ]]; then
      [[ "$*" == *"Host: stok.example.com.tr"* && "$*" == *"X-Forwarded-Proto: https"* ]] || exit 22
      [[ -e "$unit_running" ]] || exit 7
      if grep -qx "$(current)" "$FAKE/bad" 2>/dev/null; then exit 22; fi
      echo '{"status":"ok"}'
    elif [[ "$*" == *"-K -"* ]]; then
      cat >> "$FAKE/pings"
    else
      file="$(option -o "$@")"
      if [[ -n "$file" ]]; then echo "downloaded" > "$file"; else echo "downloaded"; fi
    fi
    ;;

  age)
    if [[ "$1" == -r ]]; then
      if [[ "$2" == *invalid* ]] || flag fail-age; then exit 1; fi
      file="$(option -o "$@")"
      if [[ -n "$file" ]]; then
        { echo "to $2"; cat; } > "$file"
      else
        cat > /dev/null
      fi
    else # -d -i - FILE
      IFS= read -r identity
      [[ "$identity" == AGE-SECRET-KEY-1GOODKEY123456 ]] || { echo "no identity matched" >&2; exit 1; }
      tail -n +2 "$4"
    fi
    ;;
  age-keygen) printf '# created: now\n# public key: age1generated\nAGE-SECRET-KEY-1GOODKEY123456\n' ;;

  rclone)
    target() { printf '%s/remote/%s' "$FAKE" "${1#*:}"; }
    case "$1" in
      listremotes) echo yedek: ;;
      config) printf '[%s]\ntype = %s\nhost = ftp.example\n' "$3" "$(cat "$FAKE/remote-type" 2>/dev/null || echo ftp)" ;;
      copyto)
        if flag fail-upload; then echo "530 Login incorrect" >&2; exit 1; fi
        if [[ "$2" == *:*/* && "$2" != /* ]]; then
          cp "$(target "$2")" "$3"
        else
          mkdir -p "$(dirname "$(target "$3")")"
          if flag cut-upload; then echo cut > "$(target "$3")"; else cp "$2" "$(target "$3")"; fi
        fi
        ;;
      lsf)
        folder="$(target "${!#}")"
        for file in "$folder"/*; do
          [[ -f "$file" ]] || continue
          if [[ "$*" == *"--format sp"* ]]; then
            printf '%s|%s\n' "$(stat -c %s "$file")" "$(basename "$file")"
          else
            basename "$file"
          fi
        done
        ;;
      deletefile) rm "$(target "$2")" ;;
    esac
    ;;

  dpkg) if [[ "$1" == --print-architecture ]]; then echo amd64; fi ;;
  dpkg-query) if grep -qx "${!#}" "$FAKE/packages"; then printf 'install ok installed'; else exit 1; fi ;;
  apt-get)
    [[ "$1" == install ]] || exit 0
    shift 2
    for package in "$@"; do
      if [[ "$package" == -o || "$package" == *::* ]]; then continue; fi
      if [[ "$package" == mssql-tools18 && "${ACCEPT_EULA:-}" != Y ]]; then exit 1; fi
      echo "$package" >> "$FAKE/packages"
      case "$package" in
        aspnetcore-runtime-10.0) cp "$FAKE/runtime-offered" "$FAKE/runtime" ;;
        mssql-server) mkdir -p "$root/opt/mssql/bin"; cp "$FAKE/bin/age" "$root/opt/mssql/bin/mssql-conf" ;;
        mssql-tools18) mkdir -p "$root/opt/mssql-tools18/bin"; cp "$FAKE/bin/age" "$root/opt/mssql-tools18/bin/sqlcmd" ;;
        caddy) mkdir -p "$root/etc/caddy"; echo ":80" > "$root/etc/caddy/Caddyfile" ;;
      esac
    done
    ;;
  dotnet)
    case "$1" in
      --list-runtimes)
        if [[ -e "$FAKE/runtime" ]]; then echo "Microsoft.AspNetCore.App $(cat "$FAKE/runtime") [/usr/lib/dotnet/shared]"; fi
        ;;
      publish)
        output="$(option -o "$@")"
        mkdir -p "$output/wwwroot"
        if [[ "$2" == */Otomasyon.Desktop.csproj ]]; then
          echo "our notices" > "$output/THIRD-PARTY-NOTICES.txt"
        else
          touch "$output/Otomasyon.Api.dll" "$output/Otomasyon.Api.runtimeconfig.json" "$output/wwwroot/index.html"
          echo '{"Password":"Gelistirme-123"}' > "$output/appsettings.Development.json"
        fi
        ;;
      nuget) printf 'global-packages: %s/\r\n' "$FAKE/nuget" ;;
      vpk)
        if flag fail-package; then echo "vpk failed" >&2; exit 1; fi
        cp "$(option --packDir "$@")/THIRD-PARTY-NOTICES.txt" "$FAKE/packed-notices"
        output="$(option --outputDir "$@")"
        package="$(option --packId "$@")"
        mkdir -p "$output"
        printf '{"Assets":[{"PackageId":"%s"}]}' "$package" > "$output/releases.win.json"
        touch "$output/RELEASES" "$output/assets.win.json" "$output/$package-win-Setup.exe" \
          "$output/$package-$(option --packVersion "$@")-full.nupkg"
        ;;
    esac
    ;;

  gpg) cat > "$(option -o "$@")" ;;
  caddy) grep -q '^stok.example.com.tr {' "$3" ;;
  timedatectl) if [[ "$1" == show ]]; then cat "$FAKE/zone"; else echo "$2" > "$FAKE/zone"; fi ;;
  useradd) echo "${!#}" >> "$FAKE/users" ;;
  getent)
    case "$1" in
      ahostsv4) if flag no-dns; then exit 2; fi ;;
      passwd) if grep -qx "$2" "$FAKE/users"; then echo "$2:x:1000:1000::/home/$2:/bin/bash"; else exit 2; fi ;;
    esac
    ;;
  runuser)
    printf 'as %s: %s\n' "$2" "${*:4}"
    printf 'company=%s\nconnection=%s\n' "$Organization__CompanyName" "$ConnectionStrings__Otomasyon"
    ;;

  sshd)
    if [[ "$1" == -t ]]; then
      if flag fail-sshd; then exit 1; fi
      exit 0
    fi
    echo "port 22"
    if [[ -e "$root/etc/ssh/sshd_config.d/10-otomasyon.conf" ]]; then
      echo "passwordauthentication no"
    else
      echo "passwordauthentication yes"
    fi
    # The real one prints far more than a pipe takes in one go before a reader may leave.
    printf 'option%s value\n' {1..3000}
    ;;
  ssh-keygen) grep -q '^ssh-ed25519 ' "$3" ;;
  journalctl) if [[ "$*" == *"-t sshd"* ]]; then cat "$FAKE/sshlog" 2>/dev/null; else echo "LAST LOG LINES"; fi ;;
  ss)
    if [[ "$*" == "-Htnp state established" ]]; then
      cat "$FAKE/connections" 2>/dev/null
    elif [[ "$*" == -Hltn ]]; then
      cat "$FAKE/listening" 2>/dev/null
    elif [[ "$*" == *established* ]]; then
      cat "$FAKE/peers" 2>/dev/null
    else
      echo "LISTEN 0 128 $(cat "$FAKE/sql-address" 2>/dev/null || echo 127.0.0.1):1433 0.0.0.0:*"
    fi
    ;;
  ufw)
    rules="$FAKE/rules"
    touch "$rules"
    case "$*" in
      "show added") echo "Added user rules (see 'ufw status' for running firewall):"; cat "$rules" ;;
      status) if flag ufw-active; then echo "Status: active"; else echo "Status: inactive"; fi ;;
      "--force enable") touch "$FAKE/ufw-active" ;;
      default*) ;;
      delete*)
        grep -vE "^ufw ${*:2}( |\$)" "$rules" > "$rules.new"
        mv "$rules.new" "$rules"
        ;;
      "allow proto tcp from"*) # allow proto tcp from A to any port P comment C; ufw lists it in another order
        if [[ "$(cat "$FAKE/cut-rule" 2>/dev/null)" == "$5" ]]; then rm "$FAKE/cut-rule"; exit 1; fi
        rule="ufw allow from $5 to any port $9 proto tcp comment '${11}'"
        grep -Fqx "$rule" "$rules" || echo "$rule" >> "$rules"
        ;;
      allow*)
        rule="ufw allow $2 comment '$4'"
        grep -Fqx "$rule" "$rules" || echo "$rule" >> "$rules"
        ;;
    esac
    ;;

  ssh) exit "$(cat "$FAKE/ssh-status" 2>/dev/null || echo 0)" ;;
  scp)
    if flag cut-send; then echo "scp: Connection closed" >&2; exit 255; fi
    cp "$1" "$FAKE/uploaded.tar.gz"
    ;;
  *) echo "stand-in: unknown tool $name" >&2; exit 127 ;;
esac
