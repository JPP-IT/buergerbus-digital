#!/usr/bin/env bash
set -Eeuo pipefail

fail() { printf 'Fehler: %s\n' "$*" >&2; exit 1; }
info() { printf '%s\n' "$*"; }

repo_root() {
  cd "$(dirname "${BASH_SOURCE[0]}")" && pwd
}

ask_value() {
  local label=$1 default_value=${2-} value
  read -r -p "$label${default_value:+ [$default_value]}: " value || fail "Eingabe abgebrochen."
  printf '%s\n' "${value:-$default_value}"
}

ask_required() {
  local label=$1 value=''
  until [[ -n "$value" ]]; do
    value="$(ask_value "$label")"
  done
  printf '%s\n' "$value"
}

ask_yes_no() {
  local value
  value="$(ask_value "$1" "$2")"
  [[ "$value" == j || "$value" == J || "$value" == ja || "$value" == y || "$value" == Y ]]
}

ask_secret() {
  local value
  IFS= read -r -s -p "$1: " value || fail "Eingabe abgebrochen."
  printf '\n' >&2
  printf '%s\n' "$value"
}

ask_action() {
  local choice
  printf '\n1) Anwendung starten oder aktualisieren\n2) Konfiguration bearbeiten\n3) Datenbank sichern\n4) Beenden\n' >&2
  while true; do
    choice="$(ask_value 'Aktion' '1')"
    case "$choice" in
      1) printf '%s\n' --start; return ;;
      2) printf '%s\n' --configure; return ;;
      3) printf '%s\n' --backup; return ;;
      4) printf '%s\n' --exit; return ;;
    esac
    printf 'Bitte 1, 2, 3 oder 4 eingeben.\n' >&2
  done
}

generate_password() {
  if command -v openssl >/dev/null 2>&1; then
    openssl rand -hex 32
  else
    [[ -r /dev/urandom ]] || fail "Sichere Zufallsquelle fehlt. Bitte OpenSSL installieren."
    od -An -N32 -tx1 /dev/urandom | tr -d '[:space:]'
  fi
}

ask_environment() {
  local choice
  while true; do
    choice="$(ask_value 'Betriebsumgebung: 1) Development, 2) Staging, 3) Production' '1')"
    case "$choice" in
      1) echo Development; return ;;
      2) echo Staging; return ;;
      3) echo Production; return ;;
    esac
    printf 'Bitte 1, 2 oder 3 eingeben.\n' >&2
  done
}

ask_proxy() {
  local choice
  while true; do
    choice="$(ask_value 'Reverse Proxy: 1) Integrierter Caddy, 2) Externer Reverse Proxy' '1')"
    case "$choice" in
      1) echo caddy; return ;;
      2) echo external; return ;;
    esac
    printf 'Bitte 1 oder 2 eingeben.\n' >&2
  done
}

valid_ipv4() {
  local a b c d octet
  [[ "$1" =~ ^((0|[1-9][0-9]{0,2})\.){3}(0|[1-9][0-9]{0,2})$ ]] || return 1
  IFS=. read -r a b c d <<< "$1"
  for octet in "$a" "$b" "$c" "$d"; do
    (( octet <= 255 )) || return 1
  done
}

valid_domain() {
  local label='[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?'
  [[ ${#1} -le 253 && "$1" =~ ^($label\.)+([A-Za-z]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)$ ]]
}

valid_email() {
  [[ "$1" =~ ^[A-Za-z0-9._+%-]+@([A-Za-z0-9-]+\.)+[A-Za-z0-9-]+$ ]]
}

valid_port() {
  [[ "$1" =~ ^[1-9][0-9]{0,4}$ ]] && (( $1 <= 65535 ))
}

valid_public_authority() {
  local authority=$1
  valid_domain "${authority%%:*}" || return 1
  if [[ "$authority" == *:* ]]; then
    [[ "${settings[REVERSE_PROXY_MODE]}" == external ]] && valid_port "${authority#*:}"
  fi
}

readonly env_file=.env
readonly lock_dir=.buergerbus-start.lock
# Gibt es diese Datei, ist ein Einspielen nicht fertig geworden. Darin steht, welche Sicherung zuerst einzuspielen ist.
readonly restore_marker=backups/.unvollstaendig
readonly incomplete_hint='Die Datenbank ist unvollständig. Starte noch nichts, sondern spiele zuerst mit ./start.sh --restore diese Sicherung ein:'
readonly -a db_keys=(DB_NAME DB_USER DB_PASSWORD DB_ROOT_PASSWORD)
readonly -a managed_keys=(
  COMPOSE_PROJECT_NAME COMPOSE_PROFILES ASPNETCORE_ENVIRONMENT REVERSE_PROXY_MODE
  FRONTEND_ORIGIN VITE_API_BASE_URL FRONTEND_URL CORS_ALLOWED_ORIGINS
  DB_NAME DB_USER DB_PASSWORD DB_ROOT_PASSWORD DB_SEED_MAX_ATTEMPTS
  JWT_SECRET JWT_ISSUER JWT_AUDIENCE JWT_EXPIRES_MINUTES
  SEED_ADMIN_EMAIL SEED_ADMIN_PASSWORD SEED_INITIATIVE_NAME
  EMAIL_SMTP_HOST EMAIL_SMTP_PORT EMAIL_SMTP_USERNAME EMAIL_SMTP_PASSWORD
  EMAIL_FROM_ADDRESS EMAIL_FROM_NAME EMAIL_USE_SSL
  PROXY_NETWORK_PREFIX CADDY_DOMAIN CADDY_EMAIL CADDY_BIND_IP
  EXTERNAL_BIND_IP EXTERNAL_PORT EXTERNAL_PROXY_IP
)
declare -A settings=() allowed=()
declare -a added=() compose_files=(-f docker-compose.yml) profiles=()
for key in "${managed_keys[@]}"; do allowed[$key]=1; done
existing=false
approved=false
locked=false
candidate=''
dump_candidate=''
closing_hint=''

compose() (
  # Only the installer fields are taken from the chosen dotenv file.
  # Keep the Docker context and other unrelated process settings.
  unset "${managed_keys[@]}" COMPOSE_FILE COMPOSE_ENV_FILES
  docker compose "$@"
)

decode_json_string() {
  local value=$1 escape decoded result=''
  while [[ "$value" == *\\* ]]; do
    result+="${value%%\\*}"
    value="${value#*\\}"
    escape="${value:0:1}"
    value="${value:1}"
    case "$escape" in
      \\ | '"' | /) decoded="$escape" ;;
      b | f | n | r | t) printf -v decoded '%b' "\\$escape" ;;
      u)
        [[ "${value:0:4}" =~ ^[[:xdigit:]]{4}$ && "${value:0:4}" != 0000 ]] || return 1
        printf -v decoded '%b' "\\u${value:0:4}"
        value="${value:4}"
        ;;
      *) return 1 ;;
    esac
    result+="$decoded"
  done
  REPLY="$result$value"
}

read_existing_config() {
  local file=${1:-$env_file} rendered line key
  local property_pattern='^[[:blank:]]*"([A-Z_][A-Z_0-9]*)":[[:blank:]]*"(([^"\\]|\\.)*)",?[[:blank:]]*$'
  # Let Compose parse the dotenv grammar. JSON keeps multiline or quoted values
  # inside one property and limits the result to the explicitly selected keys.
  rendered="$(
    {
      printf 'services:\n  installer-config:\n    image: scratch\n    environment:\n'
      for key in "${managed_keys[@]}"; do printf '      %s: "${%s-}"\n' "$key" "$key"; done
    } | compose --env-file "$file" -f - config --format json 2>/dev/null
  )" || fail "Docker Compose kann die Konfiguration nicht lesen. Die bestehende .env bleibt erhalten."
  settings=()
  while IFS= read -r line; do
    line="${line%$'\r'}"
    [[ "$line" =~ $property_pattern ]] || continue
    key="${BASH_REMATCH[1]}"
    [[ -n "${allowed[$key]-}" ]] || continue
    [[ -z "${settings[$key]+x}" ]] || fail "Docker Compose liefert den Wert $key mehrfach."
    decode_json_string "${BASH_REMATCH[2]}" || fail "Der Compose-Wert $key kann nicht gelesen werden."
    # Compose escapes literal dollar signs in its rendered model.
    settings[$key]="${REPLY//\$\$/\$}"
  done <<< "$rendered"
  (( ${#settings[@]} == ${#managed_keys[@]} )) ||
    fail "Docker Compose liefert keine vollständige Auswertung der .env. Sie bleibt unverändert."
}

approve_changes() {
  if $existing && ! $approved; then
    info "In .env fehlen Angaben. Bestehende Werte und Kommentare bleiben erhalten."
    ask_yes_no "Fehlende Angaben ergänzen? (j/N)" "n" || fail "Die Konfiguration wurde unverändert gelassen."
    approved=true
  fi
}

set_missing() {
  local key=$1
  if [[ -z "${settings[$key]-}" ]]; then
    approve_changes
    settings[$key]=$2
    added+=("$key")
  fi
}

prompt_missing() {
  local key=$1 label=$2 default_value=${3-}
  if [[ -z "${settings[$key]-}" ]]; then
    approve_changes
    if [[ -n "$default_value" ]]; then
      set_missing "$key" "$(ask_value "$label" "$default_value")"
    else
      set_missing "$key" "$(ask_required "$label")"
    fi
  fi
}

secret_missing() {
  local key=$1 secret
  if [[ -z "${settings[$key]-}" ]]; then
    approve_changes
    secret="$(generate_password)" || fail "Sicheres Secret konnte nicht erzeugt werden."
    [[ "$secret" =~ ^[0-9a-f]{64}$ ]] || fail "Sicheres Secret konnte nicht erzeugt werden."
    set_missing "$key" "$secret"
  fi
}

placeholder() {
  [[ "$1" == CHANGE_ME* || "$1" == HIER* || "$1" == '<'*'>' || "$1" == *'<DOMAIN>'* ]]
}

# Frühere Vorlagen enthielten einen JWT_SECRET und ein SEED_ADMIN_PASSWORD ohne Platzhaltertext. Der
# Vergleich über die Prüfsumme verhindert, dass jemand die Werte von hier noch einmal übernimmt.
former_example() {
  local checksum
  checksum="$(printf '%s' "$1" | sha256sum)" || fail "Die Konfiguration konnte nicht geprüft werden."
  case "${checksum%% *}" in
    014be22e248152f41fd05944a79c01f8f6ea1a0d8f2498973dc247cadf054005 | \
      3eb3fe66b31e3b4d10fa70b5cad49c7112294af6ae4e476a1c405155d45aa121) return 0 ;;
  esac
  return 1
}

find_db_volume() {
  local project=$1 volumes
  volumes="$(docker volume ls -q --filter "label=com.docker.compose.project=$project" \
    --filter 'label=com.docker.compose.volume=mariadb_data')" ||
    fail "Docker-Volumes für das Projekt $project konnten nicht geprüft werden."
  [[ -n "$volumes" ]] || docker volume inspect "${project}_mariadb_data" >/dev/null 2>&1
}

check_db_credentials() {
  local project=$1 key
  if find_db_volume "$project"; then
    for key in "${db_keys[@]}"; do
      if [[ -z "${settings[$key]-}" ]] || placeholder "${settings[$key]}"; then
        fail "Vorhandenes DB-Volume für $project. Stelle die dazugehörige .env mit gültigem $key wieder her. Docker wurde nicht gestartet."
      fi
    done
  fi
}

find_db_container() {
  command -v gzip >/dev/null 2>&1 || fail "gzip wird für die Datenbanksicherung benötigt."
  REPLY="$(docker ps --quiet --no-trunc --filter "label=com.docker.compose.project=$project" \
    --filter 'label=com.docker.compose.service=db')" || fail "Der Datenbank-Container konnte nicht geprüft werden."
  [[ "$REPLY" =~ ^[0-9a-f]{64}$ ]] || fail "Für $project muss genau ein Datenbank-Container laufen."
}

# Der Pfad der Sicherung steht danach in REPLY. Liefert die Datenbank keinen Dump, entscheidet der Aufrufer.
backup_database() {
  local db_container name archive
  find_db_container
  db_container=$REPLY

  mkdir -p -- backups
  dump_candidate="$(mktemp "backups/.${project}_$(date -u +%Y%m%dT%H%M%SZ)_XXXXXX")" ||
    fail "Temporäre Backup-Datei konnte nicht angelegt werden."
  name="${dump_candidate##*/}"
  archive="backups/${name#.}.sql.gz"
  info "Sichere die MariaDB des Docker-Projekts $project."
  if ! docker exec "$db_container" sh -ec '
    export MYSQL_PWD="${MYSQL_ROOT_PASSWORD:?MYSQL_ROOT_PASSWORD fehlt}"
    exec mariadb-dump --user=root --protocol=socket --single-transaction --quick --hex-blob \
      --routines --events --databases -- "${MYSQL_DATABASE:?MYSQL_DATABASE fehlt}"
  ' | gzip -c > "$dump_candidate"; then
    printf 'Fehler: Der MariaDB-Dump ist fehlgeschlagen.\n' >&2
    return 1
  fi
  gzip -t -- "$dump_candidate" || fail "Die komprimierte Sicherung konnte nicht geprüft werden."
  mv -- "$dump_candidate" "$archive" || fail "Die Sicherung konnte nicht gespeichert werden."
  dump_candidate=''
  REPLY="$PWD/$archive"
  info "Datenbank-Backup erstellt. Datei $REPLY"
}

# Geprüft wird alles, bevor etwas geändert ist. Danach steht das Backend, bis jemand die Version startet, zu der die
# Sicherung gehört: Eine neuere würde die Datenbank sonst gleich wieder aktualisieren.
restore_database() {
  local archive=$1 db_container name="${settings[DB_NAME]-}" dumped service backend restore_first=''
  local start_hint='Das Backend steht. Wechsle zu der Version, zu der die Datenbank gehört, und starte sie mit ./start.sh --start'
  if [[ -s "$restore_marker" ]]; then
    # Es bleibt bei der Sicherung von damals: Die nächste enthält nur noch den unvollständigen Stand.
    restore_first="$(<"$restore_marker")"
    closing_hint="$incomplete_hint $restore_first"
  fi
  [[ -f "$archive" ]] || fail "Die Sicherung $archive gibt es nicht."
  [[ "$name" =~ ^[A-Za-z0-9_-]+$ ]] || fail "DB_NAME ist ungültig."
  find_db_container
  db_container=$REPLY
  gzip -t -- "$archive" 2>/dev/null || fail "Die Sicherung $archive ist beschädigt."
  [[ "$(gzip -dc -- "$archive" | tail -n 1)" == '-- Dump completed'* ]] || fail "Die Sicherung $archive ist unvollständig."
  dumped="$(gzip -dc -- "$archive" | sed -n 's/^USE `\(.*\)`;$/\1/p')"
  [[ "$dumped" == "$name" ]] || fail "Die Sicherung gehört nicht zur Datenbank $name, sondern zu ${dumped:-einer unbekannten}."
  docker exec "$db_container" sh -ec '
    export MYSQL_PWD="${MYSQL_ROOT_PASSWORD:?MYSQL_ROOT_PASSWORD fehlt}"
    exec mariadb --user=root --protocol=socket --execute="SELECT 1"
  ' >/dev/null || fail "Die Anmeldung an der Datenbank als root geht nicht, den Grund nennt die Meldung darüber. DB_ROOT_PASSWORD in .env muss das Passwort sein, mit dem die Datenbank angelegt wurde. Lege den Container nach dem Berichtigen mit docker compose up -d db neu an. Nichts geändert."

  info "Die Sicherung $archive ersetzt die Datenbank des Docker-Projekts $project."
  info "Alles, was seit der Sicherung eingegeben wurde, ist danach nur noch in der Sicherung, die jetzt zuerst entsteht."
  if [[ ! "${archive##*/}" =~ ^"${project}"_[0-9]{8}T ]]; then
    info "Achtung: Der Dateiname beginnt nicht mit ${project}_ und einem Datum. Die Sicherung stammt vielleicht aus einer anderen Installation."
  fi
  if [[ -n "$restore_first" && ! "$archive" -ef "$restore_first" ]]; then
    info "Achtung: Ein früheres Einspielen ist nicht gelungen. $incomplete_hint $restore_first"
  fi
  if ! ask_yes_no 'Einspielen? (j/N)' n; then
    info "Nichts geändert."
    return 0
  fi

  for service in backend-prod backend-dev; do
    backend="$(docker ps --quiet --filter "label=com.docker.compose.project=$project" \
      --filter "label=com.docker.compose.service=$service")" || fail "Das Backend konnte nicht geprüft werden."
    if [[ -n "$backend" ]]; then
      # Schon vorher: Nach einem Abbruch hält Docker den Container trotzdem an.
      closing_hint=${closing_hint:-$start_hint}
      docker stop "$backend" >/dev/null || {
        [[ -n "$restore_first" ]] || closing_hint=''
        fail "Das Backend konnte nicht gestoppt werden."
      }
    fi
  done
  closing_hint=${closing_hint:-$start_hint}
  if backup_database; then
    restore_first=${restore_first:-$REPLY}
  else
    [[ -n "$restore_first" ]] || closing_hint='Das Backend steht. Starte es erst, wenn die Datenbank wieder in Ordnung ist.'
    info "Achtung: Der jetzige Stand lässt sich nicht sichern, den Grund nennt die Meldung darüber. Vielleicht fehlt die Datenbank, oder sie ist beschädigt."
    info "Was jetzt noch darin steht, aber nicht in $archive, wäre danach endgültig weg."
    ask_yes_no 'Ohne Sicherung des jetzigen Stands einspielen? (j/N)' n || fail "Nichts eingespielt."
    restore_first=${restore_first:-$archive}
  fi

  [[ -s "$restore_marker" ]] || printf '%s\n' "$restore_first" > "$restore_marker" ||
    fail "Der Merker $restore_marker konnte nicht geschrieben werden. Nichts eingespielt."
  closing_hint="$incomplete_hint $restore_first"
  # Zuerst die ganze Datenbank weg: Eine Tabelle, die erst ein späteres Update angelegt hat, steht nicht in der Sicherung
  # und würde bleiben. Beim nächsten Update käme sie dann ein zweites Mal.
  if ! { printf 'DROP DATABASE IF EXISTS `%s`;\n' "$name"; gzip -dc -- "$archive"; } | docker exec -i "$db_container" sh -ec '
    export MYSQL_PWD="${MYSQL_ROOT_PASSWORD:?MYSQL_ROOT_PASSWORD fehlt}"
    exec mariadb --user=root --protocol=socket --binary-mode --default-character-set=utf8mb4
  '; then
    fail "Das Einspielen ist fehlgeschlagen."
  fi
  rm -f -- "$restore_marker"
  closing_hint=$start_hint
  info "Datenbank wiederhergestellt aus $archive"
}

confirm_incomplete_start() {
  [[ -s "$restore_marker" ]] || return 0
  info "$incomplete_hint $(<"$restore_marker")"
  ask_yes_no 'Ist die Datenbank wieder in Ordnung? Trotzdem starten? (j/N)' n || fail "Nichts gestartet."
  # Ab jetzt kommen neue Daten dazu, und die Sicherung von damals ist nicht mehr die richtige.
  rm -f -- "$restore_marker"
}

check_legacy_proxy() {
  local service=$1 running
  running="$(docker ps --format '{{.Names}}' --filter "label=com.docker.compose.project=$project" \
    --filter "label=com.docker.compose.service=$service")" ||
    fail "Vorhandene Proxy-Container konnten nicht geprüft werden."
  if [[ -n "$running" ]]; then
    printf 'Im Compose-Projekt %s läuft noch der Proxy %s:\n%s\n' "$project" "$service" "$running" >&2
    fail "Deaktiviere den Neustart des alten Containers mit docker update --restart=no <Containername> und stoppe ihn mit docker stop <Containername>. Starte danach ./start.sh erneut."
  fi
}

configure_dev() {
  set_missing FRONTEND_ORIGIN http://localhost:5173
  set_missing VITE_API_BASE_URL "${settings[FRONTEND_ORIGIN]%:*}:5000"
  set_missing EMAIL_SMTP_HOST mailpit
  set_missing EMAIL_SMTP_PORT 1025
  set_missing EMAIL_FROM_ADDRESS noreply@buergerbus.local
  set_missing EMAIL_USE_SSL false
}

uses_staging_mailpit() {
  local smtp_host="${settings[EMAIL_SMTP_HOST]-}"
  [[ "$profile" == staging && "${smtp_host,,}" == mailpit ]]
}

configure_proxy() {
  local authority host prefix ssl_default=n
  if [[ -z "${settings[REVERSE_PROXY_MODE]-}" ]]; then
    approve_changes
    set_missing REVERSE_PROXY_MODE "$(ask_proxy)"
  fi

  case "${settings[REVERSE_PROXY_MODE]}" in
    caddy|external) ;;
    *) fail "REVERSE_PROXY_MODE muss caddy oder external sein." ;;
  esac

  if [[ -n "${settings[FRONTEND_ORIGIN]-}" ]]; then
    authority="${settings[FRONTEND_ORIGIN]#https://}"
  elif [[ -n "${settings[CADDY_DOMAIN]-}" && "${settings[REVERSE_PROXY_MODE]}" == caddy ]]; then
    authority="${settings[CADDY_DOMAIN]}"
  else
    approve_changes
    if [[ "${settings[REVERSE_PROXY_MODE]}" == external ]]; then
      authority="$(ask_required 'Öffentliche Domain ohne https:// (bei Bedarf mit :Port)')"
    else
      authority="$(ask_required 'Öffentliche Domain ohne https://')"
    fi
  fi
  valid_public_authority "$authority" || fail "Eine gültige öffentliche Domain ist erforderlich. Ein eigener HTTPS-Port ist nur beim externen Proxy möglich."
  host="${authority%%:*}"
  set_missing FRONTEND_ORIGIN "https://$authority"
  set_missing VITE_API_BASE_URL "${settings[FRONTEND_ORIGIN]}"

  prefix=172.30.251
  if [[ "$profile" == staging ]]; then prefix=172.30.252; fi
  if ! $existing || [[ "$profile" == staging ]]; then
    set_missing PROXY_NETWORK_PREFIX "$prefix"
  fi
  settings[PROXY_NETWORK_PREFIX]="${settings[PROXY_NETWORK_PREFIX]:-$prefix}"
  valid_ipv4 "${settings[PROXY_NETWORK_PREFIX]}.0" ||
    fail "PROXY_NETWORK_PREFIX muss aus drei gültigen IPv4-Oktetten bestehen."

  if [[ "${settings[REVERSE_PROXY_MODE]}" == caddy ]]; then
    set_missing CADDY_DOMAIN "$host"
    prompt_missing CADDY_EMAIL 'Kontakt-E-Mail für HTTPS-Zertifikate' "admin@$host"
    valid_email "${settings[CADDY_EMAIL]}" || fail "CADDY_EMAIL muss eine gültige E-Mail-Adresse sein."
    [[ "${settings[CADDY_DOMAIN]}" == "$host" ]] ||
      fail "CADDY_DOMAIN und FRONTEND_ORIGIN müssen dieselbe öffentliche Domain verwenden."
    if [[ -n "${settings[CADDY_BIND_IP]-}" ]]; then
      valid_ipv4 "${settings[CADDY_BIND_IP]}" || fail "CADDY_BIND_IP muss eine IPv4-Adresse sein."
    fi
    compose_files+=(-f docker-compose.caddy.yml)
    profiles+=(--profile caddy)
  else
    prompt_missing EXTERNAL_BIND_IP 'Host-IP für den externen Proxy' '127.0.0.1'
    if ! $existing; then prompt_missing EXTERNAL_PORT 'Port für den externen Proxy' '8080'; fi
    settings[EXTERNAL_PORT]="${settings[EXTERNAL_PORT]:-8080}"
    prompt_missing EXTERNAL_PROXY_IP 'IPv4-Adresse des vertrauenswürdigen externen Proxys'
    valid_ipv4 "${settings[EXTERNAL_BIND_IP]}" && [[ "${settings[EXTERNAL_BIND_IP]}" != 0.0.0.0 ]] ||
      fail "EXTERNAL_BIND_IP muss eine konkrete IPv4-Adresse des Hosts sein."
    valid_ipv4 "${settings[EXTERNAL_PROXY_IP]}" && [[ "${settings[EXTERNAL_PROXY_IP]}" != 0.0.0.0 ]] ||
      fail "EXTERNAL_PROXY_IP muss die konkrete IPv4-Adresse des Proxys sein."
    valid_port "${settings[EXTERNAL_PORT]}" || fail "EXTERNAL_PORT muss zwischen 1 und 65535 liegen."
    compose_files+=(-f docker-compose.external.yml)
  fi

  if [[ "$profile" == staging && -z "${settings[EMAIL_SMTP_HOST]-}" ]]; then
    approve_changes
    if ask_yes_no 'Testmails im lokalen Mailpit-Postfach auffangen? (J/n)' j; then
      set_missing EMAIL_SMTP_HOST mailpit
    fi
  fi
  prompt_missing EMAIL_SMTP_HOST 'SMTP-Server'
  if [[ "$profile" == prod && "${settings[EMAIL_SMTP_HOST],,}" == mailpit ]]; then
    fail "Production benötigt einen SMTP-Server. Setze EMAIL_SMTP_HOST auf den vorgesehenen Server."
  fi
  if uses_staging_mailpit; then
    compose_files+=(-f docker-compose.staging-mailpit.yml)
    set_missing EMAIL_SMTP_PORT 1025
    set_missing EMAIL_FROM_ADDRESS "noreply@$host"
    set_missing EMAIL_USE_SSL false
    return 0
  fi

  prompt_missing EMAIL_SMTP_PORT 'SMTP-Port' '587'
  if ! $existing; then
    set_optional EMAIL_SMTP_USERNAME "$(ask_value 'SMTP-Benutzername (optional)')"
    set_optional EMAIL_SMTP_PASSWORD "$(ask_secret 'SMTP-Passwort (optional)')"
  elif [[ -n "${settings[EMAIL_SMTP_USERNAME]-}" && -z "${settings[EMAIL_SMTP_PASSWORD]-}" ]]; then
    approve_changes
    set_missing EMAIL_SMTP_PASSWORD "$(ask_secret 'SMTP-Passwort für den vorhandenen Benutzer')"
  fi
  prompt_missing EMAIL_FROM_ADDRESS 'SMTP-Absenderadresse' "noreply@$host"
  if [[ -z "${settings[EMAIL_USE_SSL]-}" ]]; then
    approve_changes
    if [[ "${settings[EMAIL_SMTP_PORT]}" == 465 ]]; then ssl_default=j; fi
    if ask_yes_no "SMTP mit implizitem TLS? (Port 465 j, STARTTLS n)" "$ssl_default"; then
      set_missing EMAIL_USE_SSL true
    else
      set_missing EMAIL_USE_SSL false
    fi
  fi
}

set_optional() {
  local key=$1
  # Optional settings in a new file have a deterministic value, including an empty one.
  settings[$key]=$2
  added+=("$key")
}

validate_config() {
  local origin="${settings[FRONTEND_ORIGIN]}" key origin_allowed=false item
  local -a allowed_origins=()
  if [[ "$profile" == dev ]]; then
    [[ "$origin" == http://localhost:5173 || "$origin" == http://127.0.0.1:5173 ]] ||
      fail "Development ist über localhost:5173 oder 127.0.0.1:5173 erreichbar. Passe FRONTEND_ORIGIN für localhost oder SSH-Tunnel an."
    [[ "${settings[VITE_API_BASE_URL]}" == "${origin%:*}:5000" ]] ||
      fail "VITE_API_BASE_URL muss dieselbe Loopback-Adresse wie FRONTEND_ORIGIN mit Port 5000 verwenden."
  else
    [[ "$origin" == https://* ]] && valid_public_authority "${origin#https://}" ||
      fail "FRONTEND_ORIGIN muss eine HTTPS-Domain ohne Pfad sein. Ein eigener Port ist nur beim externen Proxy möglich."
    [[ "${settings[VITE_API_BASE_URL]}" == "$origin" ]] ||
      fail "VITE_API_BASE_URL muss in diesem Proxy-Setup der öffentlichen FRONTEND_ORIGIN ohne /api entsprechen."
  fi
  [[ "${settings[FRONTEND_URL]%/}" == "$origin" ]] ||
    fail "FRONTEND_URL muss auf dieselbe öffentlich beziehungsweise lokal erreichbare Oberfläche verweisen."

  IFS=, read -r -a allowed_origins <<< "${settings[CORS_ALLOWED_ORIGINS]}"
  for item in "${allowed_origins[@]}"; do
    item="${item#"${item%%[![:space:]]*}"}"
    item="${item%"${item##*[![:space:]]}"}"
    [[ "$item" != '*' ]] || fail "CORS_ALLOWED_ORIGINS muss den konkreten Browser-Origin verwenden."
    if [[ "$item" == "$origin" ]]; then origin_allowed=true; fi
  done
  $origin_allowed || fail "CORS_ALLOWED_ORIGINS muss den in FRONTEND_ORIGIN festgelegten Origin enthalten."

  for key in "${db_keys[@]}" JWT_SECRET SEED_ADMIN_PASSWORD SEED_ADMIN_EMAIL SEED_INITIATIVE_NAME EMAIL_SMTP_HOST EMAIL_FROM_ADDRESS; do
    if placeholder "${settings[$key]}"; then fail "$key enthält noch einen Platzhalter."; fi
  done
  for key in JWT_SECRET SEED_ADMIN_PASSWORD; do
    if former_example "${settings[$key]}"; then
      if [[ "$key" == SEED_ADMIN_PASSWORD ]]; then
        info "Gibt es schon ein Konto mit diesem Passwort, ändere es danach auch in der Anwendung. Der neue Wert in .env gilt nur für ein neues Konto."
      fi
      fail "$key steht in einer früheren Vorlage und ist damit öffentlich bekannt. Trage einen eigenen Wert ein."
    fi
  done
  [[ "${#settings[JWT_SECRET]}" -ge 32 ]] || fail "JWT_SECRET muss mindestens 32 Zeichen haben."
  [[ "${#settings[SEED_ADMIN_PASSWORD]}" -ge 8 ]] || fail "SEED_ADMIN_PASSWORD muss mindestens 8 Zeichen haben."
  [[ "${settings[JWT_EXPIRES_MINUTES]}" =~ ^[1-9][0-9]*$ ]] || fail "JWT_EXPIRES_MINUTES muss eine positive Zahl sein."
  valid_email "${settings[EMAIL_FROM_ADDRESS]}" || fail "EMAIL_FROM_ADDRESS muss eine gültige E-Mail-Adresse sein."
  valid_email "${settings[SEED_ADMIN_EMAIL]}" || fail "SEED_ADMIN_EMAIL muss eine gültige E-Mail-Adresse sein."
  if ! uses_staging_mailpit; then
    valid_port "${settings[EMAIL_SMTP_PORT]}" || fail "EMAIL_SMTP_PORT muss zwischen 1 und 65535 liegen."
    [[ "${settings[EMAIL_USE_SSL]}" == true || "${settings[EMAIL_USE_SSL]}" == false ]] ||
      fail "EMAIL_USE_SSL muss true oder false sein."
    if [[ -n "${settings[EMAIL_SMTP_USERNAME]-}" ]]; then
      [[ -n "${settings[EMAIL_SMTP_PASSWORD]-}" ]] && ! placeholder "${settings[EMAIL_SMTP_PASSWORD]}" ||
        fail "Zum gesetzten EMAIL_SMTP_USERNAME gehört ein gültiges EMAIL_SMTP_PASSWORD."
    fi
  fi
}

create_candidate() {
  [[ ! -L "$env_file" ]] || fail "Ergänze die Angaben in der Zieldatei der verlinkten .env."
  candidate="$(mktemp .env.install.XXXXXX)" || fail "Temporäre Konfiguration konnte nicht erstellt werden."
  if $existing; then cat -- "$env_file" > "$candidate"; fi
}

edit_existing_config() {
  local editor_command=${VISUAL:-${EDITOR:-}} key
  local -a editor=() protected_keys=()
  local -A original=()
  for key in ASPNETCORE_ENVIRONMENT COMPOSE_PROFILES; do
    if [[ -n "${settings[$key]-}" ]]; then protected_keys+=("$key"); fi
  done
  if find_db_volume "$project"; then protected_keys+=("${db_keys[@]}"); fi
  for key in "${protected_keys[@]}"; do original[$key]="${settings[$key]-}"; done

  if [[ -n "$editor_command" ]]; then
    if [[ -x "$editor_command" ]]; then
      editor=("$editor_command")
    else
      IFS=$' \t' read -r -a editor <<< "$editor_command"
    fi
  elif command -v nano >/dev/null 2>&1; then
    editor=(nano)
  elif command -v vi >/dev/null 2>&1; then
    editor=(vi)
  else
    fail "Kein Editor gefunden. Setze VISUAL oder EDITOR auf deinen Editor."
  fi
  (( ${#editor[@]} )) || fail "VISUAL oder EDITOR enthält keinen Editor."

  create_candidate
  info "Bearbeite die Kopie der .env und schließe den Editor, um sie zu prüfen."
  "${editor[@]}" "$candidate" || fail "Der Editor wurde mit einem Fehler geschlossen."
  [[ -f "$candidate" && ! -L "$candidate" ]] || fail "Der Editor hat keine reguläre Konfigurationsdatei hinterlassen."
  if cmp -s -- "$env_file" "$candidate"; then
    info "Konfiguration unverändert."
    exit 0
  fi
  chmod 600 -- "$candidate"
  read_existing_config "$candidate"
  [[ "${settings[COMPOSE_PROJECT_NAME]:-$legacy_project}" == "$project" ]] ||
    fail "Verwende für ein anderes Compose-Projekt einen eigenen Checkout."
  for key in "${protected_keys[@]}"; do
    [[ "${settings[$key]-}" == "${original[$key]}" ]] ||
      fail "$key ist an die bestehende Installation gebunden. Die .env bleibt erhalten."
  done
}

append_settings() {
  local key value
  if $existing; then
    printf '\n# Ergänzt durch den Bürgerbus-Installationsassistenten\n' >> "$candidate"
  else
    printf '# Bürgerbus Digital · Docker Compose\n' >> "$candidate"
  fi
  for key in "${added[@]}"; do
    value="${settings[$key]}"
    value="${value//\\/\\\\}"
    value="${value//\"/\\\"}"
    value="${value//\$/\$\$}"
    printf '%s="%s"\n' "$key" "$value" >> "$candidate"
  done
}

cleanup() {
  if [[ -n "$candidate" ]]; then rm -f -- "$candidate"; fi
  if [[ -n "$dump_candidate" ]]; then rm -f -- "$dump_candidate"; fi
  if $locked; then rmdir -- "$lock_dir"; fi
  # Zuletzt: Ist die Verbindung zum Server abgerissen, scheitert schon die Ausgabe.
  if [[ -n "$closing_hint" ]]; then info "$closing_hint"; fi
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

probe() {
  local label=$1 url=$2 status
  local -a retry=(--retry 2 --retry-delay 1)
  if [[ "$profile" == dev ]]; then
    retry+=(--noproxy localhost,127.0.0.1)
  elif [[ "${settings[REVERSE_PROXY_MODE]}" == caddy ]]; then
    retry=(--retry 10 --retry-all-errors --retry-delay 3 --retry-max-time 40)
  fi
  status="$(curl --silent --output /dev/null --write-out '%{http_code}' \
    --connect-timeout 4 --max-time 10 "${retry[@]}" "$url")" || status=000
  if [[ "$status" == 200 ]]; then
    info "$label erreichbar: $url (HTTP $status)"
    return 0
  fi
  printf '%s nicht bestätigt: %s (HTTP %s)\n' "$label" "$url" "$status" >&2
  return 1
}

readonly usage='Aufruf mit ./start.sh [--start|--configure|--backup|--restore <Sicherung>|--help]'
action="${1:-}"
archive="${2:-}"
if [[ "$action" == --restore ]]; then
  (( $# == 2 )) || fail "$usage"
  if [[ "$archive" != /* ]]; then archive="$PWD/$archive"; fi
else
  (( $# <= 1 )) || fail "$usage"
fi
case "$action" in
  ''|--start|--configure|--backup|--restore) ;;
  --help) info "$usage"; exit 0 ;;
  *) fail "Unbekannte Aktion $action. Verwende ./start.sh --help." ;;
esac

cd "$(repo_root)"
[[ -f docker-compose.yml ]] || fail "docker-compose.yml fehlt."
command -v docker >/dev/null 2>&1 || fail "Docker fehlt. Installiere Docker Engine oder Docker Desktop."
docker compose version >/dev/null 2>&1 || fail "Docker Compose v2 ist nicht verfügbar."
docker info >/dev/null 2>&1 || fail "Die Docker Engine ist nicht erreichbar."
umask 077
if ! mkdir -- "$lock_dir" 2>/dev/null; then
  fail "Die Sperre $lock_dir konnte nicht angelegt werden. Prüfe, ob in diesem Checkout bereits ein Setup läuft."
fi
locked=true

legacy_project="$(basename "$PWD" | tr '[:upper:]' '[:lower:]' | sed 's/[^a-z0-9_-]//g; s/^[^a-z0-9]*//')"
[[ -n "$legacy_project" ]] || fail "Aus dem Ordnernamen lässt sich kein Compose-Projektname ableiten."

if [[ -f "$env_file" ]]; then
  existing=true
  if [[ -z "$action" && -t 0 && -t 1 ]]; then action="$(ask_action)"; fi
  if [[ "$action" == --exit ]]; then exit 0; fi
  env_checksum="$(sha256sum -- "$env_file")"
  read_existing_config
  project="${settings[COMPOSE_PROJECT_NAME]:-$legacy_project}"
  [[ "$project" =~ ^[a-z0-9][a-z0-9_-]*$ ]] || fail "COMPOSE_PROJECT_NAME ist ungültig."
  if [[ "$action" == --backup ]]; then backup_database; exit 0; fi
  if [[ "$action" == --restore ]]; then restore_database "$archive"; exit 0; fi
  check_db_credentials "$project"
  if [[ "$action" == --configure ]]; then edit_existing_config; else confirm_incomplete_start; fi
else
  [[ "$action" != --configure && "$action" != --backup && "$action" != --restore ]] || fail "Richte zuerst eine Installation mit ./start.sh ein."
  check_db_credentials "$legacy_project"
fi

if [[ -z "${settings[ASPNETCORE_ENVIRONMENT]-}" ]]; then
  approve_changes
  set_missing ASPNETCORE_ENVIRONMENT "$(ask_environment)"
fi
case "${settings[ASPNETCORE_ENVIRONMENT]}" in
  Development) profile=dev ;;
  Staging) profile=staging ;;
  Production) profile=prod ;;
  *) fail "ASPNETCORE_ENVIRONMENT muss Development, Staging oder Production sein." ;;
esac
profiles=(--profile "$profile")
set_missing COMPOSE_PROFILES "$profile"
[[ "${settings[COMPOSE_PROFILES]}" == "$profile" ]] ||
  fail "COMPOSE_PROFILES muss für ${settings[ASPNETCORE_ENVIRONMENT]} den Wert $profile haben."

if ! $existing; then set_missing COMPOSE_PROJECT_NAME "$legacy_project-$profile"; fi
project="${settings[COMPOSE_PROJECT_NAME]:-$legacy_project}"
[[ "$project" =~ ^[a-z0-9][a-z0-9_-]*$ ]] || fail "COMPOSE_PROJECT_NAME ist ungültig."
if ! $existing && [[ "$project" != "$legacy_project" ]]; then check_db_credentials "$project"; fi

if [[ "$profile" == dev ]]; then
  [[ -z "${settings[REVERSE_PROXY_MODE]-}" ]] || fail "Development verwendet keinen REVERSE_PROXY_MODE."
  configure_dev
else
  configure_proxy
fi
set_missing FRONTEND_URL "${settings[FRONTEND_ORIGIN]}"
set_missing CORS_ALLOWED_ORIGINS "${settings[FRONTEND_ORIGIN]}"

set_missing DB_NAME buergerbus
set_missing DB_USER fahrplan
secret_missing DB_PASSWORD
secret_missing DB_ROOT_PASSWORD
secret_missing JWT_SECRET
set_missing JWT_ISSUER BuergerbusAPI
set_missing JWT_AUDIENCE BuergerbusFrontend
set_missing JWT_EXPIRES_MINUTES 20
set_missing EMAIL_FROM_NAME Bürgerbus

admin_host="${settings[FRONTEND_ORIGIN]#https://}"
admin_default="admin@${admin_host%%:*}"
if [[ "$profile" == dev ]]; then admin_default=admin@example.com; fi
prompt_missing SEED_ADMIN_EMAIL 'E-Mail des initialen Administrators' "$admin_default"
prompt_missing SEED_INITIATIVE_NAME 'Name der ersten Initiative' 'Default'
secret_missing SEED_ADMIN_PASSWORD
if ! $existing; then
  set_missing DB_SEED_MAX_ATTEMPTS 10
  if [[ "$profile" == dev ]]; then
    set_optional EMAIL_SMTP_USERNAME ''
    set_optional EMAIL_SMTP_PASSWORD ''
  fi
fi
validate_config

selected_env="$env_file"
if (( ${#added[@]} )); then
  if [[ -z "$candidate" ]]; then create_candidate; fi
  append_settings
fi
if [[ -n "$candidate" ]]; then selected_env="$candidate"; fi

# Compose bemerkt Änderungen an eingebundenen Dateien nicht. Ohne neuen Container liefe der Proxy nach einem
# Update mit der alten Konfiguration weiter.
if [[ "$profile" != dev ]]; then
  PROXY_CONFIG_CHECKSUM="$(cat docker/caddy/Caddyfile docker/nginx/external-proxy.inc.template | sha256sum)" ||
    fail "Die Proxy-Konfiguration konnte nicht gelesen werden."
  export PROXY_CONFIG_CHECKSUM="${PROXY_CONFIG_CHECKSUM%% *}"
  # Die Container lesen diese Dateien ohne Sonderrechte. Nach einem Update mit strenger umask könnten sie es nicht.
  chmod a+r docker/caddy/Caddyfile docker/nginx/external-proxy.inc.template 2>/dev/null || true
fi

# Steht in den Systemeinstellungen, damit bei jeder Meldung klar ist, welcher Stand läuft.
APP_VERSION="$(git describe --tags --always --dirty 2>/dev/null)" || APP_VERSION=''
export APP_VERSION

launch_options=(-p "$project" --env-file "$selected_env" "${compose_files[@]}" "${profiles[@]}")
compose "${launch_options[@]}" config --quiet >/dev/null 2>&1 ||
  fail "Docker Compose konnte die Konfiguration nicht validieren. Die bestehende .env bleibt unverändert."
if [[ -n "$candidate" ]]; then
  if [[ "$action" == --configure ]] && ! ask_yes_no 'Geprüfte Konfiguration speichern? (j/N)' n; then
    info "Konfiguration unverändert."
    exit 0
  fi
  if $existing; then
    [[ ! -L "$env_file" && "$env_checksum" == "$(sha256sum -- "$env_file")" ]] ||
      fail "Die .env wurde zwischenzeitlich geändert. Starte die Bearbeitung erneut."
    env_backup="$(mktemp ".env.backup.$(date -u +%Y%m%dT%H%M%SZ).XXXXXX")" ||
      fail "Die bisherige .env konnte nicht gesichert werden."
    if ! cat -- "$env_file" > "$env_backup"; then
      rm -f -- "$env_backup"
      fail "Die bisherige .env konnte nicht gesichert werden."
    fi
    info "Bisherige Konfiguration gesichert in $env_backup."
  elif [[ -e "$env_file" || -L "$env_file" ]]; then
    fail "Eine .env ist inzwischen vorhanden. Starte den Assistenten erneut."
  fi
  mv -f -- "$candidate" "$env_file"
  candidate=''
  launch_options[3]="$env_file"
  info "Konfiguration gespeichert."
  if ! $existing; then info "Das initiale Admin-Passwort steht in .env unter SEED_ADMIN_PASSWORD."; fi
fi

if [[ "$action" == --configure ]]; then
  ask_yes_no 'Dienste jetzt mit der neuen Konfiguration starten? (j/N)' n || exit 0
  confirm_incomplete_start
fi
command -v curl >/dev/null 2>&1 || fail "curl fehlt. Installiere curl für die Erreichbarkeitsprüfung."
if [[ "$profile" != dev ]]; then
  check_legacy_proxy nginx
  if [[ "${settings[REVERSE_PROXY_MODE]}" == external ]]; then check_legacy_proxy caddy; fi
fi
info "Starte Docker-Projekt $project (${settings[ASPNETCORE_ENVIRONMENT]})."
if ! compose "${launch_options[@]}" up -d --build --wait --wait-timeout 180; then
  compose "${launch_options[@]}" ps
  fail "Docker Compose konnte die Dienste nicht vollständig starten."
fi
compose "${launch_options[@]}" ps

if uses_staging_mailpit; then
  info "Staging-Mailpit: http://localhost:8026 auf dem Server"
  info "SSH-Tunnel: ssh -N -L 8026:127.0.0.1:8026 <Benutzer>@<Server>"
fi

frontend_url="${settings[FRONTEND_ORIGIN]}"
api_url="${settings[VITE_API_BASE_URL]}/api/v1/public/footer"
reachable=true
probe Oberfläche "$frontend_url" || reachable=false
probe API "$api_url" || reachable=false
if [[ "$profile" == dev ]]; then
  info "Mailpit: http://localhost:8025"
  info "phpMyAdmin: http://localhost:8081"
  info "Entfernter Dev-Zugriff: ssh -N -L 5173:127.0.0.1:5173 -L 5000:127.0.0.1:5000 <Benutzer>@<Server>"
elif [[ "${settings[REVERSE_PROXY_MODE]}" == external ]]; then
  info "Ziel für den externen Proxy: http://${settings[EXTERNAL_BIND_IP]}:${settings[EXTERNAL_PORT]}"
  if ! $reachable; then
    fail "Die lokalen Container sind gestartet. Der öffentliche Zugriff über den externen HTTPS-Proxy wurde von diesem Host aus nicht bestätigt."
  fi
fi
$reachable || fail "Die lokalen Container sind gestartet. Die Erreichbarkeit von Oberfläche und API wurde nicht vollständig bestätigt."
